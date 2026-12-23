# Settings window, main window and UI conventions

Path prefix: `src/WindowSwitcher/`.

## How the UI is composed

DI is used only for platform and Lib services. **View models and windows are built by hand**, mostly in the `MainWindow` constructor and `MainWindow.CreateSettingsWindow`. View models receive interfaces (`ViewModels/Abstractions/`) or delegates, so they stay UI-agnostic and testable.

| Window / page | DataContext | Built in | Main dependencies |
| --- | --- | --- | --- |
| `Windows/MainWindow.axaml` | `MainWindowViewModel` | `App.OnFrameworkInitializationCompleted` | `WindowListViewModel(IWindowSnapshotProvider, IWindowFilterSettingsProvider, IViewModelDispatcher)`, command delegates implemented in `MainWindow` |
| `Windows/SettingsWindow.axaml` (sidebar `ListBox` + `Carousel`, both bound to `SelectedPageIndex`) | `SettingsWindowViewModel` | `MainWindow.CreateSettingsWindow` | `SettingsViewModel`, `FiltersViewModel`, `KeybindSettingsViewModel`, `IKeyboardLayout` (shortcut capture), `FilesViewModel`, `AppInfoViewModel`, `SettingsResetActions`; the window builds `SettingsWindowViewModel` with its own `confirm` and page-shown callbacks |
| `Windows/Settings/GeneralSettingsPage.axaml`, `PreviewSettingsPage.axaml` | inherit `SettingsWindowViewModel`; bind `Settings.X` | — | `SettingsViewModel(ISettingsRepository, applyAction, applyPreviewHighlightColor)` |
| `Windows/Settings/FilterSettingsPage.axaml` (+ `PrefixListEditor`) | `FiltersViewModel` | `MainWindow` | two `PrefixListViewModel(PrefixListService)` |
| `Windows/Settings/KeybindSettingsPage.axaml` | `KeybindSettingsViewModel` | `CreateSettingsWindow` | see [Global keybinds](global-keybinds.md#settings-ui) |
| `Windows/Settings/FilesSettingsPage.axaml` | `FilesViewModel` | `CreateSettingsWindow` | `StaticData.LogFolder`, `StaticData.DataFolder`, `MainWindow.OpenFolder` delegate |
| `Windows/Settings/AboutSettingsPage.axaml` | `AppInfoViewModel` | `CreateSettingsWindow` | `IPlatformAppInfoProvider`, `IAppUpdateService`, shutdown delegate |
| `Windows/ConfirmationWindow.axaml` | `ConfirmationViewModel(ConfirmationRequest)` | `ConfirmationWindow.ShowAsync(owner, request)` | modal, returns `bool`; closing = cancel |
| `Windows/RenameWindow.axaml` | `RenameViewModel` | `MainWindow` (reused) | `ShowAndWaitForResultAsync` |
| `Windows/FloatingWindow.axaml` | code-behind | `FloatingWindowRegistry` | see [Floating previews](floating-previews.md) |

Supporting pieces:

- `IViewModelDispatcher` (`ViewModels/Abstractions/`) with `AvaloniaViewModelDispatcher` (`InvokeAsync` at `Background` priority) in production and `ImmediateViewModelDispatcher` in tests.
- `UtilityWindowService.HandleClosing` (`Windows/Services/`): settings and rename windows hide instead of closing, unless `StaticData.AppClosing` is set or the close reason is `WindowCloseReason.OwnerWindowClosing` (the settings window when it is owned by the main window; the rename window is never owned). Canceling an owner-triggered close would cancel the main window's close too.
- `SettingsPage` enum (`ViewModels/SettingsPage.cs`): `General = 0, Previews = 1, Filters = 2, Keybinds = 3, Files = 4, About = 5` — the value **is** the sidebar and carousel index.
- `SettingsWindow.OnPageShown`: Keybinds → `RefreshTargets()`; About → `Refresh()` + update check (throttled to 5 min). Entry points: `ShowPage(page, owner)`, `ShowLastPage(owner)`.

## Settings reference

Settings are saved **as soon as they change** (`ConfigFileSettingsRepository` → `ConfigFileAccessor.UpdateConfig`). `SettingsViewModel` properties are hand-written: the getter calls `ReadSetting`, the setter calls `UpdateSetting(name, value, selector, updater, applyToWindows)`, which writes, raises `PropertyChanged` only on change, and calls `applyAction` (`MainWindow.ApplySettings` → `FloatingWindowRegistry.ApplySettings` + `FloatingPreviewCoordinator.ApplySettings`) when `applyToWindows` is set.

| Page | UI label | VM property | `ConfigFile` property | How the runtime reacts |
| --- | --- | --- | --- | --- |
| General | Start minimized | `StartMinimized` | `StartMinimized` | Read once at `MainWindow` construction |
| General | Drag previews | `MoveWindows` | `MoveWindows` | Read at pointer press |
| General | Focus on hover | `FocusOnHover` | `FocusOnHover` | Read at pointer enter |
| General | Reset layout… | `ResetLayoutCommand` | — | see resets |
| General | Reset settings… | `ResetSettingsCommand` | — | see resets |
| Previews | Show floating previews | `ShowFloatingWindows` | `ShowFloatingWindows` | applied: visibility + capture |
| Previews | Live content | `EnablePreviews` | `EnablePreviews` | applied: capture on/off |
| Previews | Hide active preview | `HideActivePreview` | `HideActivePreview` | coordinator reads it on each activation |
| Previews | Size: Per preview / Fixed | `UsePerPreviewSize` / `UseFixedWindowSize` | `UseFixedWindowSize` | applied |
| Previews | Resize previews by dragging their edges | `ResizeWindows` | `ResizeWindows` | applied (`CanResize`) |
| Previews | Width × Height (10–2000) | `WindowWidth`, `WindowHeight` | same | applied |
| Previews | Highlight color | `PreviewHighlightColor` | same | `HighlightColorApplier.Apply` + preview label/border |
| Previews | Screen capture → Reset all previews (only when the provider supports it) | `ResetAllPreviewsCommand` | `ScreenCastRestoreTokens` | `IPreviewSelectionReset.ResetAllSelections` |
| Filters | Shown windows / Hidden windows | `FiltersViewModel.Whitelist` / `Blacklist` | `WhitelistPrefixes` / `BlacklistPrefixes` | polled every 250 ms by `WindowListViewModel` |
| Keybinds | targets and shortcuts | `KeybindSettingsViewModel` | `WindowKeybindTargets` | `WindowKeybindManager.BindingsChanged` |
| About | diagnostics, update | `AppInfoViewModel` | — | read-only |

There is **no settings-changed event**: a new setting must be pushed through `applyAction`, read at use time, or polled.

### Reset flows

All destructive resets are confirmed through `ConfirmationWindow` (`SettingsWindowViewModel.ResetLayoutConfirmation`, `ResetSettingsConfirmation`); "Reset all previews" has no confirmation.

- **Reset layout:** `MainWindow.ResetPreviewLayout` → `ResetFloatingWindowSettings()` → `FloatingWindowRegistry.ResetLayout()`.
- **Reset settings**, order matters (`MainWindow.ResetUserSettings`):
  1. `ResetUserSettings()` writes a normalized default config;
  2. `IPreviewSelectionReset.ResetAllSelections()` (otherwise in-memory Wayland tokens are written back);
  3. `FloatingWindowRegistry.ResetLayout()`;
  4. reload the filter lists;
  5. `IWindowKeybindManager.NotifyConfigurationReplaced()`;
  then the view model calls `SettingsViewModel.Reload()`.

## Main window

- `MainWindow.axaml`: width 300, height sized to content, not resizable, `Topmost`, compiled bindings.
- Menu: a single **Settings** item (last page used). The logs and config folders are opened from `Settings > Files` (see below).
- Window list: one `Button.window-row` per `WindowConfig` (title + process name) → `ActivateWindowCommand`; the active row has a translucent `HighlightBrush` border (see [Window discovery](window-discovery-and-filters.md#active-window-highlight)).
- Empty state ("No window matches your filters." + "Open filters" link) shown only after the first successful load (`WindowListViewModel.ShowEmptyState`).
- Row context menu: built in code (see [Window discovery](window-discovery-and-filters.md#5-main-list-commands)).
- Tray (`App.axaml`): click or "Open" → `RestoreFromTray`; "Exit" → `MainWindow.Close()`. Minimizing hides to tray.
- **Closing the main window quits the application** (see [Startup and composition](../architecture/startup-and-composition.md#shutdown)).
- `StartupUpdateNotificationService` opens `Settings > About` when an update is found 10 s after startup. **Update and restart** downloads and verifies the update before closing the app. **Open downloads** opens a browser for manual updates. See [Updates](diagnostics-and-updates.md#updates).
- `MissingDependencyNotificationService` shows one dialog listing missing Linux dependencies.

## Files page

`FilesViewModel(logsFolder, configFolder, openFolder)` shows `StaticData.LogFolder` and `StaticData.DataFolder` (the folder of `config.json`) with an **Open** button each (`OpenLogsFolderCommand`, `OpenConfigFolderCommand`). Opening is delegated to `MainWindow.OpenFolder`, which calls `Process.Start(UseShellExecute)` and logs a warning when the folder cannot be opened.

## Theming

- `App.axaml`: dark `FluentTheme`, `Theming/AppTheme.axaml`, ColorPicker styles.
- `Theming/AppTheme.axaml` defines brushes (`BackgroundBrush`, `SettingsCardBrush`, `MutedTextBrush`, `ErrorTextBrush`, `SuccessTextBrush`, `HighlightBrush`, `LinkBrush`, `DangerTextBrush`, `FloatingWindowBackgroundBrush`, `FloatingWindowLabelBrush`, `PendingSelectionBorderBrush`, …) and style classes (`window-row`, `link`, `settings-*`, `keybind-*`, `danger`, `preview-label`, …). Reuse them instead of local styles.
- `HighlightColorApplier.Apply(Color)` replaces `Application.Current.Resources["HighlightBrush"]` (alpha forced opaque, Fluent accent untouched). Consumers must use `{DynamicResource HighlightBrush}`; floating windows set their brushes in code (`ApplySettingsCore`).
- Converters (`Windows/Converters/`): `ColorStringToBrushConverter`, `ColorStringValueConverter`, `StringEqualsMultiConverter`.

## Interface mock-up

`docs/mock-up/index.html` + `styles.css` is the single HTML/CSS reference of every screen (sections `#main`, `#previews`, `#tray`, `#settings`, `#rename`). **Every UI change starts there**, edited in place (no extra pages). `make mockup-svg` (`scripts/export-mockup-svg.py`) regenerates the README images in `docs/readme/`. No screenshots are added to the repository.

## Recipes

### Add a setting end to end

1. **Mock-up:** add the row to the right `page-*` block of `docs/mock-up/index.html`; run `make mockup-svg` if an exported page changes.
2. **Config:** property + default in `ConfigFile`, copy in `ConfigFileAccessor.CloneConfig`, normalization if needed (see [Configuration](../architecture/configuration.md#adding-a-config-property)).
3. **View model:** property in `SettingsViewModel` with `ReadSetting`/`UpdateSetting`, **same name as the `ConfigFile` property** (the reflection theory in `SettingsViewModelTests` relies on it); choose `applyToWindows`; notify dependent computed properties.
4. **View:** `settings-row` in `GeneralSettingsPage.axaml` or `PreviewSettingsPage.axaml`, `{Binding Settings.X, Mode=TwoWay}`.
5. **Runtime:** read at use time (`IFloatingWindowSettingsService` records), react in `FloatingWindow.ApplySettingsCore` / `FloatingPreviewCoordinator.ApplySettings`, or extend `IMainWindowConfigurationService` for startup-only settings.
6. **Tests:** a row in `SettingsViewModelTests.Settings`, behavior tests, `ConfigFileAccessorTests` when persistence changes.
7. **Docs:** README "Settings reference" table, this page's table, [Configuration](../architecture/configuration.md) schema.

### Add a settings page

1. New `SettingsPage` value (order = index).
2. `SettingsWindow.axaml`: a `ListBoxItem` and a `ScrollViewer` + page control in the `Carousel` **at the same index**.
3. The page inherits `SettingsWindowViewModel` or gets its own view model set in the `SettingsWindow` constructor; build it in `MainWindow.CreateSettingsWindow`.
4. Refresh-on-show logic in `SettingsWindow.OnPageShown`.
5. `SettingsWindowViewModelTests`, mock-up sidebar and page, optional export entry in `scripts/export-mockup-svg.py`.

### Add a dialog

Follow `ConfirmationWindow`: UI-agnostic view model with commands and a `Completed` event or `TaskCompletionSource`, a request record validating its arguments, a static `ShowAsync(owner, ...)` using `ShowDialog<T>`. Inject it into view models as a `Func<Request, Task<bool>>` (like `SettingsWindowViewModel`'s `confirm`). For a reusable non-modal window, follow `RenameWindow` + `UtilityWindowService`. Use `Classes="danger"` for destructive buttons and `IsCancel="True"` for cancel.

## Invariants

- No business logic in code-behind (it is excluded from coverage).
- Use commands, not event handlers, for user actions bound from XAML.
- `ContextMenuCommand.CanExecuteChanged` never fires.
- `PrefixListViewModel.Reload` and `IPrefixListService.ReplaceAll` do not persist.
- The `#settings` screen notes of the mock-up mention `SettingsViewModel` as the window view model; the actual DataContext is `SettingsWindowViewModel`.

## Tests

`src/WindowSwitcher.Tests/Windows/`: `SettingsViewModelTests`, `SettingsWindowViewModelTests` (also `ConfirmationViewModel`), `MainWindowViewModelTests`, `WindowListViewModelTests`, `PrefixListServiceTests`, `PrefixListViewModelTests`, `RenameViewModelTests`, `AppInfoViewModelTests`, `KeybindSettingsViewModelTests`, `DependencyNotificationDialogContentTests`.
