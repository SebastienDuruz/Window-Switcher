using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Services;
using Xunit;

namespace WindowSwitcher.Tests.Platform.Keybinds;

public sealed class GlobalWindowKeybindRuntimeServiceTests
{
    [Fact]
    public async Task StartAndStop_AssignAndClearListenerFilter()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);

        await sut.StartAsync();
        Assert.Same(sut, listener.InputFilter);

        await sut.StopAsync();
        Assert.Null(listener.InputFilter);
    }

    [Fact]
    public async Task ProcessEvent_ForwardsModifierAndConsumesOnlyPrimaryKey()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Alt = true, Key = KeybindPrimaryKey.Tab })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        KeyboardFilterDecision altDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_12", GlobalKeyState.Down)
        );
        KeyboardFilterDecision tabDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_09", GlobalKeyState.Down)
        );
        KeyboardFilterDecision tabUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_09", GlobalKeyState.Up)
        );
        KeyboardFilterDecision altUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_12", GlobalKeyState.Up)
        );

        Assert.Equal(KeyboardEventRouting.Forward, altDown.Routing);
        Assert.Equal(KeyboardEventRouting.Consume, tabDown.Routing);
        Assert.Equal("builtin:next-client", tabDown.MatchedTargetId);
        Assert.Equal(KeyboardEventRouting.Consume, tabUp.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, altUp.Routing);
        Assert.Equal(new[] { "builtin:next-client" }, activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task ProcessEvent_ForwardsEverything_WhenCombinationDoesNotMatch()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Alt = true, Key = KeybindPrimaryKey.Tab })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        KeyboardFilterDecision altDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_12", GlobalKeyState.Down)
        );
        KeyboardFilterDecision xDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_58", GlobalKeyState.Down)
        );
        KeyboardFilterDecision xUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_58", GlobalKeyState.Up)
        );
        KeyboardFilterDecision altUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_12", GlobalKeyState.Up)
        );

        Assert.Equal(KeyboardEventRouting.Forward, altDown.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, xDown.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, xUp.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, altUp.Routing);
        Assert.Empty(activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task ProcessEvent_RefreshesBindingsAfterManagerChange()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        KeyboardFilterDecision beforeChange = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Down)
        );

        manager.SetBindings(
            ("builtin:previous-client", new KeyCombination { Key = KeybindPrimaryKey.F1 })
        );

        KeyboardFilterDecision afterChange = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Down)
        );

        Assert.Equal(KeyboardEventRouting.Forward, beforeChange.Routing);
        Assert.Equal(KeyboardEventRouting.Consume, afterChange.Routing);
        Assert.Equal("builtin:previous-client", afterChange.MatchedTargetId);
    }

    [Fact]
    public async Task ProcessEvent_ForwardsReleaseOfHeldKey_WhenReleasedDuringShortcut()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Ctrl = true, Key = KeybindPrimaryKey.F1 })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        KeyboardFilterDecision wDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_57", GlobalKeyState.Down)
        );
        KeyboardFilterDecision ctrlDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_A2", GlobalKeyState.Down)
        );
        KeyboardFilterDecision f1Down = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Down)
        );
        KeyboardFilterDecision wUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_57", GlobalKeyState.Up)
        );
        KeyboardFilterDecision ctrlUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_A2", GlobalKeyState.Up)
        );
        KeyboardFilterDecision f1Up = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Up)
        );

        Assert.Equal(KeyboardEventRouting.Forward, wDown.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, ctrlDown.Routing);
        Assert.Equal(KeyboardEventRouting.Consume, f1Down.Routing);
        Assert.Equal("builtin:next-client", f1Down.MatchedTargetId);
        Assert.Equal(KeyboardEventRouting.Forward, wUp.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, ctrlUp.Routing);
        Assert.Equal(KeyboardEventRouting.Consume, f1Up.Routing);
    }

    [Fact]
    public async Task ProcessEvent_ForwardsModifierRelease_WhenModifierWasAlreadyForwarded()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Ctrl = true, Key = KeybindPrimaryKey.F1 })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        KeyboardFilterDecision ctrlDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_A2", GlobalKeyState.Down)
        );
        KeyboardFilterDecision cDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_43", GlobalKeyState.Down)
        );
        KeyboardFilterDecision cUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_43", GlobalKeyState.Up)
        );
        KeyboardFilterDecision f1Down = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Down)
        );
        KeyboardFilterDecision ctrlUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_A2", GlobalKeyState.Up)
        );

        Assert.Equal(KeyboardEventRouting.Forward, ctrlDown.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, cDown.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, cUp.Routing);
        Assert.Equal(KeyboardEventRouting.Consume, f1Down.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, ctrlUp.Routing);
    }

    [Fact]
    public async Task ProcessEvent_ForwardsModifierImmediately_WhenShortcutUsesIt()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Ctrl = true, Key = KeybindPrimaryKey.F1 })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        KeyboardFilterDecision ctrlDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_A2", GlobalKeyState.Down)
        );
        KeyboardFilterDecision ctrlRepeat = sut.ProcessEvent(
            CreateWindowsEvent("VK_A2", GlobalKeyState.Down, isRepeat: true)
        );

        Assert.Equal(KeyboardEventRouting.Forward, ctrlDown.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, ctrlRepeat.Routing);
        Assert.Empty(activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task ProcessEvent_ConsumesOnlyRepeatsOfConsumedPrimaryKey()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:previous-client", new KeyCombination { Key = KeybindPrimaryKey.F1 })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        _ = sut.ProcessEvent(CreateWindowsEvent("VK_57", GlobalKeyState.Down));
        _ = sut.ProcessEvent(CreateWindowsEvent("VK_70", GlobalKeyState.Down));
        KeyboardFilterDecision f1Repeat = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Down, isRepeat: true)
        );
        KeyboardFilterDecision wRepeat = sut.ProcessEvent(
            CreateWindowsEvent("VK_57", GlobalKeyState.Down, isRepeat: true)
        );

        Assert.Equal(KeyboardEventRouting.Consume, f1Repeat.Routing);
        Assert.Null(f1Repeat.MatchedTargetId);
        Assert.Equal(KeyboardEventRouting.Forward, wRepeat.Routing);
        Assert.Equal(new[] { "builtin:previous-client" }, activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task Reset_ForgetsModifiersReleasedWhileInputWasUnavailable()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:previous-client", new KeyCombination { Key = KeybindPrimaryKey.F1 })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        _ = sut.ProcessEvent(CreateWindowsEvent("VK_A2", GlobalKeyState.Down));
        sut.Reset();
        KeyboardFilterDecision f1Down = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Down)
        );

        Assert.Equal(KeyboardEventRouting.Consume, f1Down.Routing);
        Assert.Equal("builtin:previous-client", f1Down.MatchedTargetId);
    }

    [Theory]
    [InlineData(KeybindPrimaryKey.Enter, true)]
    [InlineData(KeybindPrimaryKey.NumPadEnter, false)]
    public async Task ProcessEvent_TriggersEnterShortcut_FromEitherEnterKey(
        KeybindPrimaryKey boundKey,
        bool pressKeypadEnter
    )
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Ctrl = true, Key = boundKey })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        sut.ProcessEvent(CreateWindowsEvent("VK_11", GlobalKeyState.Down));
        KeyboardFilterDecision enterDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_0D", GlobalKeyState.Down, isExtended: pressKeypadEnter)
        );
        KeyboardFilterDecision enterUp = sut.ProcessEvent(
            CreateWindowsEvent("VK_0D", GlobalKeyState.Up, isExtended: pressKeypadEnter)
        );

        Assert.Equal(KeyboardEventRouting.Consume, enterDown.Routing);
        Assert.Equal("builtin:next-client", enterDown.MatchedTargetId);
        Assert.Equal(KeyboardEventRouting.Consume, enterUp.Routing);
        Assert.Equal(new[] { "builtin:next-client" }, activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task ProcessEvent_PrefersTheExactEnterKey_WhenBothEnterKeysAreBound()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            (
                "builtin:next-client",
                new KeyCombination { Ctrl = true, Key = KeybindPrimaryKey.Enter }
            ),
            (
                "builtin:previous-client",
                new KeyCombination { Ctrl = true, Key = KeybindPrimaryKey.NumPadEnter }
            )
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        sut.ProcessEvent(CreateWindowsEvent("VK_11", GlobalKeyState.Down));
        KeyboardFilterDecision keypadEnterDown = sut.ProcessEvent(
            CreateWindowsEvent("VK_0D", GlobalKeyState.Down, isExtended: true)
        );

        Assert.Equal("builtin:previous-client", keypadEnterDown.MatchedTargetId);
    }

    [Fact]
    public async Task ProcessEvent_NamesLinuxPositionsThroughTheKeyboardLayout()
    {
        var listener = new FakeGlobalKeyboardListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Key = KeybindPrimaryKey.Y })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(
            listener,
            manager,
            activator,
            new QwertzKeyboardLayout()
        );
        await sut.StartAsync();

        // On QWERTZ, evdev reports the key labelled Y as KEY_Z (its US position).
        KeyboardFilterDecision labelledY = sut.ProcessEvent(
            CreateLinuxEvent("Z", GlobalKeyState.Down)
        );
        KeyboardFilterDecision labelledZ = sut.ProcessEvent(
            CreateLinuxEvent("Y", GlobalKeyState.Down)
        );

        Assert.Equal(KeyboardEventRouting.Consume, labelledY.Routing);
        Assert.Equal("builtin:next-client", labelledY.MatchedTargetId);
        Assert.Equal(KeyboardEventRouting.Forward, labelledZ.Routing);
    }

    private static GlobalKeyEventArgs CreateLinuxEvent(string keyName, GlobalKeyState state)
    {
        return new GlobalKeyEventArgs
        {
            Platform = "Linux",
            KeyCode = $"KEY_{keyName}",
            KeyName = keyName,
            State = state,
        };
    }

    private sealed class QwertzKeyboardLayout : IKeyboardLayout
    {
        public KeybindPrimaryKey Resolve(KeyboardPosition position)
        {
            return position.UsLayoutKey switch
            {
                KeybindPrimaryKey.Y => KeybindPrimaryKey.Z,
                KeybindPrimaryKey.Z => KeybindPrimaryKey.Y,
                KeybindPrimaryKey other => other,
            };
        }
    }

    private static GlobalKeyEventArgs CreateWindowsEvent(
        string keyCode,
        GlobalKeyState state,
        bool isRepeat = false,
        bool isExtended = false
    )
    {
        return new GlobalKeyEventArgs
        {
            Platform = "Windows",
            KeyCode = keyCode,
            State = state,
            IsRepeat = isRepeat,
            IsExtendedKey = isExtended,
        };
    }

    [Fact]
    public async Task NativeHotkeys_FollowTheBindingsWhileRunning()
    {
        var listener = new FakeNativeHotkeyListener();
        var manager = new FakeWindowKeybindManager();
        var altTab = new KeyCombination { Alt = true, Key = KeybindPrimaryKey.Tab };
        var f1 = new KeyCombination { Key = KeybindPrimaryKey.F1 };
        manager.SetBindings(("builtin:next-client", altTab));
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);

        Assert.Empty(listener.HotkeyRequests);

        await sut.StartAsync();
        Assert.Equal(new[] { altTab }, listener.HotkeyRequests[^1]);

        manager.SetBindings(("builtin:next-client", altTab), ("builtin:previous-client", f1));
        Assert.Equal(
            new[] { altTab, f1 }.OrderBy(combination => combination.ToString()),
            listener.HotkeyRequests[^1].OrderBy(combination => combination.ToString())
        );

        await sut.StopAsync();
        Assert.Empty(listener.HotkeyRequests[^1]);

        int requestCount = listener.HotkeyRequests.Count;
        manager.SetBindings(("builtin:next-client", f1));
        Assert.Equal(requestCount, listener.HotkeyRequests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessEvent_ForwardsRegisteredHotkeyPressAndRelease(bool withAlt)
    {
        var listener = new FakeNativeHotkeyListener();
        var manager = new FakeWindowKeybindManager();
        var shortcut = new KeyCombination { Alt = withAlt, Key = KeybindPrimaryKey.S };
        manager.SetBindings(("builtin:next-client", shortcut));
        listener.RegisteredHotkeys.Add(shortcut);
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        for (int press = 0; press < 2; press++)
        {
            if (withAlt)
                _ = sut.ProcessEvent(CreateWindowsEvent("VK_12", GlobalKeyState.Down));

            KeyboardFilterDecision down = sut.ProcessEvent(
                CreateWindowsEvent("VK_53", GlobalKeyState.Down)
            );

            if (withAlt)
                _ = sut.ProcessEvent(CreateWindowsEvent("VK_12", GlobalKeyState.Up));

            KeyboardFilterDecision repeat = sut.ProcessEvent(
                CreateWindowsEvent("VK_53", GlobalKeyState.Down, isRepeat: true)
            );
            KeyboardFilterDecision up = sut.ProcessEvent(
                CreateWindowsEvent("VK_53", GlobalKeyState.Up)
            );

            Assert.Equal(KeyboardEventRouting.Forward, down.Routing);
            Assert.Equal(KeyboardEventRouting.Consume, repeat.Routing);
            Assert.Equal(KeyboardEventRouting.Forward, up.Routing);
        }
        Assert.Empty(activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task ProcessEvent_ActivatesFromTheHook_WhenTheSystemRefusedTheHotkey()
    {
        var listener = new FakeNativeHotkeyListener();
        var manager = new FakeWindowKeybindManager();
        manager.SetBindings(
            ("builtin:next-client", new KeyCombination { Key = KeybindPrimaryKey.F1 })
        );
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        KeyboardFilterDecision f1Down = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Down)
        );
        KeyboardFilterDecision f1Up = sut.ProcessEvent(
            CreateWindowsEvent("VK_70", GlobalKeyState.Up)
        );

        Assert.Equal(KeyboardEventRouting.Consume, f1Down.Routing);
        Assert.Equal(KeyboardEventRouting.Consume, f1Up.Routing);
        await activator.FirstActivation.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "builtin:next-client" }, activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task HotkeyPressed_ActivatesTheBoundTargetOnlyWhileRunning()
    {
        var listener = new FakeNativeHotkeyListener();
        var manager = new FakeWindowKeybindManager();
        var f1 = new KeyCombination { Key = KeybindPrimaryKey.F1 };
        manager.SetBindings(("builtin:previous-client", f1));
        var activator = new FakeWindowKeybindActivator();
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);

        listener.RaiseHotkey(f1);
        await sut.StartAsync();
        listener.RaiseHotkey(f1);
        listener.RaiseHotkey(new KeyCombination { Key = KeybindPrimaryKey.F2 });
        await activator.FirstActivation.WaitAsync(TestContext.Current.CancellationToken);
        await sut.StopAsync();
        listener.RaiseHotkey(f1);

        Assert.Equal(new[] { "builtin:previous-client" }, activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task WindowsShortcuts_ProcessNativeAndHookRequestsInArrivalOrder()
    {
        const string nativeTarget = "builtin:next-client";
        const string hookTarget = "builtin:previous-client";
        var listener = new FakeNativeHotkeyListener();
        var manager = new FakeWindowKeybindManager();
        var native = new KeyCombination { Key = KeybindPrimaryKey.F1 };
        var hook = new KeyCombination { Key = KeybindPrimaryKey.F2 };
        manager.SetBindings((nativeTarget, native), (hookTarget, hook));
        var releaseFirst = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var secondActivated = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var activator = new FakeWindowKeybindActivator
        {
            BeforeCompletion = (target, token) =>
                target == nativeTarget ? releaseFirst.Task.WaitAsync(token) : Task.CompletedTask,
        };
        activator.WindowActivated += (_, target) =>
        {
            if (target == hookTarget)
                secondActivated.TrySetResult();
        };
        await using var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);
        await sut.StartAsync();

        listener.RaiseHotkey(native);
        await activator.FirstActivation.WaitAsync(TestContext.Current.CancellationToken);
        var hookDecision = sut.ProcessEvent(CreateWindowsEvent("VK_71", GlobalKeyState.Down));
        var ordinaryKey = sut.ProcessEvent(CreateWindowsEvent("VK_41", GlobalKeyState.Down));

        Assert.Equal(KeyboardEventRouting.Consume, hookDecision.Routing);
        Assert.Equal(KeyboardEventRouting.Forward, ordinaryKey.Routing);
        Assert.False(secondActivated.Task.IsCompleted);
        releaseFirst.SetResult();
        await secondActivated.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new[] { nativeTarget, hookTarget }, activator.ActivatedTargetIds);
    }

    [Fact]
    public async Task DisposeAsync_StopsListeningToHotkeys()
    {
        var listener = new FakeNativeHotkeyListener();
        var manager = new FakeWindowKeybindManager();
        var activator = new FakeWindowKeybindActivator();
        var sut = new GlobalWindowKeybindRuntimeService(listener, manager, activator);

        await sut.DisposeAsync();

        Assert.False(listener.HasHotkeySubscribers);
    }

    private sealed class FakeNativeHotkeyListener : IGlobalKeyboardListener, INativeHotkeySource
    {
        public IKeyboardInputFilter? InputFilter { get; set; }

#pragma warning disable CS0067
        public event EventHandler<GlobalKeyEventArgs>? KeyEvent;
#pragma warning restore CS0067

        public event EventHandler<KeyCombination>? HotkeyPressed;

        public bool IsRunning => true;

        public List<KeyCombination[]> HotkeyRequests { get; } = [];

        public HashSet<KeyCombination> RegisteredHotkeys { get; } = [];

        public bool HasHotkeySubscribers => HotkeyPressed is not null;

        public void SetHotkeys(IReadOnlyCollection<KeyCombination> combinations)
        {
            HotkeyRequests.Add([.. combinations]);
        }

        public bool IsHotkeyRegistered(KeyCombination combination)
        {
            return RegisteredHotkeys.Contains(combination);
        }

        public void RaiseHotkey(KeyCombination combination)
        {
            HotkeyPressed?.Invoke(this, combination);
        }

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose() { }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeGlobalKeyboardListener : IGlobalKeyboardListener
    {
        public IKeyboardInputFilter? InputFilter { get; set; }

#pragma warning disable CS0067
        public event EventHandler<GlobalKeyEventArgs>? KeyEvent;
#pragma warning restore CS0067

        public bool IsRunning { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IsRunning = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IsRunning = false;
            return Task.CompletedTask;
        }

        public void Dispose() { }

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeWindowKeybindManager : IWindowKeybindManager
    {
        private WindowKeybindTargetConfig[] _targets = [];

        public event EventHandler? BindingsChanged;

        public IReadOnlyCollection<WindowKeybindTargetConfig> GetTargets()
        {
            return _targets;
        }

        public IReadOnlyCollection<WindowKeybindShortcut> GetShortcutsForTarget(string targetId)
        {
            ArgumentNullException.ThrowIfNull(targetId);
            return _targets
                    .FirstOrDefault(target =>
                        string.Equals(target.TargetId, targetId, StringComparison.Ordinal)
                    )
                    ?.Shortcuts
                ?? [];
        }

        public void UpsertTarget(string targetId, string displayLabel) { }

        public KeybindShortcutAddResult AddShortcut(
            string targetId,
            string displayLabel,
            KeyCombination combination
        )
        {
            throw new NotSupportedException();
        }

        public bool RemoveShortcut(string targetId, KeyCombination combination)
        {
            throw new NotSupportedException();
        }

        public bool TryResolveTarget(KeyCombination combination, out string targetId)
        {
            targetId = string.Empty;
            return false;
        }

        public void SetBindings(params (string TargetId, KeyCombination Combination)[] bindings)
        {
            _targets = bindings
                .GroupBy(binding => binding.TargetId, StringComparer.Ordinal)
                .Select(group => new WindowKeybindTargetConfig
                {
                    TargetId = group.Key,
                    DisplayLabel = group.Key,
                    Shortcuts = group
                        .Select(binding => new WindowKeybindShortcut
                        {
                            Combination = binding.Combination.Clone(),
                        })
                        .ToList(),
                })
                .ToArray();

            BindingsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void NotifyConfigurationReplaced()
        {
            BindingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class FakeWindowKeybindActivator : IWindowKeybindActivator
    {
        private readonly TaskCompletionSource _firstActivation = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        public event EventHandler<string>? WindowActivated;

        public List<string> ActivatedTargetIds { get; } = [];
        public Task FirstActivation => _firstActivation.Task;
        public Func<string, CancellationToken, Task>? BeforeCompletion { get; init; }

        public async Task<bool> TryActivateTargetAsync(
            string targetId,
            CancellationToken cancellationToken = default
        )
        {
            ActivatedTargetIds.Add(targetId);
            _firstActivation.TrySetResult();
            if (BeforeCompletion is { } beforeCompletion)
                await beforeCompletion(targetId, cancellationToken);
            WindowActivated?.Invoke(this, targetId);
            return true;
        }

        public void NotifyWindowActivated(string windowId) { }
    }
}
