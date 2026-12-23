# Architecture overview

Window Switcher is a .NET 10 / Avalonia 12 desktop application that lists the windows of other applications, shows the selected ones as live, always-on-top floating previews, and activates them on click or global shortcut. It runs on Windows and Linux (X11, Wayland through XWayland, and native Wayland windows on KDE Plasma). It never injects code into the target applications.

Read this page first, then the page of the area you are changing (see the [documentation index](../README.md)).

## Projects

| Project | Path | Role |
| --- | --- | --- |
| `WindowSwitcher` | `src/WindowSwitcher/` | Avalonia UI: windows, views, view models, UI services, composition root, logging and telemetry setup. `WinExe`. |
| `WindowSwitcher.Lib` | `src/WindowSwitcher.Lib/` | Everything that talks to the operating system: window access, preview capture, global keyboard, configuration file, updates, platform diagnostics. Also builds the native PipeWire adapter (`libwindowswitcher-pipewire.so`) on Linux. |
| `WindowSwitcher.Tests` | `src/WindowSwitcher.Tests/` | xUnit v3 unit and integration tests for both projects (`InternalsVisibleTo` is granted by both). |
| `_build` | `build/` | Console app that produces the Windows installer, the Linux AppImage, and the `.deb`, `.rpm` and pacman packages. See [Build and packaging](../development/build-and-packaging.md). |

Dependency direction: `WindowSwitcher` → `WindowSwitcher.Lib`. The Lib never references the UI project. Tests reference both.

## Layers

```mermaid
flowchart TB
    subgraph UI["src/WindowSwitcher (UI)"]
        V["Views<br/>Windows/*.axaml, Settings/*.axaml"]
        VM["ViewModels<br/>ViewModels/*.cs (UI-agnostic)"]
        US["UI services<br/>Windows/Services/*"]
        H["Composition root<br/>Program, App, Hosting/*"]
        D["Diagnostics<br/>Serilog sinks, Sentry"]
    end
    subgraph LIB["src/WindowSwitcher.Lib"]
        CFG["ConfigFileAccessor + Models"]
        WA["WindowAccess<br/>accessors, preview frames"]
        KB["Keybinds<br/>listeners, runtime, manager"]
        SYS["SystemInfo, Policies, Commands,<br/>Diagnostics, Updates, Interop"]
    end
    OS[("OS APIs<br/>Win32/DWM, X11, KWin D-Bus,<br/>PipeWire/portal, evdev/uinput")]

    V --> VM
    V --> US
    VM -->|interfaces in ViewModels/Abstractions| US
    US --> LIB
    H --> LIB
    WA --> OS
    KB --> OS
    SYS --> OS
```

| Layer | Folder | Rules (from [`AGENTS.md`](../../AGENTS.md)) |
| --- | --- | --- |
| Views and code-behind | `src/WindowSwitcher/Windows/`, `Controls/`, `Theming/` | No business logic. Code-behind is excluded from coverage, so logic placed there is not measured. |
| View models | `src/WindowSwitcher/ViewModels/` | UI-agnostic, no I/O, no OS calls. Dependencies are interfaces from `ViewModels/Abstractions/` or delegates injected by the view. Testable without the Avalonia runtime. |
| UI services | `src/WindowSwitcher/Windows/Services/` | Glue between Avalonia windows, view models, and Lib services (floating window registry, preview coordinator, config-backed providers, notification services). |
| Composition root | `src/WindowSwitcher/Program.cs`, `App.axaml.cs`, `Hosting/` | Logging, DI container, startup and shutdown order. |
| Platform library | `src/WindowSwitcher.Lib/Data/Platform/` | All OS-specific code and P/Invoke. Every public API needs XML documentation. |
| Configuration | `src/WindowSwitcher.Lib/Data/ConfigFileAccessor.cs`, `Models/` | Only access path to `config.json`. |

## Folder map of `WindowSwitcher.Lib/Data/Platform`

| Folder | Content | Doc |
| --- | --- | --- |
| `WindowAccess/Accessors/` | `WinAccessorBase` and its Windows, X11/EWMH, KWin and composite implementations | [Window discovery](../features/window-discovery-and-filters.md) |
| `WindowAccess/PreviewFrames/` | `IPreviewFrameProvider` and the X11, PipeWire and no-op frame providers | [Preview capture](../features/preview-capture.md) |
| `WindowAccess/Factories/` | `RuntimeWinAccessorFactory`, `RuntimePreviewFrameProviderFactory` | [Platform matrix](platform-matrix.md) |
| `Keybinds/` | Global keyboard listeners (Windows hook, Linux evdev/uinput), keybind models, runtime, manager, activator | [Global keybinds](../features/global-keybinds.md) |
| `Policies/` | Per-OS floating preview policy, DWM thumbnail renderer, window handle configurator | [Floating previews](../features/floating-previews.md) |
| `SystemInfo/` | Abstractions for policies, renderers, app info provider | [Diagnostics and updates](../features/diagnostics-and-updates.md) |
| `Diagnostics/` | `PlatformCapabilityStatus`, per-OS app info providers | [Diagnostics and updates](../features/diagnostics-and-updates.md) |
| `Commands/` | Linux session detection and missing dependency registry (`Commands/Dependencies/`) | [Platform matrix](platform-matrix.md) |
| `Graphics/` | `LinuxEglPlatformConfigurator` (EGL selection) | [Preview capture](../features/preview-capture.md) |
| `Interop/` | `User32Functions`, `Kernel32Functions`, `DwmFunctions` | — |

Other Lib folders: `Data/Updates/` (GitHub and Store update services), `Data/Diagnostics/Logging/` (`RepeatedLogEventFilter`), `Data/StaticData.cs` (paths and global flags), `Models/` (config, preview request, platform info and update result records).

> `AGENTS.md` says OS-specific code must live in `Data/Platform/WindowAccess`; in practice it lives under `Data/Platform/` as a whole (keybinds, policies, interop are siblings of `WindowAccess`). Keep new OS code under `Data/Platform/` next to the subsystem it belongs to.

## Main runtime objects

| Object | Lifetime | Created by | Role |
| --- | --- | --- | --- |
| `ConfigFileAccessor` | process-wide `Lazy` singleton (not in DI) | `ConfigFileAccessor.GetInstance()` | Reads, normalizes, and atomically writes `config.json`. |
| `WinAccessorBase` | DI singleton | `RuntimeWinAccessorFactory` | Lists, activates, renames windows. |
| `IPreviewFrameProvider` | DI singleton | `RuntimePreviewFrameProviderFactory` | Streams preview frames on Linux (no-op on Windows, which uses DWM thumbnails). |
| `IGlobalKeyboardListener` / `IGlobalKeyboardService` | DI singletons | listener: `RuntimeGlobalKeyboardListenerFactory`; service: DI (`GlobalKeyboardService`) | System-wide key events and interception. |
| `IKeyboardLayout` | DI singleton | `RuntimeKeyboardLayoutFactory` | Names key positions after the active layout, for shortcut capture and the runtime's resolution of Linux key events. |
| `IGlobalWindowKeybindRuntimeService`, `IWindowKeybindManager`, `IWindowKeybindActivator` | DI singletons | DI | Matches shortcuts and activates targets. |
| `MainWindow` | app lifetime | `App.OnFrameworkInitializationCompleted` | Hosts the window list and builds every UI service and view model by hand. |
| `WindowListViewModel` | main window lifetime | `MainWindow` | Polls the accessor every 250 ms and applies filters. |
| `FloatingWindowRegistry` + `FloatingWindow` | main window lifetime | `MainWindow` | One floating preview per listed window. |
| `FloatingPreviewCoordinator` | main window lifetime | `MainWindow` | Tracks the active preview, applies "hide active preview". |

## Cross-cutting design decisions

- **No settings event bus.** A setting reaches the runtime in one of three ways: an `applyAction` delegate pushed by `SettingsViewModel` (`MainWindow.ApplySettings`), a read at use time (`IFloatingWindowSettingsService`, `ConfigFileAccessor`), or polling (filters are re-read on every 250 ms refresh). See [Settings and UI](../features/settings-and-ui.md).
- **Platform choice happens in two places.** DI branches only on the OS (`PlatformServiceCollectionExtensions`). Session (X11/Wayland) and desktop (KDE) choices are made inside the `Runtime*Factory` classes. See [Platform matrix](platform-matrix.md).
- **Service locator in the UI.** `AppServiceProvider.GetRequiredService<T>()` is called from `App`, `MainWindow`, and `FloatingWindow`. View models never call it: they receive interfaces or delegates.
- **`null` means "unknown", empty means "none".** Accessors return `null` when they cannot read, and consumers keep their previous state.
- **Graceful degradation.** Missing optional dependencies (PipeWire, portal, input permissions, KWin) never stop the application: the feature is disabled, logged, reported in `Settings > About`, and, on Linux, shown once in a dependency dialog.

## Threading model

| Thread | What runs there |
| --- | --- |
| Avalonia UI thread | Views, view model property changes, `WindowListViewModel.ApplyWindowsWithFilters`, floating window updates. Marshal with `Dispatcher.UIThread` or `IViewModelDispatcher`. |
| Thread pool | Window list polling (`PeriodicTimer`), accessor native calls, the single-reader Windows shortcut queue, Linux evdev reader loops (blocking reads), event processor and reconciliation loop, update checks, startup of the keyboard pipeline (`ConfigureAwait(false)`). |
| Dedicated threads | Windows low-level keyboard hook thread, X11 keyboard layout watcher (`LongRunning`), PipeWire stream callbacks (native), X11 capture sessions. |

Events raised from background threads (`LinuxDependencies.DependencyMissing`, `IGlobalKeyboardStartupStatusService.StatusChanged`, `IWindowKeybindActivator.WindowActivated`) must be marshalled to the UI thread by their consumer.

## Where to go next

- Startup, DI, and shutdown: [Startup and composition](startup-and-composition.md)
- `config.json`: [Configuration](configuration.md)
- Logs and Sentry: [Logging and telemetry](logging-and-telemetry.md)
- Which implementation runs where: [Platform matrix](platform-matrix.md)
