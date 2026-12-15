# Window discovery, filters, activation and renaming

How Window Switcher lists the windows of other applications, decides which ones to show, brings one to the foreground, and renames it.

Path shorthand used in this page:

- `Lib/` = `src/WindowSwitcher.Lib/Data/Platform/`
- `App/` = `src/WindowSwitcher/`

Related pages: [Architecture overview](../architecture/overview.md), [Platform matrix](../architecture/platform-matrix.md), [Floating previews](floating-previews.md), [Global keybinds](global-keybinds.md).

## At a glance

```mermaid
flowchart LR
    OS[(OS / window manager)] --> ACC[WinAccessorBase<br/>implementation]
    ACC -->|RefreshWindowsAsync every 250 ms| SNAP[WindowAccessorWindowSnapshotProvider]
    SNAP -->|UI thread| WL[WindowListViewModel<br/>ApplyWindowsWithFilters]
    CFG[(config.json<br/>Whitelist/Blacklist)] --> FSP[ConfigFileWindowFilterSettingsProvider]
    FSP --> WL
    WL -->|WindowsConfigs.CollectionChanged| REG[FloatingWindowRegistry]
    REG --> FW[FloatingWindow per listed window]
    ACC -. recent snapshot .-> KB[WindowKeybindActivator]
```

## 1. The accessor contract: `WinAccessorBase`

File: `Lib/WindowAccess/Accessors/Abstractions/WinAccessorBase.cs` (public abstract, `IDisposable`). One singleton instance is registered in DI (`App/Hosting/PlatformServiceCollectionExtensions.cs`) and shared by the window list, the preview provider factory, and the keybind activator.

| Member | Kind | Contract |
| --- | --- | --- |
| `TryGetWindowsAsync(ct)` | abstract | Fresh snapshot. **`null` = cannot read** (keep previous state). Empty = no eligible window. |
| `TryActivateWindowAsync(windowId, ct)` | abstract | `true` when the activation request was accepted (on Windows: when the foreground is confirmed to belong to the target). Used by previews and the main list. |
| `TryActivateWindowFromKeybindAsync(windowId, ct)` | internal virtual | Activation used by `WindowKeybindActivator`. Defaults to `TryActivateWindowAsync`; `WindowsWinAccessor` overrides it to run the native path on the caller's thread (the shortcut queue worker) instead of `Task.Run`. |
| `TryRenameWindowAsync(windowId, title, ct)` | abstract | `true` when the rename was accepted. |
| `TryGetActiveWindowIdAsync(ct)` | virtual | Focused window id; default `null`. Only `WindowsWinAccessor` overrides it. |
| `GetWindowsAsync(ct)` | non-virtual | `TryGetWindowsAsync() ?? []`. Does **not** update the recent snapshot. |
| `RefreshWindowsAsync(ct)` | non-virtual | Calls `TryGetWindowsAsync`; on non-null stores a copy as the *recent snapshot* (`Volatile.Write`). Used by the periodic list refresh. |
| `TryGetRecentWindows(maxAge, out …)` | non-virtual | Returns the recent snapshot if younger than `maxAge`. Used by keybinds (`WindowKeybindActivator.RecentWindowsMaxAge = 1 s`). |
| `Dispose()` | virtual | Empty by default. |

The accessor raises no events. A `TimeProvider` constructor overload exists for tests.

### Window model: `WindowConfig`

`src/WindowSwitcher.Lib/Models/WindowConfig.cs` — mutable, `INotifyPropertyChanged`. It is used both as the live window item and as the persisted preview layout entry.

| Property | Meaning |
| --- | --- |
| `WindowId` | Opaque id, compared with `StringComparison.Ordinal`. Format per backend below. Blanked when persisted. |
| `ProcessName` | Executable name without extension (`/proc/<pid>/comm` on Linux). |
| `ConfigKey` | Persistence key `"processname|title"` (lowercase, trimmed); see [Configuration](../architecture/configuration.md). |
| `WindowTitle` | Setter turns `null` into `""` and recomputes `ShortWindowTitle` (40 chars + `...`). |
| `WindowWidth/Height/Left/Top` | Preview geometry (defaults 100/83/100/100). |
| `OriginalWindowTitle` | Title before the first rename by Window Switcher, `""` when never renamed. |

### Window id formats

| Backend | Format | Parser |
| --- | --- | --- |
| Windows | HWND as decimal (`IntPtr.ToString()`) | `IntPtr.TryParse`, inline in `WindowsWinAccessor` |
| X11 / EWMH | `0x%08x` (`X11EwmhWindowAccessor.FormatWindowId`) | accepts with/without `0x`, rejects 0 |
| KWin native Wayland | `kwin:<Guid D>` (`KWinWaylandWindowAccessor.WindowIdPrefix`) | `IsKWinWindowId` (Ordinal prefix) |

A new backend **must** choose a format that cannot collide with these (the composite accessor routes by prefix).

## 2. Implementations

### Windows — `WindowsWinAccessor`

`Lib/WindowAccess/Accessors/WindowsWinAccessor.cs` (internal, `[SupportedOSPlatform("windows")]`). Native calls are declared in `Lib/Interop/User32Functions.cs` and `Kernel32Functions.cs`. Enumeration, renaming and activation from a preview run through `Task.Run`. Global shortcuts call the activation path from their single-reader worker.

- **Enumeration:** `EnumWindows`; eligible when visible, unowned (`GetWindow(GW_OWNER)==0`) and with a non-empty title. Skips titles equal to `StaticData.AppName`, PID 0 and the own PID. Titles are trimmed. `EnumWindows` failure returns `null`.
- **Process names:** `ProcessNameCache` (5 s TTL, cleared above 512 entries, failures cached as `""`) over `WindowsProcessNameReader.Read` (`QueryFullProcessImageNameW`, fallback `Process.GetProcessById` on access denied).
- **Active window:** `GetForegroundWindow` then `GetAncestor(GA_ROOTOWNER)` so an owned dialog maps to its owner.
- **Activation:** `WindowsWinAccessor` parses the HWND and checks `IsWindow`, then calls `WindowsForegroundActivation.TryActivateAsync`. If the foreground already belongs to the target (the window or a window whose root owner is it), it returns `true` at once. Otherwise, under a lock, it calls `SetForegroundWindow`; after an explicit refusal with an unchanged foreground, it sends an empty `SendInput` mouse event and retries once. An accepted request restores a minimized target with `ShowWindowAsync(SW_RESTORE)` (only when `IsIconic`). It then polls the foreground every 10 ms for up to 200 ms; the target or an owned window confirms success. Preview, main-list and keybind activations share one instance: a newer request makes an outstanding confirmation return `false` without logging. Refusals and confirmation timeouts return `false` with separate warnings; cancellation throws `OperationCanceledException`. The timeout concerns confirmation and does not reverse an accepted Win32 request.
- **Rename:** `SetWindowText`.

### Linux X11 / XWayland — `X11EwmhWindowAccessor` + `X11EwmhClient`

`Lib/WindowAccess/Accessors/X11EwmhWindowAccessor.cs`, `X11EwmhClient.cs`, testable seam `IX11EwmhClient` (`record struct X11EwmhWindow(WindowId, ProcessId, Title)`).

- **Threading:** operations serialized by `SemaphoreSlim _operationGate`; native calls on `Task.Run`; the client also locks `_syncRoot`. One lazy `XOpenDisplay` connection; atoms cached.
- **Enumeration:** `_NET_CLIENT_LIST` on the root window. Title from `_NET_WM_VISIBLE_NAME` → `_NET_WM_NAME` → `WM_NAME` (Latin-1), trimmed. PID from `_NET_WM_PID`. Native load failures disconnect and return `null`.
- **Process names:** `/proc/<pid>/comm` via `LinuxProcessNameReader.ReadAsync`, cached per PID, evicted when the PID leaves the snapshot.
- **Activation:** `_NET_ACTIVE_WINDOW` ClientMessage (`Data0=2` pager source) sent to the root window, after checking the window still exists.
- **Rename:** `XChangeProperty` on `_NET_WM_NAME` (UTF-8) and `WM_NAME` (Latin-1), then `XSync`.
- **Active window:** not available (`null`).

### KDE Plasma native Wayland — `KWinWaylandWindowAccessor`

`Lib/WindowAccess/Accessors/KWin/` (internal, `IAsyncDisposable`).

- **Start** (`EnsureStartedAsync`, retried at most every 30 s after a failure):
  1. `KWinScriptingClient.ConnectAsync` (Tmds.DBus, session bus) exports `IKWinWindowBridge` at `/io/github/sebastienduruz/WindowSwitcher/KWinBridge`.
  2. `LoadAndRunAsync("windowswitcher_window_watcher", KWinScripts.BuildWatcher(busName))` writes the JS to `$XDG_RUNTIME_DIR/window-switcher/<plugin>.js` (dir mode 0700) and loads it through `org.kde.KWin /Scripting`.
  3. Waits up to 2 s for the first snapshot.
- **Listing is push-based:** the watcher script calls back `PushSnapshot(json)` on start, `windowAdded`, `windowRemoved`, `captionChanged`, `skipTaskbarChanged`. `TryGetWindowsAsync` returns the cached list filtered to `normal && !skipTaskbar && !x11` (XWayland windows come from the X11 accessor), minus the own PID.
- **Activation:** a one-shot script `windowswitcher_activate_<requestId>` (`KWinScripts.ActivationTemplate`) calls back `CompleteActivation(requestId, found)`; 2 s timeout; script always unloaded.
- **Rename:** unsupported, always `false`.
- **Safety:** every value interpolated into a script goes through `JsonConvert.ToString` (string literal). D-Bus calls time out after 5 s.

### Composite — `CompositeWinAccessor`

`Lib/WindowAccess/Accessors/CompositeWinAccessor.cs`. Lists both inner accessors in parallel and concatenates (X11 first); returns `null` only when both return `null`. `Route(id)` sends `kwin:` ids to the native accessor, everything else to X11.

## 3. Accessor selection

`Lib/WindowAccess/Factories/RuntimeWinAccessorFactory.cs`:

| OS | Session | Desktop | Accessor |
| --- | --- | --- | --- |
| Windows | – | – | `WindowsWinAccessor` |
| Linux | Wayland | KDE | `CompositeWinAccessor(X11EwmhWindowAccessor, KWinWaylandWindowAccessor)` |
| Linux | anything else | any | `X11EwmhWindowAccessor` |
| other | – | – | `PlatformNotSupportedException` |

Session and desktop come from `LinuxSessionDetector` (see [Platform matrix](../architecture/platform-matrix.md)).

## 4. Refresh loop and filters

### Refresh loop

`App/ViewModels/WindowListViewModel.cs`:

- The constructor starts `Task.Run(RunPeriodicTask)`: one immediate refresh, then a `PeriodicTimer` every `WindowListRefreshIntervalMs = 250` ms. No debounce; `_refreshGate` serializes refreshes. Exceptions are logged and the loop continues; `Dispose()` cancels.
- Source: `WindowAccessorWindowSnapshotProvider` (`App/Windows/Services/`) calls `RefreshWindowsAsync` (so the main list also feeds the recent snapshot used by keybinds). A `null` snapshot leaves the list unchanged; otherwise `ApplyWindowsWithFilters` runs on the UI thread through `IViewModelDispatcher`. The first non-null snapshot also marks the list as loaded (`ShowEmptyState`), so the empty-state message never appears before the first read; this avoids an initial resize that can leave the window squashed under Xwayland.

### Filter semantics

Settings are read on every tick from `IWindowFilterSettingsProvider` (`ConfigFileWindowFilterSettingsProvider`).

| List | Config property | Rule | Code |
| --- | --- | --- | --- |
| Shown windows (whitelist) | `ConfigFile.WhitelistPrefixes` | title **contains** an entry, case-insensitive; blank entries dropped. **Empty whitelist shows nothing.** | `WindowListViewModel.ApplyWindowsWithFilters` |
| Hidden windows (blacklist) | `ConfigFile.BlacklistPrefixes` | **whole title equals** an entry, case-insensitive (`HashSet` `OrdinalIgnoreCase`) — despite the “prefixes” name | same |
| Temporary blacklist | in memory: `WindowListViewModel.TempWindowIdsBlacklist` | window id (Ordinal); never persisted, cleared on restart | same |

List update rules: windows newly matching are appended (order of first appearance); windows no longer matching or absent from the snapshot are removed; staying windows get only `WindowTitle` updated in place.

Writes to the lists go through `PrefixListService` (trim, lowercase, dedupe, then `ConfigFileAccessor.SavePrefixesList` / `SaveBlacklist`). `WindowBlacklistCoordinator` (`App/Windows/Services/`) handles the context-menu actions; it skips a title when an existing entry already *starts with* it.

### From the list to previews

`MainWindow` subscribes to `WindowListViewModel.WindowsConfigs.CollectionChanged` and forwards it to `FloatingWindowRegistry.SynchronizeWithCollectionChange`: Add creates a `FloatingWindow`, Remove closes it, Reset rebuilds. One preview exists per listed window even when floating previews are hidden. See [Floating previews](floating-previews.md).

### Active-window highlight

The highlight is **not** polled from the OS. `FloatingPreviewCoordinator` tracks the active preview, set by a click/hover on a preview, a main-list click, or a keybind activation (`IWindowKeybindActivator.WindowActivated`). It raises `ActivePreviewChanged`; `MainWindow.OnActivePreviewChanged` sets `WindowListViewModel.ActiveWindowId`, and `MainWindow.axaml` draws the row highlight through `StringEqualsMultiConverter`.

## 5. Main list commands

Defined in `App/ViewModels/MainWindowViewModel.cs`; each command wraps a delegate injected by `MainWindow`'s constructor (the view model stays UI-agnostic).

| Command | Trigger | Implementation |
| --- | --- | --- |
| `ActivateWindowCommand` | row click | `MainWindow.ActivateWindowAsync` → `FloatingWindow.ActivateFromHostAsync()` (needs a preview in the registry) |
| `BringPreviewHereCommand` | context menu (hidden when `ShowFloatingWindows` is off) | coordinator `RevealPreview` + `FloatingWindow.MoveNextTo` (`PreviewPlacement.NextTo`) |
| `AddToBlacklistCommand` | context menu (passes the title) | `WindowBlacklistCoordinator.AddToBlacklist` |
| `AddToTemporaryBlacklistCommand` | context menu (passes the id) | `WindowBlacklistCoordinator.AddToTemporaryBlacklist` |
| `RenameWindowCommand` | context menu (passes the id) | `MainWindow.RenameWindowTitleAsync` |
| `OpenSettingsCommand`, `OpenFiltersCommand`, `OpenConfigFolderCommand`, `OpenLogsFolderCommand` | menu / empty-state link | see [Settings and UI](settings-and-ui.md) |

The context menu is built in code (`MainWindow.CreateWindowListContextMenu`, items via `CreateWindowListMenuItem` and `App/Controls/ContextMenuCommand.cs`). It reads `container.DataContext as WindowConfig` **at click time**, because list containers are recycled. The preview context menu (`FloatingWindow.axaml.cs`) repeats blacklist, temporary blacklist and rename through `IFloatingWindowHost`, and adds "Reset preview stream".

## 6. Rename flow

1. Trigger: main-list menu or preview menu (`IFloatingWindowHost.RenameWindowTitleAsync`).
2. `MainWindow.RenameWindowTitleAsync(windowId)` reads the stored original title from the preview's `WindowConfig.OriginalWindowTitle` and opens `RenameWindow.ShowAndWaitForResultAsync(currentTitle, storedOriginal)`.
3. `RenameViewModel` (`App/ViewModels/RenameViewModel.cs`): `ConfirmCommand` (trimmed text, `null` if blank), `CancelCommand`, `RestoreOriginalCommand` (enabled when `HasOriginalTitle`). One session at a time (`TaskCompletionSource`).
4. `WinAccessorBase.TryRenameWindowAsync`. On `false` nothing changes (always the case for KWin native windows).
5. `OriginalTitleTracker.Resolve(titleBeforeRename, storedOriginal, newTitle)` keeps the first original title and returns `""` when the window is renamed back.
6. The list item and the preview are updated (`FloatingWindow.UpdateWindowTitle`).
7. Persistence happens only through the preview settings (`ConfigFileAccessor.SaveFloatingWindowSettings` when the preview closes).

## 7. Recipes

### Add a platform accessor

1. Create `Lib/WindowAccess/Accessors/<Name>WinAccessor.cs` deriving from `WinAccessorBase`. Return `null` on enumeration failure, exclude `Environment.ProcessId`, trim titles, cache process names (`ProcessNameCache`), pick a non-colliding id format.
2. Select it in `RuntimeWinAccessorFactory.Create`; if it must be combined with another accessor, extend `CompositeWinAccessor.Route`.
3. Add detection to `LinuxSessionDetector` if needed.
4. Check `RuntimePreviewFrameProviderFactory` (receives the same accessor) and `WindowKeybindActivator`.
5. Tests: `src/WindowSwitcher.Tests/Platform/<Name>AccessorTests.cs`, `RuntimeWinAccessorFactoryTests`. Internals are visible to the test assembly.
6. Update this page, [Platform matrix](../architecture/platform-matrix.md), and the README platform table.

### Add a per-window action to the main list

1. `MainWindowViewModel`: new command property + constructor delegate + `ArgumentNullException.ThrowIfNull`.
2. `MainWindow.axaml.cs`: pass the delegate, implement the handler, add a `CreateWindowListMenuItem(...)` entry.
3. For previews too: add it to `App/Windows/Abstractions/IFloatingWindowHost.cs`, implement in `MainWindow`, add the menu item in `FloatingWindow`.
4. Update every constructor call in `src/WindowSwitcher.Tests/Windows/MainWindowViewModelTests.cs`.
5. Update the mock-up (`docs/mock-up/index.html`) first, then README if user-visible.

### Change filter semantics

Touch `WindowListViewModel.ApplyWindowsWithFilters`, `ConfigFileWindowFilterSettingsProvider` (comparers, blank entries), `IWindowFilterSettingsProvider` (settings record), `PrefixListService.Normalize` (write-time normalization), `WindowBlacklistCoordinator`, and the UI (`App/Windows/Settings/FilterSettingsPage.axaml`, `PrefixListEditor`). Tests: `WindowListViewModelTests`, `PrefixListServiceTests`, `PrefixListViewModelTests`. Update the README "Select windows with filters" section.

## 8. Invariants and gotchas

- **`null` vs empty** is meaningful everywhere: `null` keeps the current list, previews and recent snapshot (`WinAccessorBaseTests`, `WindowListViewModelTests.FetchWindowsWithFiltersAsync_KeepsWindows_WhenSnapshotIsUnavailable`).
- Only `RefreshWindowsAsync` updates the recent snapshot.
- The active window id is only available on Windows; keybind cycling falls back elsewhere to the last client activated by a keybind or reported by `FloatingPreviewCoordinator` through `NotifyWindowActivated`.
- **Two `WindowConfig` instances per window**: the list item and the preview config (a clone loaded from `config.json`). The 250 ms refresh updates only the list item's title, so external title changes do not reach the preview label.
- A window whose title stops matching the whitelist disappears and its preview closes; when it reappears it gets a new preview placed from its persisted `ConfigKey`.
- `WindowBlacklistCoordinator` and `ConfigFileWindowFilterSettingsProvider` have no direct tests.
- Integration tests for the Windows accessor carry `[Trait("Category", "Integration")]` and skip on other platforms.

## Tests

`src/WindowSwitcher.Tests/Platform/`: `WinAccessorBaseTests`, `WindowsWinAccessorTests`, `WindowsForegroundActivationTests`, `X11EwmhWindowAccessorTests`, `KWinWaylandWindowAccessorTests`, `CompositeWinAccessorTests`, `RuntimeWinAccessorFactoryTests`, `LinuxSessionDetectorTests`, `ProcessNameCacheTests`.
`src/WindowSwitcher.Tests/Windows/`: `WindowListViewModelTests`, `MainWindowViewModelTests`, `RenameViewModelTests`, `PrefixListServiceTests`, `PrefixListViewModelTests`.
