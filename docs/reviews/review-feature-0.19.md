# Windows focus review for 0.19.0

- **Branch** `feature/0.19` at `33acfbe`. `Directory.Build.props` declares 0.19.0.
- **Baseline** `v0.18.0`. The local checkout has no 0.19 tag.
- **Author** Sébastien Duruz.
- **Issue** [#51, delay on switching clients](https://github.com/SebastienDuruz/Window-Switcher/issues/51). PR and labels are outside the review scope.
- **Scope** Windows focus and the global hotkey path. The comparison of the keybind directory and the Windows window accessor spans 10 files, 541 additions and 183 deletions across `bb4ebfc`, `296d73a` and `3776b12`.
- **Date** 2026-12-14.

## 1. Overview

The reporter switches clients with a hotkey and immediately presses an action key. The previous client receives the action. The reported setup uses Windows 11 Home and two WoW Forever clients. [Reporter’s setup](https://github.com/SebastienDuruz/Window-Switcher/issues/51#issuecomment-7494399852)

**Checks performed**

- Compared the Win32 activation path in `v0.18.0` with `33acfbe`.
- Traced both Windows hotkey paths through the runtime, target resolution and the native foreground request. Traced how an unmatched action key passes through the keyboard hook.
- Reviewed the overlapping-activation unit tests and the Windows accessor integration test. No tests were run and this Linux workspace has no Windows desktop session.

## 2. Improvements

- The native activation path removes `AttachThreadInput`, `BringWindowToTop` and synchronous window restoration. It calls `SetForegroundWindow` and uses `ShowWindowAsync` to restore minimized clients. This removes the wait introduced by sharing an input queue with another application. The shortcut layer adds `RegisterHotKey` alongside the existing hook and keeps the hook as a fallback. [WindowsWinAccessor](../../src/WindowSwitcher.Lib/Data/Platform/WindowAccess/Accessors/WindowsWinAccessor.cs#L188) · [WindowsGlobalKeyboardListener](../../src/WindowSwitcher.Lib/Data/Platform/Keybinds/Listeners/Windows/WindowsGlobalKeyboardListener.cs#L336) · [Microsoft on shared input queues](https://devblogs.microsoft.com/oldnewthing/20130607-00/?p=4143%2F)
- `WindowKeybindActivator` runs one hotkey activation at a time and updates the tracked client after a successful result. This removes overlap between hotkey activation tasks. [WindowKeybindActivator](../../src/WindowSwitcher.Lib/Data/Platform/Keybinds/Services/WindowKeybindActivator.cs#L56)

## 3. Findings

### Medium — The action key can pass through before the foreground request

The native hotkey handler starts the activation without awaiting it. The hook fallback does the same. Target resolution happens before the accessor schedules the Win32 call through `Task.Run`. While this is pending, a key that matches no Window Switcher shortcut is forwarded immediately. If the old client still has the foreground input queue at that point, Windows can deliver the action to it. This path exists in 0.19.0. Its frequency in the reporter’s setup is unverified. [GlobalWindowKeybindRuntimeService](../../src/WindowSwitcher.Lib/Data/Platform/Keybinds/Services/GlobalWindowKeybindRuntimeService.cs#L201) · [Native hotkey handler](../../src/WindowSwitcher.Lib/Data/Platform/Keybinds/Services/GlobalWindowKeybindRuntimeService.cs#L267) · [WindowsWinAccessor](../../src/WindowSwitcher.Lib/Data/Platform/WindowAccess/Accessors/WindowsWinAccessor.cs#L149)

### Medium — The foreground check can report failure during a successful transition

`BringWindowToFront` discards the result of `SetForegroundWindow` and queries `GetForegroundWindow` immediately. Across input queues, a successful request can switch the foreground input queue before the target window finishes activating. When the immediate check still sees the previous window, the code can send the fallback input and retry. If the final check is also early, the caller can report failure and skip the active-client update even though the target finishes activating later. This risk concerns the reported state and is distinct from which client receives the action key. [WindowsWinAccessor](../../src/WindowSwitcher.Lib/Data/Platform/WindowAccess/Accessors/WindowsWinAccessor.cs#L188) · [Microsoft on asynchronous foreground activation](https://devblogs.microsoft.com/oldnewthing/20161118-00/?p=94745%2F)

### Low — The documentation overstates request ordering

The semaphore provides mutual exclusion. Its contract provides no FIFO guarantee across waiters. The existing tests each have one activation running and one waiting. [Global keybinds](../features/global-keybinds.md#activation-windowkeybindactivator) · [SemaphoreSlim contract](https://learn.microsoft.com/en-us/dotnet/api/system.threading.semaphoreslim#remarks)

## 4. Validation

The two overlap tests verify serialization with a fake accessor. The native integration test compares the reported activation result with the observed foreground window and accepts Windows refusing the activation. None of these checks identifies which client receives a normal key pressed immediately after the switching shortcut. [Overlap tests](../../src/WindowSwitcher.Tests/Platform/Keybinds/WindowKeybindActivatorTests.cs#L292) · [Windows integration test](../../src/WindowSwitcher.Tests/Platform/WindowsWinAccessorTests.cs#L61)

To validate #51, compare 0.18.0 and the build from `33acfbe` on Windows 11 with the same two clients and shortcut. Start with A in the foreground. Press the shortcut for B and immediately press an action key. Record which client performs the action and verify it runs exactly once. Repeat in the other direction. The regression comparison is conclusive when it reproduces on 0.18.0 and the new build delivers the action only to the target under the same conditions.

## 5. Verdict

The Win32 activation path is simpler and removes a source of blocking. The shortcut tasks are serialized. The fix for #51 awaits validation on Windows because an action key can still reach the previous client before the foreground request is processed.
