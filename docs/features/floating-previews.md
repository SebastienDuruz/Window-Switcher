# Floating previews

The always-on-top preview windows: lifecycle, frame display, placement, size, interaction, highlight, and visibility settings. Capture backends are in [Preview capture](preview-capture.md).

Files (all under `src/WindowSwitcher/`): `Windows/FloatingWindow.axaml(.cs)`, `Windows/Abstractions/IFloatingWindowHost.cs`, `IFloatingPreviewWindow.cs`, `Windows/Services/FloatingWindowRegistry.cs`, `FloatingWindowService.cs`, `FloatingPreviewCoordinator.cs`, `FloatingWindowSettingsService.cs`, `PreviewPlacement.cs`, `PreviewSlotAllocator.cs`, `PreviewSlotLayout.cs`, `Preview/LatestPreviewFrameQueue.cs`, `Preview/DebouncedRefresh.cs`, `Controls/DmaBufPreviewControl.cs`.

## Components

| Type | Role |
| --- | --- |
| `FloatingWindowRegistry` | One `FloatingWindow` per listed window, keyed by window id. Synchronized with `WindowListViewModel.WindowsConfigs.CollectionChanged`. Owns the default slot allocator. `ApplySettings`, `ResetLayout`, `CloseAll`. |
| `FloatingWindow` | The Avalonia window: label, preview surface, context menu, pointer handling, position and size. Implements `IFloatingPreviewWindow`. Resolves `IFloatingPreviewPolicy`, `INativeThumbnailRenderer`, `IFloatingWindowHandleConfigurator` from `AppServiceProvider`. |
| `FloatingWindowService` | Per-window preview pipeline: capture loop, DWM thumbnail registration, frame queue, bitmap updates, GPU fallback. |
| `FloatingPreviewCoordinator` | Active preview tracking, highlight, "Hide active preview", reaction to keybind activations. UI thread only. |
| `IFloatingWindowHost` | Implemented by `MainWindow`: activation notification, blacklist, rename, reset selection, `CanResetPreviewSelection`. |
| `IFloatingWindowSettingsService` | `ConfigFileFloatingWindowSettingsService`: `FloatingWindowBehaviorSettings(MoveWindows, FocusOnHover)`, `FloatingWindowAppearanceSettings(...)`, `Save`, `TryGet`. |

## Lifecycle

```mermaid
flowchart TD
    A[WindowsConfigs Add] --> B["FloatingWindowRegistry.TryAdd<br/>new FloatingWindow(slot)"]
    B --> C[SetInitialWindowSettings<br/>persisted config or default slot]
    C --> D[FloatingWindowService.Start<br/>RunPreviewLoopAsync on thread pool]
    D --> E{Platform}
    E -->|Windows| F[RegisterWindowThumbnail]
    E -->|Linux| G[StreamAsync frames → LatestPreviewFrameQueue → ApplyFrameAsync on UI thread]
    H[WindowsConfigs Remove] --> I[RequestCloseFromHost → Stop → ForgetWindow]
    I --> J[FloatingWindowClosing saves WindowConfig]
```

- **Creation:** `SetInitialWindowSettings` uses the persisted `WindowConfig` from `ConfigFileAccessor.GetFloatingWindowConfig` (position, size, original title) or places the window in its default slot; sets the label; removes decorations when the policy has no border; builds the context menu; applies settings. Then the service starts and the window is shown unless hidden (`IsHiddenForNow`).
- **Closing:** a user close is **cancelled**: only `RequestCloseFromHost` or `StaticData.AppClosing` let a preview close. Every close attempt, including a cancelled user close, saves `WindowConfig` (`IFloatingWindowSettingsService.Save` → `ConfigFileAccessor.SaveFloatingWindowSettings`) and clears the active preview; only an accepted close calls `FloatingWindowService.Stop`, which cancels capture, discards frames, unregisters the thumbnail, and calls `ForgetWindow`.
- A preview exists for every listed window even when floating previews are hidden.

## Frame path (Linux)

1. `RunPreviewLoopAsync` starts after a random 0–400 ms jitter and configures GPU support.
2. Each iteration builds a `ScreenshotRequest` (preview size × render scaling, 1500 ms timeout) and enumerates `IPreviewFrameProvider.StreamAsync`; when the stream ends or fails it waits 500 ms and retries.
3. `LatestPreviewFrameQueue` keeps one pending frame (replaced frames are disposed) and drains it through `ApplyFrameAsync`.
4. `ApplyFrameAsync` runs on the UI thread: a `LinuxDmaBufPreviewFrame` is handed to `DmaBufPreviewControl.Present` (ownership moves); a `NativeBgraPreviewFrame` is copied into one of two alternating `WriteableBitmap`s shown by the screenshot `Image`. Other frames are disposed.
5. Resize: `OnWindowResized` updates the layout and schedules `DebouncedRefresh` (250 ms quiet period, flushed on pointer release), which restarts the stream with the new size.

## Placement and size

| Mechanism | Code | Behavior |
| --- | --- | --- |
| Default slot | `PreviewSlotAllocator.Acquire`, `PreviewSlotLayout.GetPosition`, `FloatingWindow.PlaceInDefaultSlot` | Lowest free slot index; grid filling the primary screen working area left-to-right, top-to-bottom; margin 16, gap 8 (DIP × scaling). |
| Saved position | `ConfigFile.FloatingWindowsConfig` keyed by `ConfigKey` | Restored at creation. |
| Bring preview here | `MainWindow.BringPreviewHere` → `FloatingPreviewCoordinator.RevealPreview` → `FloatingWindow.MoveNextTo` → `PreviewPlacement.NextTo` | Right of the main window, top aligned, left if it does not fit, clamped to the working area; toggles `Topmost` to raise it. |
| Reset layout | `ConfigFileAccessor.ResetFloatingWindowSettings` → `FloatingWindowRegistry.ResetLayout` → `FloatingWindow.ResetLayout(slot)` | Clears saved geometry and re-slots open previews. |

| Size mode | Settings | Behavior |
| --- | --- | --- |
| Per preview | `UseFixedWindowSize = false`, `ResizeWindows` | Each preview keeps its size (default 100×83); edges draggable when `ResizeWindows` (8 px grip). |
| Fixed | `UseFixedWindowSize = true`, `WindowWidth`, `WindowHeight` | Same size for every preview, `CanResize = false`. |

When values are written: position on pointer release, default placement and `MoveNextTo`; size on every resize; the whole `WindowConfig` is saved to disk on every close attempt of the preview (including at application exit).

## Interaction

| Input | Handler | Effect |
| --- | --- | --- |
| Pointer press | `CanvasPointerPressed` | Sets the active preview; resize drag in the grip when resizable; otherwise move drag when `MoveWindows`. |
| Pointer release | `CanvasPointerReleased` | `RaiseWindowAndNotifyActivationAsync`: `WinAccessorBase.TryActivateWindowAsync`, then `IFloatingWindowHost.NotifyPreviewWindowActivated` on success. |
| Pointer enter | `CanvasPointerEntered` | With `FocusOnHover` and no button pressed: activate. |
| Main list row click | `MainWindow.ActivateWindowAsync` → `FloatingWindow.ActivateFromHostAsync` | Same as a click on the preview. |
| Context menu | built in `SetInitialWindowSettings` | Add to blacklist, Add to temp blacklist, Rename window, and "Reset preview stream" when `CanResetPreviewSelection` (provider implements `IPreviewSelectionReset`). |

## Highlight, visibility

- **Active outline:** `FloatingPreviewCoordinator.SetActivePreview` toggles `PreviewBorder` through `FloatingWindowService.SetPreviewHighlight`; brush = `PreviewHighlightColor`. `ActivePreviewChanged` updates the main list highlight.
- **Pending portal selection:** 4 px border with `PendingSelectionBorderBrush` (amber), forced visible, driven by `IPreviewSelectionReset.SelectionPromptChanged` marshalled to the UI thread.
- **Hide active preview:** after an activation (preview, main list, or keybind via `IWindowKeybindActivator.WindowActivated`), `UpdateActivePreviewVisibility` hides the active preview and shows the previously hidden one. Activations outside Window Switcher are not detected. Capture keeps running for the hidden preview.
- **Show floating previews off:** every preview is hidden and capture is suspended (`ReadPreviewCaptureEnabled() = EnablePreviews && ShowFloatingWindows`); the main list "Bring preview here" item is hidden.
- **Live content off:** capture suspended, surface cleared; the window stays.
- Visibility restore puts back the position saved before hiding and re-toggles `Topmost` (X11 window managers drop the state of withdrawn windows).

## Recipes

### Add a preview setting

1. Config property + `CloneConfig` (see [Configuration](../architecture/configuration.md#adding-a-config-property)).
2. `SettingsViewModel` property with `applyToWindows: true` (see [Settings and UI](settings-and-ui.md#add-a-setting-end-to-end)).
3. Bind it in `Windows/Settings/PreviewSettingsPage.axaml` (mock-up first).
4. Consume it: extend `FloatingWindowAppearanceSettings` or `FloatingWindowBehaviorSettings` and apply it in `FloatingWindow.ApplySettingsCore`; or in `FloatingWindowService.ApplySettings`; or pass a `Func<bool>` to `FloatingPreviewCoordinator` like `isHideActivePreviewEnabled`.
5. Tests: `SettingsViewModelTests`, `ConfigFileAccessorTests`, `FloatingPreviewCoordinatorTests` when coordinator logic changes.

### Change placement

Default grid: `PreviewSlotLayout`, `PreviewSlotAllocator`, `FloatingWindow.PlaceInDefaultSlot` (constants `DefaultSlotMargin`, `DefaultSlotGap`; screen = `Screens.Primary`). Bring-here: `PreviewPlacement.NextTo`, `FloatingWindow.MoveNextTo`. Restore: `SetInitialWindowSettings`, `ConfigFileAccessor.GetFloatingWindowConfig`. Tests: `PreviewSlotLayoutTests`, `PreviewPlacementTests`.

## Invariants

- Bitmaps and controls are only touched on the UI thread (`Dispatcher.UIThread.InvokeAsync`).
- `FloatingPreviewCoordinator` and `FloatingWindowRegistry` are not thread-safe.
- `FloatingWindowService.Stop` runs once (`_isClosing` guard).
- The preview label changes only at creation and through `UpdateWindowTitle` (rename); title changes made by the target application are not reflected.
- In fixed mode, the fixed size is also written into each per-preview entry.

## Tests

`src/WindowSwitcher.Tests/Windows/`: `FloatingPreviewCoordinatorTests`, `LatestPreviewFrameQueueTests` and `DebouncedRefreshTests` (both in `PreviewPipelineTests.cs`), `PreviewPlacementTests`, `PreviewSlotLayoutTests`. Code-behind (`FloatingWindow.axaml.cs`) is excluded from coverage.
