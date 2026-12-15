using System.Threading.Channels;
using Serilog;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Runtime;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Utilities;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Services;

/// <summary>
/// Runtime bridge from global key events to configured window activation actions.
/// </summary>
public sealed class GlobalWindowKeybindRuntimeService
    : IGlobalWindowKeybindRuntimeService,
        IKeyboardInputFilter
{
    private readonly object _syncRoot = new();
    private readonly IGlobalKeyboardListener _globalKeyboardListener;
    private readonly IWindowKeybindManager _keybindManager;
    private readonly IWindowKeybindActivator _activator;
    private readonly INativeHotkeySource? _nativeHotkeySource;
    private readonly IKeyboardLayout _keyboardLayout;
    private readonly ILogger _logger;
    private readonly HashSet<KeybindModifier> _pressedModifiers = [];
    private readonly Dictionary<
        KeybindPrimaryKey,
        KeyboardEventRouting
    > _primaryKeyReleaseRouting = [];
    private KeybindFilterCatalogSnapshot _catalogSnapshot = KeybindFilterCatalogSnapshot.Empty;
    private WindowsKeybindQueue? _windowsKeybindQueue;
    private bool _isDisposed;

    /// <summary>
    /// Creates a runtime keybind service.
    /// </summary>
    /// <param name="globalKeyboardListener">Listener whose events are filtered.</param>
    /// <param name="keybindManager">Source of the configured shortcuts.</param>
    /// <param name="activator">Executes matched targets.</param>
    /// <param name="keyboardLayout">Names the key positions reported by Linux listeners.</param>
    public GlobalWindowKeybindRuntimeService(
        IGlobalKeyboardListener globalKeyboardListener,
        IWindowKeybindManager keybindManager,
        IWindowKeybindActivator activator,
        IKeyboardLayout keyboardLayout
    )
        : this(
            globalKeyboardListener,
            keybindManager,
            activator,
            keyboardLayout,
            Log.ForContext<GlobalWindowKeybindRuntimeService>()
        ) { }

    /// <summary>
    /// Creates a runtime keybind service that names key positions after the US layout.
    /// </summary>
    internal GlobalWindowKeybindRuntimeService(
        IGlobalKeyboardListener globalKeyboardListener,
        IWindowKeybindManager keybindManager,
        IWindowKeybindActivator activator
    )
        : this(globalKeyboardListener, keybindManager, activator, KeyboardLayoutTable.UsLayout) { }

    internal GlobalWindowKeybindRuntimeService(
        IGlobalKeyboardListener globalKeyboardListener,
        IWindowKeybindManager keybindManager,
        IWindowKeybindActivator activator,
        IKeyboardLayout keyboardLayout,
        ILogger logger
    )
    {
        ArgumentNullException.ThrowIfNull(globalKeyboardListener);
        ArgumentNullException.ThrowIfNull(keybindManager);
        ArgumentNullException.ThrowIfNull(activator);
        ArgumentNullException.ThrowIfNull(keyboardLayout);
        ArgumentNullException.ThrowIfNull(logger);

        _globalKeyboardListener = globalKeyboardListener;
        _keybindManager = keybindManager;
        _activator = activator;
        _keyboardLayout = keyboardLayout;
        _logger = logger;
        _nativeHotkeySource = globalKeyboardListener as INativeHotkeySource;
        if (_nativeHotkeySource is not null)
            _nativeHotkeySource.HotkeyPressed += OnNativeHotkeyPressed;
        _keybindManager.BindingsChanged += OnBindingsChanged;
        RefreshCatalogSnapshot();
    }

    /// <inheritdoc />
    public bool IsRunning { get; private set; }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_syncRoot)
        {
            ThrowIfDisposed();
            if (IsRunning)
                return Task.CompletedTask;

            ResetStateUnsafe();
            RefreshCatalogSnapshotUnsafe();
            _nativeHotkeySource?.SetHotkeys(_catalogSnapshot.GetCombinations());
            if (_nativeHotkeySource is not null)
                _windowsKeybindQueue = new WindowsKeybindQueue(ActivateTargetAsync);

            _globalKeyboardListener.InputFilter = this;
            IsRunning = true;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_syncRoot)
        {
            if (!IsRunning)
                return Task.CompletedTask;

            if (ReferenceEquals(_globalKeyboardListener.InputFilter, this))
                _globalKeyboardListener.InputFilter = null;

            ResetStateUnsafe();
            IsRunning = false;
            Task stopQueue = _windowsKeybindQueue?.StopAsync() ?? Task.CompletedTask;
            _windowsKeybindQueue = null;
            _nativeHotkeySource?.SetHotkeys([]);
            return stopQueue;
        }
    }

    /// <inheritdoc />
    public KeyboardFilterDecision ProcessEvent(GlobalKeyEventArgs keyEvent)
    {
        ArgumentNullException.ThrowIfNull(keyEvent);

        lock (_syncRoot)
        {
            if (!IsRunning)
                return KeyboardFilterDecision.Forward();

            if (
                !GlobalKeyEventKeyResolver.TryResolve(
                    keyEvent,
                    _keyboardLayout,
                    out ResolvedGlobalKeyEvent resolvedEvent
                )
            )
                return KeyboardFilterDecision.Forward();

            if (resolvedEvent.Modifier.HasValue)
            {
                // Modifiers are always forwarded so the system never sees them stuck or delayed.
                ApplyModifierStateUnsafe(resolvedEvent.Modifier.Value, resolvedEvent.State);
                return KeyboardFilterDecision.Forward();
            }

            return ProcessPrimaryEventUnsafe(resolvedEvent.PrimaryKey, resolvedEvent);
        }
    }

    /// <inheritdoc />
    public void Reset()
    {
        lock (_syncRoot)
        {
            ResetStateUnsafe();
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
        lock (_syncRoot)
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
        }

        _keybindManager.BindingsChanged -= OnBindingsChanged;
        if (_nativeHotkeySource is not null)
            _nativeHotkeySource.HotkeyPressed -= OnNativeHotkeyPressed;

        try
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Best-effort shutdown: disposal must complete even if detaching the filter failed.
            _logger.Debug(exception, "Window keybind runtime shutdown failed during disposal");
        }

        GC.SuppressFinalize(this);
    }

    private KeyboardFilterDecision ProcessPrimaryEventUnsafe(
        KeybindPrimaryKey primaryKey,
        ResolvedGlobalKeyEvent resolvedEvent
    )
    {
        if (primaryKey == KeybindPrimaryKey.None)
            return KeyboardFilterDecision.Forward();

        // The initial press decides how to route its release, even if modifiers have changed.
        if (resolvedEvent.State == GlobalKeyState.Up)
        {
            return
                _primaryKeyReleaseRouting.Remove(primaryKey, out KeyboardEventRouting routing)
                && routing == KeyboardEventRouting.Consume
                ? KeyboardFilterDecision.Consume()
                : KeyboardFilterDecision.Forward();
        }

        if (resolvedEvent.IsRepeat)
        {
            return _primaryKeyReleaseRouting.ContainsKey(primaryKey)
                ? KeyboardFilterDecision.Consume()
                : KeyboardFilterDecision.Forward();
        }

        KeyCombination combination = BuildCombination(primaryKey);
        if (!_catalogSnapshot.TryResolveTarget(combination, out string targetId))
            return KeyboardFilterDecision.Forward();

        if (_nativeHotkeySource?.IsHotkeyRegistered(combination) == true)
        {
            // Windows handles the press as WM_HOTKEY and needs the release to rearm MOD_NOREPEAT.
            // The hook still consumes autorepeat presses, including after a modifier is released.
            _primaryKeyReleaseRouting[primaryKey] = KeyboardEventRouting.Forward;
            return KeyboardFilterDecision.Forward();
        }

        _primaryKeyReleaseRouting[primaryKey] = KeyboardEventRouting.Consume;
        if (_windowsKeybindQueue is { } queue)
            queue.Enqueue(targetId);
        else
            _ = ActivateTargetAsync(targetId, CancellationToken.None);

        return KeyboardFilterDecision.Consume(
            matchedCombination: combination,
            matchedTargetId: targetId
        );
    }

    private async Task ActivateTargetAsync(string targetId, CancellationToken cancellationToken)
    {
        try
        {
            _ = await _activator
                .TryActivateTargetAsync(targetId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping the Windows queue cancels any activation still awaiting confirmation.
        }
        catch (Exception exception)
        {
            // The target id is not logged: client targets can be derived from window titles.
            _logger.Error(exception, "Activating a keybind target failed");
        }
    }

    private KeyCombination BuildCombination(KeybindPrimaryKey primaryKey)
    {
        return KeyCombinationParser.Normalize(
            new KeyCombination
            {
                Ctrl = _pressedModifiers.Contains(KeybindModifier.Ctrl),
                Alt = _pressedModifiers.Contains(KeybindModifier.Alt),
                Shift = _pressedModifiers.Contains(KeybindModifier.Shift),
                Meta = _pressedModifiers.Contains(KeybindModifier.Meta),
                Key = primaryKey,
            }
        );
    }

    private void ApplyModifierStateUnsafe(KeybindModifier modifier, GlobalKeyState state)
    {
        if (state == GlobalKeyState.Down)
        {
            _pressedModifiers.Add(modifier);
            return;
        }

        _pressedModifiers.Remove(modifier);
    }

    private void ResetStateUnsafe()
    {
        _pressedModifiers.Clear();
        _primaryKeyReleaseRouting.Clear();
    }

    private void OnNativeHotkeyPressed(object? sender, KeyCombination combination)
    {
        lock (_syncRoot)
        {
            if (IsRunning && _catalogSnapshot.TryResolveTarget(combination, out string targetId))
                _windowsKeybindQueue?.Enqueue(targetId);
        }
    }

    private void RefreshCatalogSnapshot()
    {
        lock (_syncRoot)
        {
            RefreshCatalogSnapshotUnsafe();
            if (IsRunning)
                _nativeHotkeySource?.SetHotkeys(_catalogSnapshot.GetCombinations());
        }
    }

    private void RefreshCatalogSnapshotUnsafe()
    {
        _catalogSnapshot = KeybindFilterCatalogSnapshot.Create(_keybindManager.GetTargets());
    }

    private void OnBindingsChanged(object? sender, EventArgs eventArgs)
    {
        try
        {
            RefreshCatalogSnapshot();
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Refreshing the keybind catalog after a change failed");
        }
    }

    private void ThrowIfDisposed()
    {
        if (_isDisposed)
            throw new ObjectDisposedException(nameof(GlobalWindowKeybindRuntimeService));
    }

    private sealed class WindowsKeybindQueue
    {
        private readonly Channel<string> _targets = Channel.CreateUnbounded<string>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = true }
        );
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _worker;

        public WindowsKeybindQueue(Func<string, CancellationToken, Task> activateTarget)
        {
            _worker = ProcessAsync(activateTarget, _stop.Token);
        }

        public void Enqueue(string targetId)
        {
            _targets.Writer.TryWrite(targetId);
        }

        public async Task StopAsync()
        {
            using (_stop)
            {
                Task cancel = _stop.CancelAsync();
                _targets.Writer.TryComplete();
                await Task.WhenAll(cancel, _worker).ConfigureAwait(false);
            }
        }

        private async Task ProcessAsync(
            Func<string, CancellationToken, Task> activateTarget,
            CancellationToken cancellationToken
        )
        {
            try
            {
                await foreach (
                    string targetId in _targets
                        .Reader.ReadAllAsync(cancellationToken)
                        .ConfigureAwait(false)
                )
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await activateTarget(targetId, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Requests still in the queue are discarded when the runtime stops.
            }
        }
    }
}
