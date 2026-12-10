# Preview capture backends

How the pixels of a target window are obtained on each platform. How they are displayed in a floating window is in [Floating previews](floating-previews.md).

Path shorthand: `Lib/` = `src/WindowSwitcher.Lib/Data/Platform/`, `PF/` = `Lib/WindowAccess/PreviewFrames/`.

## Overview

| Platform | Mechanism | Produces frames? | Main types |
| --- | --- | --- | --- |
| Windows | DWM thumbnail drawn by the compositor into the floating window | No (`NoOpPreviewFrameProvider`) | `WindowsDwmNativeThumbnailRenderer`, `Lib/Interop/DwmFunctions.cs` |
| Linux X11 / XWayland on X11 session | XComposite pixmap + XDamage, read back with MIT-SHM or `XGetImage`, scaled by XRender or CPU | Yes, CPU BGRA | `X11PreviewFrameProvider`, `X11WindowCaptureSession` |
| Linux Wayland | XDG Desktop Portal ScreenCast → PipeWire stream through a native C adapter | Yes, DMA-BUF (GPU) or CPU BGRA | `PipeWireFrameProvider`, `window_switcher_pipewire.c` |

All Linux frame providers target `PreviewFrameTiming.FramesPerSecond = 20` (`FrameInterval` 50 ms) for every window; the active highlight does not change the cadence.

## Contracts

| Type | File | Notes |
| --- | --- | --- |
| `IPreviewFrameProvider` | `PF/Abstractions/IPreviewFrameProvider.cs` | `StreamAsync(windowId, ScreenshotRequest, ct)` yields frames; `SuspendWindow(id)`; `ForgetWindow(id)`; `IDisposable` + `IAsyncDisposable`. **The caller owns and must dispose every frame.** |
| `ScreenshotRequest` | `src/WindowSwitcher.Lib/Models/ScreenshotRequest.cs` | `MaxWidthPx`, `MaxHeightPx` (preview size × render scaling), `TimeoutMs` |
| `PreviewFrame` | `PF/Abstractions/PreviewFrame.cs` | Abstract; `Dispose` releases once (`Interlocked.Exchange`). |
| `NativeBgraPreviewFrame` | `PF/Abstractions/` | CPU BGRA in unmanaged memory leased from `NativeFrameBufferPool`. Internal constructor. |
| `LinuxDmaBufPreviewFrame` | `PF/Abstractions/` | DMA-BUF fd, offset, stride, size, DRM format, modifier; release returns the PipeWire buffer. |
| `NativeFrameBufferPool` | `PF/Abstractions/` | `AllocHGlobal` buffers, `HasAvailableBuffer`, frees leased buffers on return after dispose. |
| `IPreviewSelectionReset` | `PF/Abstractions/` | `ResetSelection(id)`, `ResetAllSelections()`, `SelectionPromptChanged` event. PipeWire only. |
| `IPreviewGpuFallback` | `PF/Abstractions/` | `DisableGpuFrames(id)`. PipeWire only. |
| `IFloatingPreviewPolicy` | `Lib/SystemInfo/Abstractions/` | `UseNativeThumbnailPreview`, `ShowScreenshotControl`, `UseWindowBorder` (and `RefreshScreenshotWhenDeselected`, currently not read by the app). |
| `INativeThumbnailRenderer` | `Lib/SystemInfo/Abstractions/` | DWM register/unregister; no-op on Linux. |

## Provider selection

`RuntimePreviewFrameProviderFactory.Create(WinAccessorBase)` (`Lib/WindowAccess/Factories/`):

| Condition | Provider | Capability snapshot |
| --- | --- | --- |
| Windows | `NoOpPreviewFrameProvider` | DWM |
| Linux X11, `X11PreviewFrameProvider.IsSupported()` (XComposite + XDamage) | `X11PreviewFrameProvider` | `XComposite` |
| Linux X11, unsupported | NoOp | `None` + failure |
| Linux Wayland, `libpipewire-0.3.so.0` and `libwindowswitcher-pipewire.so` loadable | `PipeWireFrameProvider` | `PipeWire` |
| Linux Wayland, a library missing | NoOp + `LinuxDependencies.ReportMissingOnce` per library | `None` + failure |
| other | NoOp / `PlatformNotSupportedException` | — |

Every branch publishes a `PlatformCapabilitySnapshot` into `PlatformCapabilityStatus` (shown in `Settings > About`). The internal constructor takes `Func<>` availability seams for tests.

## Windows: DWM thumbnails

`FloatingWindowService.RunPreviewLoopAsync` only calls `RegisterWindowThumbnail()`: the source HWND is `WindowConfig.WindowId`, the destination is the floating window handle, and the destination rectangle leaves room for the 12 px label and a 2 px inset (scaled). `WindowsDwmNativeThumbnailRenderer` calls `DwmRegisterThumbnail` and `DwmUpdateThumbnailProperties` (`VISIBLE`, `OPACITY=255`, `RECTDESTINATION`, whole window). The thumbnail is re-registered on resize and on settings changes, and unregistered when capture is disabled or the preview stops.

## Linux X11: `X11PreviewFrameProvider`

Files: `PF/X11/`.

- **One session per window** (`X11WindowCaptureSession.TryCreate`), each with its own `XOpenDisplay` connection. `X11Native.EnsureInitialized()` calls `XInitThreads` and installs a no-op error handler once.
- If no compositing manager owns `_NET_WM_CM_S<screen>`, the session redirects the window (`XCompositeRedirectWindow`, automatic) and undoes it on dispose.
- **Loop:** capture immediately, then wait for damage (`WaitForDamageAsync`, polls `XPending` every ≤ 33 ms) and capture at most every `FrameInterval`. A `MapNotify` marks the pixmap stale. A null frame (all 3 pool buffers leased) retries on the next interval. A failed capture ends the stream.
- **Readback:** `X11FrameConverter.CalculateTargetSize` keeps the aspect ratio and never upscales. `X11RenderScalePlan.ShouldScaleOnServer` (RENDER ≥ 0.6, smaller target) uses `X11RenderScaler` (bilinear XRender halving stages); else CPU nearest-neighbour. `X11CaptureFallback` tries MIT-SHM then `XGetImage`; failures disable SHM or RENDER for that session.
- Kill switches: `WINDOW_SWITCHER_X11_DISABLE_SHM`, `WINDOW_SWITCHER_X11_DISABLE_RENDER` (`1` or `true`).
- Output frames are capped at 16 MiB.
- `SuspendWindow` and `ForgetWindow` dispose the session.

## Linux Wayland: `PipeWireFrameProvider`

Files: `PF/Pipewire/PipeWireFrameProvider.cs`, `PipeWireFrameProvider.Stream.cs`, `Native/window_switcher_pipewire.c`, `WindowSwitcherPipeWireNative.cs`, `LibPipeWireNative.cs`, `LinuxDmaBufEglInterop.cs`, `BgraFrameCopier.cs`, `WaylandScreenCastMemoryCache.cs`, `ScreenCastRestoreTokenStore.cs`.

### Portal flow

`PipeWirePortalClient.OpenAsync` (Tmds.DBus, session bus): `CreateSession` → `SelectSources` (`types=2` window, single, `persist_mode=2`, optional `restore_token`) → `Start` → node id from `streams` → `OpenPipeWireRemote`. Cancelled by the user (response 1) is logged at `Information`.

- One portal creation at a time (`_portalCreationGate`); concurrent `StreamAsync` calls for the same window share one creation task.
- **Without a restore token**, `SelectionPromptChanged(windowId, true)` is raised (the preview shows an amber pending border) and, the first time for that window, the target window is activated so the user can identify it in the picker. The portal cannot target a window by itself: the user picks it.
- With a token, the prompt is raised only if the portal has not answered within 500 ms (it showed a picker anyway).

### Restore tokens

Portal tokens are single-use. `BuildRestoreKeysAsync` computes, lowercased and trimmed:

1. `title:<title>` — only if the title is unique among current windows;
2. `process_title:<process>|<title>` — only if that pair is unique;
3. `window:<windowId>` — always.

`WaylandScreenCastMemoryCache` stores the token under every key (aliases), **consumes** the token and all aliases on use, and stores the new token returned by `Start`. `PersistAsync` writes every key except `window:` ones into `ConfigFile.ScreenCastRestoreTokens` through `ConfigScreenCastRestoreTokenStore` (`UpdateConfigAsync`). Two windows with the same title never share a token.

### Selection reset

`ResetSelection(id)` (preview menu "Reset preview stream") and `ResetAllSelections()` (`Settings > Previews > Reset all previews`, and part of "Reset settings…") clear the cache, persist, and forget the affected windows. `MainWindow.ResetUserSettings` must call `ResetAllSelections`, otherwise the in-memory cache writes the old tokens back.

### Native stream

`PipeWireNativeStream` wraps the C adapter, which runs its own `pw_thread_loop`, offers DMA-BUF formats (BGRA/RGBA/BGRx/RGBx with the modifiers EGL can import) before CPU formats, applies video crop metadata, and paces delivery to the frame interval with a timer (producers may ignore `maxFramerate`).

- `OnFrame` runs **on the PipeWire thread** and must never throw across P/Invoke. Delegates are rooted in fields and the object in a `GCHandle`.
- DMA-BUF frames become `LinuxDmaBufPreviewFrame`. CPU frames are copied or bilinearly scaled (`BgraFrameCopier`, stretches to exactly the target size) into a `NativeFrameBufferPool(3)` buffer. Limits: 128 MiB input, 16 MiB output.
- `LatestFrameChannel` (capacity 1) disposes an unread frame when a newer one arrives.
- Error state or failed renegotiation faults the stream; `StreamAsync` invalidates the capture, waits 300 ms, and opens a new portal session.
- `SuspendWindow` deactivates the stream but keeps the portal session. `UpdateDimensions` renegotiates the size.

### GPU (DMA-BUF) vs CPU

`DmaBufPreviewControl` (`src/WindowSwitcher/Controls/`, `OpenGlControlBase`) calls `LinuxDmaBufEglInterop.Create` in `OnOpenGlInit`. It needs a current EGL display and `EGL_EXT_image_dma_buf_import`, and then fills the **process-global** `PipeWireDmaBufCapabilities`. If that list is empty, the native adapter never offers DMA-BUF.

`FloatingWindowService.ConfigureGpuFrameSupportAsync` waits up to 1 s for the control; on failure, or on `ImportFailed`/`OnOpenGlLost`, it calls `IPreviewGpuFallback.DisableGpuFrames(windowId)`, which renegotiates CPU buffers.

Under a Wayland session `Program` forces the GLX renderer (KDE bug 529446), so there is no EGL display and previews use the CPU path. `EGL_PLATFORM=x11` only matters on X11 sessions, where capture is CPU anyway.

### Teardown

The native `destroy_capture` **blocks until every DMA-BUF lease is released**. `PipeWireFrameProvider.DisposeStream` therefore runs `stream.Dispose()` on a `LongRunning` task, never on the caller (often the UI thread holding a frame); a warning is logged after 5 s, shutdown waits 2 s. A leaked `LinuxDmaBufPreviewFrame` hangs that teardown.

## Recipes

### Add a preview backend

1. Implement `IPreviewFrameProvider` under `PF/<Backend>/` in `WindowSwitcher.Lib` (frame constructors are internal). Yield `NativeBgraPreviewFrame` (lease from `NativeFrameBufferPool`, pass the lease release) or `LinuxDmaBufPreviewFrame`. Pace with `PreviewFrameTiming.FrameInterval`, respect `ScreenshotRequest` bounds, end the stream normally on cancellation, implement `SuspendWindow`, `ForgetWindow`, `Dispose`, `DisposeAsync`.
2. Optionally implement `IPreviewSelectionReset` (adds the preview menu entry and the settings reset automatically) and `IPreviewGpuFallback`.
3. Add the branch, an availability seam, and a `PlatformCapabilitySnapshot` in `RuntimePreviewFrameProviderFactory`; report missing native libraries with `ReportMissingOnce`.
4. A new frame type must be handled in `FloatingWindowService.ApplyFrameAsync` (unknown frames are just disposed).
5. Tests modelled on `PreviewFrameProviderFactoryTests`, `X11PreviewFrameProviderTests`, `PipeWireFrameProviderTests`.
6. Update [Platform matrix](../architecture/platform-matrix.md) and the README platform table.

### Change the native PipeWire adapter

The C file is compiled by the `BuildPipeWireNative` target of `WindowSwitcher.Lib.csproj` (`cc -std=c17 ... -Wall -Wextra -Werror`, `pkg-config libpipewire-0.3`, linux-x64 only). Keep `WindowSwitcherPipeWireNative.cs` signatures in sync and extend `PipeWireNativeStreamTests` / `PipeWireInteropTests`. See [Build and packaging](../development/build-and-packaging.md).

## Invariants

- Every frame is disposed exactly once by its consumer.
- Never dispose a PipeWire stream on the UI thread.
- Native callbacks never throw.
- Only the latest frame survives at each stage (`LatestFrameChannel`, `LatestPreviewFrameQueue`, `DmaBufPreviewControl`).
- X11: one `Display` per session, guarded by the session lock; `X11RenderScaler` is not thread-safe; free pictures before their pixmaps.
- Capture is disabled when `EnablePreviews && ShowFloatingWindows` is false, so hidden previews never open a portal picker. Previews hidden by "Hide active preview" keep capturing.
- No automated test covers the GL/EGL path.

## Tests

`src/WindowSwitcher.Tests/Platform/`: `PipeWireFrameProviderTests`, `PipeWireNativeStreamTests`, `PipeWireInteropTests`, `WaylandScreenCastRestoreTokenPersistenceTests`, `NativePreviewFrameTests`, `X11PreviewFrameProviderTests`, `X11FrameConverterTests`, `X11RenderScalePlanTests`, `X11/X11CaptureIntegrationTests` (Integration, needs `DISPLAY`), `PlatformPoliciesTests`. `src/WindowSwitcher.Tests/Services/PreviewFrameProviderFactoryTests.cs`.
