# Diagnostics, dependency reporting and updates

What `Settings > About` shows, how missing Linux dependencies are reported, and how updates are checked.

## Platform diagnostics

| Type | File | Role |
| --- | --- | --- |
| `PlatformCapabilityStatus` | `src/WindowSwitcher.Lib/Data/Platform/Diagnostics/` | DI singleton holding a `PlatformCapabilitySnapshot(Session, WindowBackend, PreviewBackend, PreviewAvailable, LastFailure)`; filled by `RuntimePreviewFrameProviderFactory`. `Update`, `ReportFailure`. |
| `IPlatformAppInfoProvider` | `Data/Platform/SystemInfo/Abstractions/` | `GetSnapshot()` → `PlatformAppInfoSnapshot` (`src/WindowSwitcher.Lib/Models/`). |
| `LinuxPlatformAppInfoProvider` | `Data/Platform/Diagnostics/` | UI backend (X11/Wayland), preview mode, dependency status lines `session:`, `window-control:`, `preview:`, optional `last-failure:`, `reported-missing:`. |
| `WindowsPlatformAppInfoProvider` | same | Preview mode "Desktop Window Manager (DWM)", dependency status "N/A". |
| `AppInfoViewModel` | `src/WindowSwitcher/ViewModels/` | About page: version, OS, .NET runtime, architecture, UI backend, config path, preview mode, dependency status, update state and commands. |

The `window-control` line shows `KWin script` when the composite accessor is active on KDE Plasma (used by README troubleshooting). Diagnostics never trigger a backend fallback.

## Missing Linux dependencies

- `LinuxDependencyRegistry` / static facade `LinuxDependencies` (`Data/Platform/Commands/Dependencies/`): `ReportMissingOnce(name)` raises `DependencyMissing` the first time only, **on the caller's thread**; `GetReportedMissing()`.
- Reporter: `RuntimePreviewFrameProviderFactory` is currently the only caller (the two PipeWire libraries).
- `MainWindow` marshals `DependencyMissing` to the UI thread and calls `MissingDependencyNotificationService`, which shows one dialog (text from `DependencyNotificationDialogContent`); names reported before the window existed are shown at startup.
- Keyboard access problems are reported separately through `IGlobalKeyboardStartupStatusService` (banner on the Keybinds page).

## Updates

| Type | File | Behavior |
| --- | --- | --- |
| `IAppUpdateService` | `src/WindowSwitcher.Lib/Data/Updates/Abstractions/` | Checks for a newer version and handles the user-selected update action. The result indicates whether the app needs to close. |
| `GitHubAppUpdateService` | `Data/Updates/` | Checks the latest stable GitHub release and selects the exact asset name for its version and the current platform and architecture. For integrated updates, it validates the release download URL, downloads the asset to a staging file, and verifies the SHA-256 against GitHub's asset digest before handing off. Other builds or releases without a matching asset open downloads in the browser and keep the app running: the release page on Linux, where the user picks the AppImage, `.deb`, `.rpm` or pacman file, and the asset itself on Windows. |
| `InstalledUpdate` | `Data/Platform/WindowAccess/Updates/` | Detects the running AppImage through `APPIMAGE` or a Windows executable matching the NSIS installation registry entry. Stages the Linux download alongside the AppImage for atomic replacement. Stages the Windows installer in the user's temporary directory. |
| `StoreManagedAppUpdateService` | `Data/Updates/` | Always "Updates are managed by Microsoft Store." |

Selection: DI picks the Store service when the assembly metadata `TelemetryDistributionChannel` is `windows_store` (set by the packaging build). Flow: `StartupUpdateNotificationService` waits 10 s, checks, and opens `Settings > About` if an update exists; the About page checks again when shown (throttled to 5 min).

The user selects **Update and restart** to begin. A download failure, missing digest, or checksum mismatch keeps the current app running. Once the verified update is handed off, the app saves its settings and closes:

- **AppImage:** a shell process waits for the app to exit, renames the verified file over the original, and runs it from the same path. The AppImage's directory must be writable. The previous image remains available if the rename fails, and the shell relaunches it.
- **Windows NSIS:** the installer waits for the old process and acquires the single-instance mutex. It installs into the existing registered directory and relaunches the app on success. If installation cannot complete, NSIS reports the failure and the installer can be run again to repair the installation.

## Recipes

- **Add a diagnostic line:** extend `PlatformCapabilitySnapshot` or the provider's `DependencyStatus` builder, then `AppInfoViewModel` and `AboutSettingsPage.axaml`; tests in `PlatformServiceCollectionExtensionsTests` (status lines) and `AppInfoViewModelTests`. Never include window titles or user paths other than the config path.
- **Report a new optional dependency:** call `LinuxDependencies.ReportMissingOnce("<name>")` where the absence is detected; the dialog and the About page pick it up. Document it in the README "Linux runtime dependencies" section and in [Platform matrix](../architecture/platform-matrix.md#linux-runtime-dependencies).

## Tests

`Services/GitHubAppUpdateServiceTests`, `Services/StoreManagedAppUpdateServiceTests`, `Platform/LinuxDependencyRegistryTests`, `Platform/LinuxSessionDetectorTests`, `Windows/AppInfoViewModelTests`, `Windows/DependencyNotificationDialogContentTests`.
