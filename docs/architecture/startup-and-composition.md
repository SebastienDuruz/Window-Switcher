# Startup, composition and shutdown

How the process starts, how services are composed, and the order in which they stop.

Files: `src/WindowSwitcher/Program.cs`, `App.axaml`, `App.axaml.cs`, `Hosting/AppLogging.cs`, `Hosting/AppServiceProvider.cs`, `Hosting/PlatformServiceCollectionExtensions.cs`, `Windows/MainWindow.axaml.cs`.

## Sequence

```mermaid
sequenceDiagram
    participant P as Program.Main
    participant L as AppLogging
    participant C as AppServiceProvider
    participant A as App
    participant M as MainWindow
    participant K as Keyboard pipeline

    P->>P: single-instance Mutex (exit silently if taken)
    P->>L: Initialize() (before any static ILogger is touched)
    P->>C: Initialize() (build container, resolve nothing)
    P->>A: StartWithClassicDesktopLifetime
    A->>A: ctor: telemetry Initialize, config load failure report, global exception handlers
    A->>A: OnFrameworkInitializationCompleted
    A->>A: StaticData.CheckFolders, apply highlight color, app_started metric
    A->>M: new MainWindow()
    M->>M: build view models and UI services, start window list polling
    A->>K: StartGlobalKeyboardPipelineAsync (fire and forget)
    K->>K: keybind runtime StartAsync, then keyboard service StartAsync
```

### 1. `Program.Main`

1. **Single instance:** a named `Mutex` (`{8A6F0BA4-B5B1-45fd-A8CF-71F04B6BDE8F}`). A second instance returns immediately, without log or UI.
2. **Logging first:** `AppLogging.Initialize()`. Most classes hold `static readonly ILogger Logger = Log.ForContext<T>()`, bound at type initialization, so nothing that logs may be touched before this call.
3. **Container:** `AppServiceProvider.Initialize()` builds the `ServiceProvider` but resolves nothing.
4. **Avalonia:** `BuildAvaloniaApp().StartWithClassicDesktopLifetime(args)`, with Skia, Inter font, and per-OS rendering modes:

   | Platform | Rendering modes (in order) |
   | --- | --- |
   | Windows | Vulkan, AngleEgl, Software |
   | Linux, Wayland session (app runs through XWayland) | Glx, Software — EGL/Vulkan popups can make KWin disconnect XWayland (KDE bug 529446) |
   | Linux X11, `EGL_PLATFORM=x11` | Egl, Vulkan, Glx, Software |
   | Linux X11, otherwise | Vulkan, Egl, Glx, Software |

5. `catch` logs `Fatal` and rethrows; `finally` flushes logs and releases the mutex.

### 2. `App` constructor

1. `AppServiceProvider.Initialize()` again (no-op; covers the designer path).
2. Resolves `IAppTelemetry` and calls `Initialize()`. In Sentry builds this is the first access to `ConfigFileAccessor` (it reads the DSN and installation id), so `config.json` is loaded here.
3. `CaptureConfigurationLoadFailureIfNeeded()`: if the config could not be read, logs a warning and sends the only handled Sentry event (`config_load_failure`).
4. Subscribes `Dispatcher.UIThread.UnhandledException`, `AppDomain.CurrentDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException` (capture sources `dispatcher_unhandled`, `appdomain_unhandled`, `task_unobserved`).

`App.Initialize()` loads `App.axaml`: dark Fluent theme, `Theming/AppTheme.axaml`, ColorPicker styles, and the **tray icon** (Open / Exit).

### 3. `App.OnFrameworkInitializationCompleted`

1. `StaticData.CheckFolders()` creates the data folder.
2. `ApplyHighlightColorFromConfig()` → `HighlightColorApplier.Apply`.
3. `RecordApplicationStartupTelemetry()` resolves `IPlatformAppInfoProvider` (on Linux this builds `WinAccessorBase` and `IPreviewFrameProvider` early) and sends `window_switcher.app_started`.
4. `new Windows.MainWindow()` and `desktop.Exit += OnDesktopExit`.
5. Starts the keyboard pipeline without awaiting: `IGlobalWindowKeybindRuntimeService.StartAsync`, then `IGlobalKeyboardService.StartAsync`; the result is reported to `IGlobalKeyboardStartupStatusService` (`ReportStarted` / `ReportStartupFailure`).

### 4. `MainWindow` constructor

`MainWindow` is the de-facto UI composition root. It resolves `WinAccessorBase`, `IPreviewFrameProvider`, `IFloatingWindowSettingsService`, `IMainWindowConfigurationService`, `IWindowKeybindActivator` (and, for the settings window, `IWindowKeybindManager`, `IWindowKeybindTargetCatalogService`, `IGlobalKeyboardStartupStatusService`, `IKeyboardLayout`, `IPlatformAppInfoProvider`, `IAppUpdateService`). It creates with `new`:

- `AvaloniaViewModelDispatcher`, `WindowListViewModel` (with `WindowAccessorWindowSnapshotProvider` and `ConfigFileWindowFilterSettingsProvider`), `MainWindowViewModel` (commands from delegates);
- `FiltersViewModel` with two `PrefixListViewModel`/`PrefixListService`;
- `FloatingWindowRegistry`, `FloatingPreviewCoordinator`, `WindowBlacklistCoordinator`, `RenameWindow`;
- the settings window on demand (`CreateSettingsWindow`);
- `MissingDependencyNotificationService` (Linux) and `StartupUpdateNotificationService` (checks for updates after 10 s and opens `Settings > About` if one exists).

If `StartMinimized` is set it posts `HideToTray`.

## Dependency injection

`AppServiceProvider` is a static wrapper around a `Microsoft.Extensions.DependencyInjection` `ServiceProvider`. All registrations are **singletons**, declared in `PlatformServiceCollectionExtensions.AddPlatformServices`. View models are never registered.

| Service | Windows | Linux |
| --- | --- | --- |
| `IFloatingPreviewPolicy` | `WindowsFloatingPreviewPolicy` | `LinuxFloatingPreviewPolicy` |
| `INativeThumbnailRenderer` | `WindowsDwmNativeThumbnailRenderer` | `NoOpNativeThumbnailRenderer` |
| `IFloatingWindowHandleConfigurator` | `WindowsFloatingWindowHandleConfigurator` | `NoOpFloatingWindowHandleConfigurator` |
| `IPlatformAppInfoProvider` | `WindowsPlatformAppInfoProvider` | `LinuxPlatformAppInfoProvider` |

Shared registrations: `PlatformCapabilityStatus`; `WinAccessorBase` (`RuntimeWinAccessorFactory().Create()`); `IPreviewFrameProvider` (`RuntimePreviewFrameProviderFactory.Create(accessor)`); `IGlobalKeyboardListenerFactory` + `IGlobalKeyboardListener`; `IKeyboardLayout` (`RuntimeKeyboardLayoutFactory.Create()`); `HttpClient`; `IAppUpdateService` (`StoreManagedAppUpdateService` when the assembly metadata `TelemetryDistributionChannel` is `windows_store`, otherwise `GitHubAppUpdateService`); `IGlobalKeyboardStartupStatusService`; `IGlobalKeyboardService`; `IWindowKeybindManager`; `IWindowKeybindTargetCatalogService`; `IWindowKeybindActivator`; `IGlobalWindowKeybindRuntimeService`; `IAppTelemetry` (Sentry or no-op, see [Logging and telemetry](logging-and-telemetry.md)); `IFloatingWindowSettingsService`; `IMainWindowConfigurationService`.

Outside the container: `ConfigFileAccessor` (static `GetInstance()`), `StaticData`, `LinuxDependencies`, `LinuxSessionDetector`.

### Adding a service

1. Define the interface in `WindowSwitcher.Lib` (OS-facing) or `src/WindowSwitcher/ViewModels/Abstractions/` (consumed by a view model).
2. Register it in `AddPlatformServices`. Branch only on `OperatingSystem.Is*()` there; session/desktop decisions belong in a `Runtime*Factory`.
3. View models receive it through their constructor; `MainWindow` resolves it and passes it in.
4. Extend `src/WindowSwitcher.Tests/Hosting/PlatformServiceCollectionExtensionsTests.cs` if resolution or sharing matters.

## Shutdown

Closing the main window quits the application (the tray "Exit" item calls `MainWindow.Close()`).

1. Because `MainWindow` uses `ClosingBehavior="OwnerAndChildWindows"`, Avalonia first asks owned windows (the settings window when it was shown with the main window as owner) to close with `WindowCloseReason.OwnerWindowClosing`; `UtilityWindowService` lets them close, so the main window closes on the first click. `MainWindow.OnClosing` then sets `StaticData.AppClosing = true` (the remaining utility windows and floating previews really close), cancels the update notification, unsubscribes events and disposes `FloatingPreviewCoordinator`, closes the settings and rename windows, disposes the missing-dependency notification, closes every floating preview (`FloatingWindowRegistry.CloseAll`, which persists their layout), writes user settings, and disposes `WindowListViewModel`.
2. `App.OnDesktopExit` (`async void`), in this order:
   1. cancel the keyboard pipeline token;
   2. `IGlobalWindowKeybindRuntimeService.StopAsync()`;
   3. `IGlobalKeyboardService.StopAsync()`;
   4. `CompleteShutdownAsync`: telemetry shutdown (Sentry flush, 2 s) → `AppServiceProvider.DisposeAsync()` (disposes created singletons) → `AppLogging.CloseAndFlushAsync()`.
3. `Program.Main` `finally`: flush logs again, release the mutex.

Keep telemetry shutdown before container disposal, and stop failures at `Debug` level (see the logging levels in `AGENTS.md`).

## Tests

`Hosting/PlatformServiceCollectionExtensionsTests.cs` (shared instances, Linux dependency status lines), `SentryAppTelemetryTests` in `AppExceptionTests.cs` (Sentry builds only), `NoOpAppTelemetryTests.cs`.
