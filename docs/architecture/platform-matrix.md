# Platform matrix

Which implementation runs on which platform, and where the decision is made.

## Detection

| Question | Code | Rule |
| --- | --- | --- |
| Operating system | `OperatingSystem.IsWindows()` / `IsLinux()` | Anything else throws `PlatformNotSupportedException` in DI. |
| Linux session | `LinuxSessionDetector.GetSessionKind()` (`src/WindowSwitcher.Lib/Data/Platform/Commands/Dependencies/`) | `XDG_SESSION_TYPE` (`x11`/`wayland`), else `WAYLAND_DISPLAY` → Wayland, else `DISPLAY` → X11, else `Unsupported`. |
| Linux desktop | `LinuxSessionDetector.GetDesktopKind()` | `Kde` when a `:`-separated entry of `XDG_CURRENT_DESKTOP` equals `kde` (case-insensitive). |
| EGL preference | `LinuxEglPlatformConfigurator.IsX11Configured` | `EGL_PLATFORM=x11` set before process start. |
| Store build | assembly metadata `TelemetryDistributionChannel == windows_store` | Selects the update service. |

Where decisions are made:

- **DI** (`src/WindowSwitcher/Hosting/PlatformServiceCollectionExtensions.cs`) branches only on the OS.
- **`RuntimeWinAccessorFactory`**, **`RuntimePreviewFrameProviderFactory`** (`Data/Platform/WindowAccess/Factories/`), **`RuntimeGlobalKeyboardListenerFactory`** and **`RuntimeKeyboardLayoutFactory`** (`Data/Platform/Keybinds/Factories/`) branch on session and desktop.
- **`Program.BuildAvaloniaApp`** chooses the Avalonia rendering modes (see [Startup](startup-and-composition.md#1-programmain)).

## Implementation table

| Concern | Windows | Linux X11 | Linux Wayland, KDE Plasma | Linux Wayland, other desktop |
| --- | --- | --- | --- | --- |
| Window listing/activation | `WindowsWinAccessor` (Win32) | `X11EwmhWindowAccessor` | `CompositeWinAccessor` = EWMH (XWayland windows) + `KWinWaylandWindowAccessor` (native windows, KWin scripts over D-Bus) | `X11EwmhWindowAccessor` (XWayland windows only) |
| Rename | `SetWindowText` | EWMH `_NET_WM_NAME` | XWayland only; native windows cannot be renamed | XWayland only |
| OS active window id | yes (`GetForegroundWindow`) | no | no | no |
| Preview rendering | DWM thumbnail (`WindowsDwmNativeThumbnailRenderer`), `NoOpPreviewFrameProvider` | `X11PreviewFrameProvider` (XComposite + XDamage, CPU) | `PipeWireFrameProvider` (XDG ScreenCast portal) | `PipeWireFrameProvider` |
| Preview policy | `WindowsFloatingPreviewPolicy` (native thumbnail, border) | `LinuxFloatingPreviewPolicy` (frame control, no border) | same | same |
| Preview GPU path | n/a (DWM) | CPU only | DMA-BUF/EGL when Avalonia runs on EGL, else CPU; under Wayland the app forces GLX, so CPU in practice | same |
| Global keyboard | `WindowsGlobalKeyboardListener` (`WH_KEYBOARD_LL` + `RegisterHotKey`) | `LinuxGlobalKeyboardListener` (evdev grab + uinput) | same | same |
| Keyboard layout (shortcut key names) | `WindowsKeyboardLayout` (`MapVirtualKeyEx`, capture only) | `X11KeyboardLayout`, active XKB group | `X11KeyboardLayout` through Xwayland, first XKB group | same |
| App info | `WindowsPlatformAppInfoProvider` | `LinuxPlatformAppInfoProvider` | same | same |
| Floating handle tweaks | `WindowsFloatingWindowHandleConfigurator` (hide from Alt+Tab) | no-op | no-op | no-op |
| Avalonia renderer | Vulkan → AngleEgl → Software | Vulkan/Egl → Glx → Software | Glx → Software (KDE bug 529446) | Glx → Software |

There is **no cross-fallback** between X11 capture and PipeWire: an unavailable backend gives a `NoOpPreviewFrameProvider` and a missing-dependency report.

## Linux runtime dependencies

| Dependency | Needed for | Missing behavior |
| --- | --- | --- |
| `libX11`, XComposite, XDamage (XRender, MIT-SHM optional) | X11 listing and capture | No listing / NoOp previews |
| `libpipewire-0.3.so.0` + bundled `libwindowswitcher-pipewire.so` | Wayland previews | NoOp previews, reported via `LinuxDependencies.ReportMissingOnce` |
| `xdg-desktop-portal` + desktop backend | Wayland previews | Portal errors logged, no preview |
| KWin D-Bus `org.kde.KWin /Scripting`, `XDG_RUNTIME_DIR` | native Wayland windows on KDE | Only XWayland windows listed |
| Read `/dev/input/event*`, write `/dev/uinput` | Global shortcuts | `LinuxInputAccessException` → banner in `Settings > Keybinds` |

Diagnostic snapshot: `PlatformCapabilityStatus` (filled by the factories) and `LinuxPlatformAppInfoProvider.GetSnapshot()`; see [Diagnostics and updates](../features/diagnostics-and-updates.md).

## Supporting a new platform or session

1. Window access: see the recipe in [Window discovery](../features/window-discovery-and-filters.md#add-a-platform-accessor).
2. Previews: see [Preview capture](../features/preview-capture.md#add-a-preview-backend).
3. Keyboard: see [Global keybinds](../features/global-keybinds.md#add-a-platform-listener).
4. DI: add the OS branch in `AddPlatformServices` (policies, renderer, handle configurator, app info provider).
5. Update this table, the README "Platform support" table, and the factory tests (`RuntimeWinAccessorFactoryTests`, `PreviewFrameProviderFactoryTests`, `RuntimeGlobalKeyboardListenerFactoryTests`, `PlatformServiceCollectionExtensionsTests`).
