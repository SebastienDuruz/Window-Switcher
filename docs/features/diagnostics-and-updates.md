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
- Reporters: `RuntimePreviewFrameProviderFactory` (PipeWire libraries), other platform components.
- `MainWindow` marshals `DependencyMissing` to the UI thread and calls `MissingDependencyNotificationService`, which shows one dialog (text from `DependencyNotificationDialogContent`); names reported before the window existed are shown at startup.
- Keyboard access problems are reported separately through `IGlobalKeyboardStartupStatusService` (banner on the Keybinds page).

## Command runner and system info

- `ICommandRunner.RunAsync(CommandRequest, ct)` (`CommandRequest.ForExecutable` / `ForShell`, default timeout 5 s) → `CommandResult(ExitCode, StandardOutput, StandardError, TimedOut)` (`IsSuccess` = not timed out and exit code 0). `ProcessCommandRunnerBase` kills the process tree on timeout or cancellation. Shells: `/bin/bash -lc` (Linux), `cmd.exe /c` (Windows).
- `SystemInfoService` (`whoami`, `dotnet --version`) is registered but not used by the application.

## Updates

| Type | File | Behavior |
| --- | --- | --- |
| `IAppUpdateService` | `src/WindowSwitcher.Lib/Data/Updates/Abstractions/` | `CheckForUpdatesAsync(currentVersion)` → `UpdateCheckResult`; `LaunchUpdateAsync(result)` → `UpdateLaunchResult`. |
| `GitHubAppUpdateService` | `Data/Updates/` | `GET https://api.github.com/repos/SebastienDuruz/Window-Switcher/releases/latest`; compares versions (leading `v` and suffixes stripped); picks the asset (Windows: `.exe` with the architecture; Linux x64: `x86_64` `.AppImage`); launches the asset URL or release page with the shell and asks the app to close. Network/HTTP/JSON errors become a message and a warning log. |
| `StoreManagedAppUpdateService` | `Data/Updates/` | Always "Updates are managed by Microsoft Store." |

Selection: DI picks the Store service when the assembly metadata `TelemetryDistributionChannel` is `windows_store` (set by the packaging build). Flow: `StartupUpdateNotificationService` waits 10 s, checks, and opens `Settings > About` if an update exists; the About page checks again when shown (throttled to 5 min).

## Recipes

- **Add a diagnostic line:** extend `PlatformCapabilitySnapshot` or the provider's `DependencyStatus` builder, then `AppInfoViewModel` and `AboutSettingsPage.axaml`; tests in `PlatformServiceCollectionExtensionsTests` (status lines) and `AppInfoViewModelTests`. Never include window titles or user paths other than the config path.
- **Report a new optional dependency:** call `LinuxDependencies.ReportMissingOnce("<name>")` where the absence is detected; the dialog and the About page pick it up. Document it in the README "Linux runtime dependencies" section and in [Platform matrix](../architecture/platform-matrix.md#linux-runtime-dependencies).

## Tests

`Services/GitHubAppUpdateServiceTests`, `Services/StoreManagedAppUpdateServiceTests`, `Services/SystemInfoServiceTests`, `Services/SystemInfoServiceBehaviorTests`, `Services/PlatformCommandRunnerIntegrationTests`, `Platform/ProcessExecutionTests`, `Models/CommandContractsTests`, `Platform/LinuxDependencyRegistryTests`, `Platform/LinuxSessionDetectorTests`, `Windows/AppInfoViewModelTests`, `Windows/DependencyNotificationDialogContentTests`.
