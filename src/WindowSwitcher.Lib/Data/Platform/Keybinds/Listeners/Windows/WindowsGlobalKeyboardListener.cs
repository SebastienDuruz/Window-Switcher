using System.Collections.Frozen;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Serilog;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Utilities;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Listeners.Windows;

/// <summary>
/// Windows implementation based on a low-level global keyboard hook (<c>WH_KEYBOARD_LL</c>).
/// Keybinds are also registered with <c>RegisterHotKey</c> on the hook thread: Windows grants the
/// foreground right to the process that receives <c>WM_HOTKEY</c>, not to a hook that swallows
/// the key.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsGlobalKeyboardListener : IGlobalKeyboardListener, INativeHotkeySource
{
    private const int WhKeyboardLl = 13;
    private const int HcAction = 0;
    private const uint WmQuit = 0x0012;
    private const uint WmHotkey = 0x0312;

    // WM_APP + 1: asks the hook thread to register the requested hotkeys again.
    private const uint WmApplyHotkeys = 0x8001;

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly WindowsKeyboardHookProcessor _processor;

    // Only read and written on the hook thread: hotkeys registered without a window belong to it.
    private readonly Dictionary<int, KeyCombination> _hotkeysById = [];
    private IReadOnlyCollection<KeyCombination> _requestedHotkeys = [];
    private FrozenSet<KeyCombination> _registeredHotkeys = FrozenSet<KeyCombination>.Empty;
    private EventHandler<KeyCombination>? _hotkeyPressed;
    private Thread? _hookThread;
    private uint _hookThreadId;
    private IntPtr _hookHandle;
    private HookProc? _hookProc;
    private TaskCompletionSource<object?>? _startTcs;
    private TaskCompletionSource<object?>? _stopTcs;
    private readonly ILogger _logger;
    private bool _isDisposed;

    /// <summary>
    /// Creates the Windows low-level keyboard hook listener.
    /// </summary>
    public WindowsGlobalKeyboardListener()
        : this(Log.ForContext<WindowsGlobalKeyboardListener>()) { }

    internal WindowsGlobalKeyboardListener(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _processor = new WindowsKeyboardHookProcessor(ResolveKeyName, logger);
    }

    /// <inheritdoc />
    public IKeyboardInputFilter? InputFilter { get; set; }

    /// <inheritdoc />
    public event EventHandler<GlobalKeyEventArgs>? KeyEvent;

    event EventHandler<KeyCombination>? INativeHotkeySource.HotkeyPressed
    {
        add => _hotkeyPressed += value;
        remove => _hotkeyPressed -= value;
    }

    /// <inheritdoc />
    public bool IsRunning { get; private set; }

    void INativeHotkeySource.SetHotkeys(IReadOnlyCollection<KeyCombination> combinations)
    {
        ArgumentNullException.ThrowIfNull(combinations);

        KeyCombination[] requested = [.. combinations.Select(KeyCombinationParser.Normalize)];
        Volatile.Write(ref _requestedHotkeys, requested);

        uint threadId = _hookThreadId;
        if (threadId == 0)
            return;

        if (!PostThreadMessage(threadId, WmApplyHotkeys, IntPtr.Zero, IntPtr.Zero))
        {
            // The hook thread has no message queue yet (it registers the requested hotkeys once
            // it is created) or is stopping (its hotkeys are released anyway).
            _logger.Debug(
                "Posting the hotkey update to the Windows keyboard hook thread failed (Win32={Win32Error})",
                Marshal.GetLastWin32Error()
            );
        }
    }

    bool INativeHotkeySource.IsHotkeyRegistered(KeyCombination combination)
    {
        ArgumentNullException.ThrowIfNull(combination);
        return Volatile.Read(ref _registeredHotkeys).Contains(combination);
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (IsRunning)
                return;

            _startTcs = new TaskCompletionSource<object?>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            _stopTcs = new TaskCompletionSource<object?>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            _hookThread = new Thread(HookThreadMain)
            {
                IsBackground = true,
                Name = "WindowSwitcher-GlobalKeyboardHook",
            };
            _hookThread.Start();

            await _startTcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            IsRunning = true;
        }
        catch
        {
            await StopThreadCoreAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsRunning)
                return;

            await StopThreadCoreAsync(cancellationToken).ConfigureAwait(false);
            IsRunning = false;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;

        try
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Best-effort shutdown: disposal must complete even if the hook thread did not stop.
            _logger.Debug(exception, "Windows keyboard listener shutdown failed during disposal");
        }

        KeyEvent = null;
        _hotkeyPressed = null;
        InputFilter = null;
        _lifecycleGate.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task StopThreadCoreAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<object?>? stopTcs = _stopTcs;
        uint threadId = _hookThreadId;

        bool quitPosted = threadId == 0;
        for (int attempt = 0; !quitPosted && attempt < 5; attempt++)
        {
            quitPosted = PostThreadMessage(threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            if (quitPosted)
                break;

            await Task.Delay(TimeSpan.FromMilliseconds(10), CancellationToken.None)
                .ConfigureAwait(false);
        }

        if (!quitPosted)
        {
            _logger.Warning(
                "Posting WM_QUIT to the Windows keyboard hook thread failed (Win32={Win32Error})",
                Marshal.GetLastWin32Error()
            );
        }

        if (stopTcs is not null)
            await stopTcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        _startTcs = null;
        _stopTcs = null;
        _hookThread = null;
        IsRunning = false;
    }

    private void HookThreadMain()
    {
        _hookThreadId = GetCurrentThreadId();
        _hookProc = HookCallback;

        IntPtr moduleHandle = GetModuleHandle(null);
        _hookHandle = SetWindowsHookEx(WhKeyboardLl, _hookProc, moduleHandle, 0);
        if (_hookHandle == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            var exception = new InvalidOperationException(
                $"SetWindowsHookEx(WH_KEYBOARD_LL) failed (Win32={error})."
            );
            _startTcs?.TrySetException(exception);
            _stopTcs?.TrySetResult(null);
            return;
        }

        _ = PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        _startTcs?.TrySetResult(null);

        try
        {
            // After PeekMessage: the queue now exists, so a later SetHotkeys call can post its
            // update, and the hotkeys requested before the start are registered here.
            ApplyHotkeys();

            while (true)
            {
                int messageResult = GetMessage(out NativeMessage message, IntPtr.Zero, 0, 0);
                if (messageResult == 0)
                    break;

                if (messageResult < 0)
                {
                    _logger.Error(
                        "Windows keyboard hook message loop failed (Win32={Win32Error})",
                        Marshal.GetLastWin32Error()
                    );
                    break;
                }

                if (message.WindowHandle == IntPtr.Zero && TryHandleThreadMessage(message))
                    continue;

                _ = TranslateMessage(ref message);
                _ = DispatchMessage(ref message);
            }
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Windows keyboard hook message loop stopped unexpectedly");
        }
        finally
        {
            CleanupHook();
            _stopTcs?.TrySetResult(null);
        }
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code != HcAction)
            return CallNextHookEx(_hookHandle, code, wParam, lParam);

        try
        {
            KeyboardHookData keyboardData = Marshal.PtrToStructure<KeyboardHookData>(lParam);
            GlobalKeyEventArgs? eventArgs = _processor.TryCreateEvent(
                unchecked((uint)wParam.ToInt64()),
                keyboardData.VirtualKeyCode,
                keyboardData.ScanCode,
                keyboardData.Flags
            );
            if (eventArgs is null)
                return CallNextHookEx(_hookHandle, code, wParam, lParam);

            bool consume = _processor.ShouldConsume(eventArgs, InputFilter);
            Emit(eventArgs);
            return consume ? new IntPtr(1) : CallNextHookEx(_hookHandle, code, wParam, lParam);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Windows keyboard hook callback failed");
            return CallNextHookEx(_hookHandle, code, wParam, lParam);
        }
    }

    private static string? ResolveKeyName(int keyNameParameter)
    {
        var keyNameBuilder = new StringBuilder(64);
        int length = GetKeyNameText(keyNameParameter, keyNameBuilder, keyNameBuilder.Capacity);
        return length > 0 ? keyNameBuilder.ToString() : null;
    }

    private bool TryHandleThreadMessage(NativeMessage message)
    {
        switch (message.Message)
        {
            case WmHotkey:
                RaiseHotkeyPressed(unchecked((int)message.WParam.ToUInt64()));
                return true;
            case WmApplyHotkeys:
                ApplyHotkeys();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Registers the requested hotkeys again. Runs on the hook thread, which receives their
    /// <c>WM_HOTKEY</c> messages.
    /// </summary>
    private void ApplyHotkeys()
    {
        try
        {
            UnregisterAllHotkeys();

            var registered = new HashSet<KeyCombination>();
            int refusedCount = 0;
            foreach (KeyCombination combination in Volatile.Read(ref _requestedHotkeys))
            {
                if (registered.Contains(combination))
                    continue;
                if (
                    !WindowsHotkeyMapper.TryMap(
                        combination,
                        out uint modifiers,
                        out uint virtualKeyCode
                    )
                )
                    continue;

                int hotkeyId = _hotkeysById.Count + 1;
                if (
                    !RegisterHotKey(
                        IntPtr.Zero,
                        hotkeyId,
                        modifiers | WindowsHotkeyMapper.ModNoRepeat,
                        virtualKeyCode
                    )
                )
                {
                    refusedCount++;
                    continue;
                }

                _hotkeysById[hotkeyId] = combination;
                registered.Add(combination);
            }

            Volatile.Write(ref _registeredHotkeys, registered.ToFrozenSet());

            // The combinations are not logged: they are user configuration typed on the keyboard.
            if (refusedCount > 0)
            {
                _logger.Information(
                    "{RefusedCount} keybinds are reserved by Windows or another application and stay handled by the keyboard hook",
                    refusedCount
                );
            }
        }
        catch (Exception exception)
        {
            // The keyboard hook still handles every keybind; only the foreground right is lost.
            _logger.Error(exception, "Registering Windows hotkeys failed");
        }
    }

    private void UnregisterAllHotkeys()
    {
        Volatile.Write(ref _registeredHotkeys, FrozenSet<KeyCombination>.Empty);
        foreach (int hotkeyId in _hotkeysById.Keys)
        {
            if (!UnregisterHotKey(IntPtr.Zero, hotkeyId))
            {
                _logger.Debug(
                    "Unregistering Windows hotkey {HotkeyId} failed (Win32={Win32Error})",
                    hotkeyId,
                    Marshal.GetLastWin32Error()
                );
            }
        }

        _hotkeysById.Clear();
    }

    private void RaiseHotkeyPressed(int hotkeyId)
    {
        // A message posted before the last update can name a hotkey that no longer exists.
        if (!_hotkeysById.TryGetValue(hotkeyId, out KeyCombination? combination))
            return;

        Delegate[] subscribers = _hotkeyPressed?.GetInvocationList() ?? [];
        foreach (Delegate subscriber in subscribers)
        {
            try
            {
                ((EventHandler<KeyCombination>)subscriber).Invoke(this, combination.Clone());
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Windows hotkey subscriber failed");
            }
        }
    }

    private void CleanupHook()
    {
        UnregisterAllHotkeys();

        if (_hookHandle != IntPtr.Zero)
        {
            if (!UnhookWindowsHookEx(_hookHandle))
            {
                _logger.Warning(
                    "Removing the Windows keyboard hook failed (Win32={Win32Error})",
                    Marshal.GetLastWin32Error()
                );
            }

            _hookHandle = IntPtr.Zero;
        }

        _processor.Reset();

        _hookThreadId = 0;
        _hookProc = null;
    }

    private void Emit(GlobalKeyEventArgs eventArgs)
    {
        Delegate[] subscribers = KeyEvent?.GetInvocationList() ?? [];
        foreach (Delegate subscriber in subscribers)
        {
            try
            {
                ((EventHandler<GlobalKeyEventArgs>)subscriber).Invoke(this, eventArgs);
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Windows keyboard event subscriber failed");
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_isDisposed)
            throw new ObjectDisposedException(nameof(WindowsGlobalKeyboardListener));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardHookData
    {
        public uint VirtualKeyCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr WindowHandle;
        public uint Message;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public NativePoint Point;
        public uint Private;
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int idHook,
        HookProc callback,
        IntPtr moduleHandle,
        uint threadId
    );

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hookHandle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(
        IntPtr windowHandle,
        int id,
        uint modifiers,
        uint virtualKeyCode
    );

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr windowHandle, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hookHandle,
        int code,
        IntPtr wParam,
        IntPtr lParam
    );

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessage(
        out NativeMessage message,
        IntPtr windowHandle,
        uint minMessage,
        uint maxMessage
    );

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref NativeMessage message);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(
        uint threadId,
        uint message,
        IntPtr wParam,
        IntPtr lParam
    );

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PeekMessage(
        out NativeMessage message,
        IntPtr windowHandle,
        uint minMessage,
        uint maxMessage,
        uint removeMessage
    );

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetKeyNameText(int lParam, StringBuilder keyName, int size);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
