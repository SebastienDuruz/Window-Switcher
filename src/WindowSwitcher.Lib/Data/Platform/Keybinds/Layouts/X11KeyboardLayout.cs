using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Serilog;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.WindowAccess.PreviewFrames.X11;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;

/// <summary>
/// Layout read from the XKB keymap of the X server, and followed when it changes. Under Wayland
/// the application runs on Xwayland, whose keymap is the compositor's; Xwayland only learns the
/// active group while one of its windows has focus, so Wayland sessions use the first layout.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class X11KeyboardLayout : IKeyboardLayout, IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private readonly bool _followActiveGroup;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();
    private KeyboardLayoutTable _table = KeyboardLayoutTable.UsLayout;
    private Task? _watchTask;
    private int _isDisposed;

    private X11KeyboardLayout(bool followActiveGroup, ILogger logger)
    {
        _followActiveGroup = followActiveGroup;
        _logger = logger;
    }

    /// <summary>
    /// Reads the current layout and starts following its changes. Without an X server, keys keep
    /// their US names.
    /// </summary>
    /// <param name="followActiveGroup">
    /// Follow the active group (X11 sessions); otherwise the first layout is used.
    /// </param>
    /// <param name="logger">Destination of availability and failure messages.</param>
    public static X11KeyboardLayout Create(bool followActiveGroup, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        var layout = new X11KeyboardLayout(followActiveGroup, logger);
        layout.Start();
        return layout;
    }

    /// <inheritdoc />
    public KeybindPrimaryKey Resolve(KeyboardPosition position)
    {
        return Volatile.Read(ref _table).Resolve(position);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
            return;

        _stop.Cancel();
        // The watcher closes its connection within one poll interval; it still reads the token.
        if (_watchTask is null)
            _stop.Dispose();
        else
            _ = _watchTask.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }

    private void Start()
    {
        IntPtr display = OpenDisplay();
        if (display == IntPtr.Zero)
            return;

        Volatile.Write(ref _table, ReadTable(display));
        _watchTask = Task.Factory.StartNew(
            () => Watch(display, _stop.Token),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );
    }

    private IntPtr OpenDisplay()
    {
        IntPtr display;
        try
        {
            X11Native.EnsureInitialized();
            display = X11Native.XOpenDisplay(IntPtr.Zero);
        }
        catch (Exception exception)
            when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            _logger.Information(
                exception,
                "libX11 is unavailable; shortcuts use the US names of key positions"
            );
            return IntPtr.Zero;
        }

        if (display == IntPtr.Zero)
        {
            _logger.Information(
                "No X server is reachable; shortcuts use the US names of key positions"
            );
            return IntPtr.Zero;
        }

        if (!X11KeyboardNative.QueryExtension(display))
        {
            _ = X11Native.XCloseDisplay(display);
            _logger.Information(
                "The X server has no XKB extension; shortcuts use the US names of key positions"
            );
            return IntPtr.Zero;
        }

        nuint keymapEvents =
            X11KeyboardNative.NewKeyboardNotifyMask | X11KeyboardNative.MapNotifyMask;
        _ = X11KeyboardNative.XkbSelectEvents(
            display,
            X11KeyboardNative.UseCoreKeyboard,
            keymapEvents,
            keymapEvents
        );
        if (_followActiveGroup)
        {
            _ = X11KeyboardNative.XkbSelectEventDetails(
                display,
                X11KeyboardNative.UseCoreKeyboard,
                X11KeyboardNative.StateNotify,
                X11KeyboardNative.GroupStateMask,
                X11KeyboardNative.GroupStateMask
            );
        }

        return display;
    }

    private KeyboardLayoutTable ReadTable(IntPtr display)
    {
        int group = 0;
        if (
            _followActiveGroup
            && X11KeyboardNative.XkbGetState(
                display,
                X11KeyboardNative.UseCoreKeyboard,
                out X11KeyboardNative.XkbState state
            ) == X11KeyboardNative.Success
        )
            group = state.Group;

        return KeyboardLayoutTable.FromKeysyms(
            (scanCode, keyGroup, level) =>
                unchecked(
                    (uint)
                        X11KeyboardNative.XkbKeycodeToKeysym(
                            display,
                            (byte)(scanCode + X11KeyboardNative.EvdevKeycodeOffset),
                            keyGroup,
                            level
                        )
                ),
            group
        );
    }

    /// <summary>
    /// Waits for keymap or group changes and publishes the new table. The connection is reopened
    /// after a change, because Xlib may keep serving the keymap it cached before.
    /// </summary>
    private void Watch(IntPtr display, CancellationToken cancellationToken)
    {
        IntPtr eventBuffer = Marshal.AllocHGlobal(X11KeyboardNative.XEventSize);
        try
        {
            while (!cancellationToken.WaitHandle.WaitOne(PollInterval))
            {
                if (!DrainEvents(display, eventBuffer))
                    continue;

                _ = X11Native.XCloseDisplay(display);
                display = IntPtr.Zero;
                display = OpenDisplay();
                if (display == IntPtr.Zero)
                {
                    _logger.Warning(
                        "Lost the X11 keyboard layout connection; shortcuts keep the last layout"
                    );
                    return;
                }

                Volatile.Write(ref _table, ReadTable(display));
            }
        }
        catch (Exception exception)
        {
            _logger.Error(
                exception,
                "Following the X11 keyboard layout failed; shortcuts keep the last layout"
            );
        }
        finally
        {
            Marshal.FreeHGlobal(eventBuffer);
            if (display != IntPtr.Zero)
                _ = X11Native.XCloseDisplay(display);
        }
    }

    private static bool DrainEvents(IntPtr display, IntPtr eventBuffer)
    {
        bool received = false;
        while (X11KeyboardNative.XPending(display) > 0)
        {
            _ = X11KeyboardNative.XNextEvent(display, eventBuffer);
            received = true;
        }

        return received;
    }
}
