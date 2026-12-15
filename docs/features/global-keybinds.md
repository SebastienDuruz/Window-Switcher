# Global keybinds

System-wide shortcuts that activate a specific client or run a built-in action (next, previous, focus active client).

Path shorthand: `K/` = `src/WindowSwitcher.Lib/Data/Platform/Keybinds/`.

## Pipeline

```mermaid
flowchart LR
    OS["OS input<br/>WH_KEYBOARD_LL hook / evdev"] --> L[IGlobalKeyboardListener]
    L -->|"ProcessEvent (sync)"| F["GlobalWindowKeybindRuntimeService<br/>(IKeyboardInputFilter)"]
    F -->|Forward / Consume| L
    F -->|match| A[IWindowKeybindActivator]
    A --> W[WinAccessorBase.TryActivateWindowAsync]
    A -->|WindowActivated| C[FloatingPreviewCoordinator]
    M[IWindowKeybindManager] -->|BindingsChanged| F
    M <--> CFG[(config.json<br/>WindowKeybindTargets)]
    UI[KeybindSettingsViewModel] --> M
```

| Type | File | Role |
| --- | --- | --- |
| `IGlobalKeyboardListener` | `K/Abstractions/` | OS hook. `InputFilter` property, `KeyEvent`, `StartAsync`, `StopAsync`. One shared singleton. |
| `RuntimeGlobalKeyboardListenerFactory` | `K/Factories/` | Windows → `WindowsGlobalKeyboardListener`; Linux → `LinuxGlobalKeyboardListener`; else `NullGlobalKeyboardListener`. |
| `GlobalKeyboardService` | `K/Services/` | Lifecycle wrapper (start/stop gate) and `KeyEvent` re-raise. |
| `GlobalWindowKeybindRuntimeService` | `K/Services/` | The filter: resolves keys, tracks modifiers, matches combinations, decides Forward/Consume, triggers activation. |
| `GlobalKeyEventKeyResolver` | `K/Runtime/` | `GlobalKeyEventArgs` → `ResolvedGlobalKeyEvent` (modifier or `KeybindPrimaryKey`). |
| `WindowKeybindManager` | `K/Services/` | Only writer of persisted keybinds; validation, duplicates, conflicts; `BindingsChanged`. |
| `WindowKeybindTargetCatalogService` | `K/Services/` | Targets offered in the UI: built-in actions + running windows + persisted orphans. |
| `WindowKeybindActivator` | `K/Services/` | Executes a target; cycle order; tracks the last activated client; `WindowActivated`. |
| `KeyCombination`, `KeybindPrimaryKey`, `KeyCombinationParser` | `K/Models/`, `K/Utilities/` | Shortcut model and string format. |
| `KeybindCatalogBuilder`, `KeybindCatalog`, `KeybindFilterCatalogSnapshot` | `K/Utilities/`, `K/Models/`, `K/Runtime/` | Normalized lookup tables. |

## Startup order

`App.StartGlobalKeyboardPipelineAsync` (not awaited) starts the runtime service first (it attaches itself as `listener.InputFilter` and pushes native hotkeys), then the keyboard service (starts the OS listener). The filter must be in place before the first event. The result goes to `IGlobalKeyboardStartupStatusService` (`ReportStarted` / `ReportStartupFailure`); it is only set at startup and is not updated if Linux access changes later. On exit: cancel, stop the runtime, stop the keyboard service.

## Filter rules (`GlobalWindowKeybindRuntimeService.ProcessEvent`)

- Not running or unresolvable key → **Forward**.
- **Modifiers (Ctrl, Alt, Shift, Meta) are always forwarded** and tracked in `_pressedModifiers`, so the system never sees them stuck. Consequence: the desktop may still react to a standalone Alt or Meta tap.
- Primary key down → build `KeyCombination` from the pressed modifiers; no match → Forward.
  - `KeybindFilterCatalogSnapshot.TryResolveTarget` treats both Enter keys alike: an exact binding wins, otherwise `Enter` falls back to `NumPadEnter` and the reverse. Windows captures keypad Enter as `Enter`, while Linux and older Windows captures store `NumPadEnter`.
  - For a registered Windows hotkey, **Forward** the press and release. Activation comes from `WM_HOTKEY` and Windows needs the release so the next press can trigger it with `MOD_NOREPEAT`.
  - Otherwise enqueue the target on Windows or start `ActivateTargetAsync` on Linux. **Consume** the press and release.
- The initial match determines release routing even if the user releases a modifier first. Autorepeat is consumed for either kind of matched shortcut. Unmatched keys are forwarded.
- `Reset()` clears state when key-ups may have been lost (Linux device regeneration).
- Keybind target ids and combinations are never logged (titles are embedded in target ids).

## Windows listener

`K/Listeners/Windows/WindowsGlobalKeyboardListener.cs` (+ `WindowsKeyboardHookProcessor`, `WindowsHotkeyMapper`):

- A background thread `WindowSwitcher-GlobalKeyboardHook` installs `WH_KEYBOARD_LL` and runs a message loop (`WM_HOTKEY` → hotkey pressed; `WM_APP+1` → re-apply hotkeys; `WM_QUIT` to stop).
- Hook callback: build the event (key down/up, repeat detection, extended flag), ask the filter, raise `KeyEvent`, return 1 to swallow on Consume. Exceptions pass the key through. **Injected events (`LLKHF_INJECTED`) are ignored.**
- `INativeHotkeySource.SetHotkeys` registers every combination with `RegisterHotKey(..., MOD_NOREPEAT)`; combinations the system refuses stay on the hook path. `WindowsHotkeyMapper.ToVirtualKeyCode` returns 0 (hook only) for Enter, NumPadEnter, NumPadDecimal and PrintScreen, whose virtual key is ambiguous.
- `KeyCode = "VK_XX"`; `KeyName` from `GetKeyNameText`.

## Linux listener

`K/Listeners/Linux/LinuxGlobalKeyboardListener.cs` (+ `LinuxUinputKeyboardForwarder`, `InputEventsCore/`):

- **Discovery** (`InputDeviceDiscovery`): probe `/dev/input/event*`; a keyboard has `EV_KEY` with `KEY_A`, `KEY_Z`, `KEY_ENTER`. The project's own virtual keyboard (vendor `0x1209`, product `0x0001`, name "Window Switcher Virtual Keyboard") is excluded to avoid a loop.
- **Permissions:** `LinuxInputAccessException` only when no accessible keyboard exists and at least one is inaccessible. No device at all → the listener runs idle. uinput failures raise `LinuxUinputAccessException` (internal, shown as a generic startup failure).
- **Grab:** each keyboard is grabbed exclusively (`EVIOCGRAB`); every event not consumed is re-injected through a uinput virtual keyboard whose key bits are the union of the physical keyboards' keys. Non-key, non-sync events are dropped; `EV_SYN` is forwarded only for frames with forwarded events.
- **Threads:** one reader task per device → bounded channel (2048, 250 ms write timeout) → **one** processor task that calls the filter serially. A reconciliation loop (every 2 s) rebuilds the device generation when the device signature changes or readers stopped; disconnected devices reopen after 500 ms.
- **Failure safety:** any processing or uinput failure releases all grabs (`_forwardingFailed`) so the keyboard keeps working; reconciliation retries.
- `KeyCode = "KEY_<code>"`, `KeyName` = the `KeyCode` enum name (resolution uses `KeyName`).

## Targets

| Kind | Id | Source |
| --- | --- | --- |
| Next client | `action:next-client` | `KeybindBuiltInTargets` |
| Previous client | `action:previous-client` | same |
| Focus active client | `action:focus-active-client` | same |
| A client window | `"<process>|<title>"` lowercased (`WindowTargetKeyFactory.Create`) | running windows of the main list, plus persisted orphans |

A client binding is keyed on process **and exact title**: if the title changes, the binding no longer matches (renaming a window gives it a stable title). Ids are always trimmed and lowercased.

## Activation (`WindowKeybindActivator`)

- **One activation at a time:** On Windows, `WM_HOTKEY` and hook matches enter the same single-reader queue in delivery order. The queue runs off the input and UI threads and cancels pending work on runtime stop. `WindowKeybindActivator` also uses a semaphore to serialize calls made directly to the activator.
- The accessor's recent snapshot (`TryGetRecentWindows`, max age 1 s) supplies known targets. A cache miss falls back to `GetWindowsAsync` so newly opened or renamed windows can still be found. On Windows the worker calls the native activation path directly from the resolved target.
- **Cycle candidates** re-apply the filters from `config.json`: title contains a whitelist entry, title not equal to a blacklist entry (the temporary blacklist is not applied here). The order is kept stable across cycles (`_cycleOrderWindowIds`), new windows appended.
- **Anchor** for next/previous: the OS foreground window (Windows only), else the last activated client, else first/last.
- **Active client** (`_lastActivatedClientId`) is updated after each successful activation and by `NotifyWindowActivated` (called by `FloatingPreviewCoordinator` when the user activates from a preview or the main list). "Focus active client" uses only this value.
- `WindowActivated` is raised after every success; `FloatingPreviewCoordinator` marshals it to the UI thread to move the highlight and apply "Hide active preview".
- Windows routes ordinary keys to its current foreground input queue, including while a switch is pending or after a refusal. The shortcut service forwards those keys immediately.

## Persistence

`ConfigFile.WindowKeybindTargets`:

```json
"WindowKeybindTargets": [
  {
    "TargetId": "action:next-client",
    "DisplayLabel": "Next client",
    "Shortcuts": [ { "Combination": { "Ctrl": true, "Alt": false, "Shift": false, "Meta": false, "Key": "Tab" } } ]
  }
]
```

`Key` is the `KeybindPrimaryKey` member **name**. Normalized on load and save by `KeybindCatalogBuilder.Build` (ids lowercased, invalid shortcuts dropped, first target wins on duplicate ids or combinations). `WindowKeybindManager`:

| Method | Result |
| --- | --- |
| `AddShortcut(targetId, label, combination)` | `KeybindShortcutAddResult`: `Invalid`, `Duplicate` (same target), `Conflict` (another target), `Added` |
| `RemoveShortcut` | Removing the last shortcut deletes the target. |
| `UpsertTarget`, `TryResolveTarget`, `GetShortcutsForTarget`, `GetTargets` | Clones only. |
| `NotifyConfigurationReplaced()` | Raises `BindingsChanged` after a settings reset. |

String format (`KeyCombinationParser`): tokens joined by `+`, canonical order `Ctrl+Alt+Shift+Meta+<Key>`; aliases `Control`, `Win`/`Windows`/`Super`/`Cmd`/`Command` for Meta; many key aliases (Avalonia and WinForms names).

## Settings UI

`src/WindowSwitcher/ViewModels/KeybindSettingsViewModel.cs`, `KeybindTargetRowViewModel.cs`, `Windows/Settings/KeybindSettingsPage.axaml`, `Windows/Keybinds/AvaloniaKeybindCaptureMapper.cs`, `Windows/Services/GlobalKeyboardStartupStatusService.cs`.

1. One row per target (`RefreshTargets` when the page is shown; client rows come from the main list's current windows).
2. "+" → `BeginCapture` (one row at a time).
3. `SettingsWindow.WindowKeyDown` forwards keys only on the Keybinds page → `AvaloniaKeybindCaptureMapper.Create` with `CurrentPlatformKeySource` (modifier-only keys rejected) → `TryCaptureKey`. The key source follows what the listener matches (see [Keyboard layouts](#keyboard-layouts)):
   - Windows (`LogicalKey`): only Avalonia `Key`, which comes from the layout's virtual key code. No fallback, because a position or symbol can name the virtual key code of another key on a non-US layout. Both Enter keys are captured as `Enter`, and either one triggers it.
   - Linux and others (`PhysicalKey`): `PhysicalKey` first, then `Key`, then `KeySymbol`.
4. Save → `WindowKeybindManager.AddShortcut`; errors (duplicate, conflict) are shown in the status line and capture stays open.
5. ✕ on a chip → `RemoveShortcut`.
6. Banner from `IGlobalKeyboardStartupStatusService`: Linux input access denied (with `sudo usermod -aG input "$USER"`) or generic failure.

### Keyboard layouts

Capture and listener must name keys the same way, or a shortcut fires on another key than the one pressed during capture.

| Platform | Listener matches | Captured from | Shortcut `Y` on a QWERTZ keyboard |
| --- | --- | --- | --- |
| Windows | Virtual key code, which follows the active layout (`RegisterHotKey` and the hook) | `Key` | The key labelled Y |
| Linux | evdev code, which is a position named after the US layout | `PhysicalKey` | The key labelled Z (US Y position); pressing the key labelled Y is captured and shown as `Z` |

On Windows a shortcut follows the layout: switching layout moves it with the label. On Linux it stays on the same position, and the settings show the US name of that position.

While the runtime is active, capturing a combination already bound triggers that binding (the listener consumes the key), so the conflict message only appears for keys that reach the window.

## Recipes

### Add a built-in action

1. `K/Utilities/KeybindBuiltInTargets.cs`: lowercase id `action:<name>`, display name, extend `IsBuiltInTarget`.
2. `K/Services/WindowKeybindTargetCatalogService.BuildActionTargets`: add it so the row always appears.
3. `K/Services/WindowKeybindActivator.TryActivateTargetAsync`: dispatch branch; raise `WindowActivated` if a window was focused. A non-activation action may require extending `IWindowKeybindActivator`, the only sink of the runtime.
4. Tests: `WindowKeybindTargetCatalogServiceTests`, `WindowKeybindActivatorTests`, `KeybindSettingsViewModelTests`.
5. README "Configure global keybinds" table and the mock-up Keybinds page.

### Support a new key

Mapping tables must stay consistent; `KeyMappingConsistencyTests`, `WindowsHotkeyMapperTests` and `AvaloniaKeybindCaptureMapperTests` enforce it.

1. `K/Models/KeybindPrimaryKey.cs`: add the member in its group without breaking contiguous ranges (A–Z, D0–D9, F1–F24, NumPad0–9). Never rename members (stored by name).
2. `K/Utilities/KeyCombinationParser.cs`: `ToPrimaryDisplayToken` and `PrimaryKeyAliases` (Avalonia `PhysicalKey`/`Key` names). The display token must parse back to the same key.
3. `K/Runtime/GlobalKeyEventKeyResolver.cs`: `ResolveLinuxPrimaryKey` (add to `InputEventsCore/Models/KeyCode.cs` if needed) and `TryResolveWindowsPrimaryKey`; add `InlineData` rows with codes from the kernel headers and Microsoft's VK table.
4. `K/Listeners/Windows/WindowsHotkeyMapper.ToVirtualKeyCode` (return 0 for an ambiguous VK and list it in `KeysWithoutUniqueVirtualKey`).
5. Make sure an Avalonia `PhysicalKey` (Linux capture) and an Avalonia `Key` (Windows capture) map to it (alias if needed). Do not make the Linux resolver accept Avalonia names.

### Add a platform listener

1. Implement `IGlobalKeyboardListener` like the existing ones: no-op start/stop when already in that state, call `InputFilter?.ProcessEvent` **synchronously** before delivering each key, treat filter exceptions as Forward, swallow on Consume, raise `KeyEvent` with per-subscriber isolation, call `InputFilter.Reset()` when key-ups may be lost.
2. Add `GlobalKeyboardEventMapper.FromXxx` with a new `Platform` string and the matching branch in `GlobalKeyEventKeyResolver.TryResolve`.
3. Optionally implement `INativeHotkeySource`.
4. Register it in `RuntimeGlobalKeyboardListenerFactory` and the OS guard in `PlatformServiceCollectionExtensions`.
5. Map permission exceptions in `GlobalKeyboardStartupStatusService.ReportStartupFailure` (new `GlobalKeyboardStartupIssueKind`, title in `KeybindSettingsViewModel`).
6. Tests: `RuntimeGlobalKeyboardListenerFactoryTests` and reachability tests like `KeyMappingConsistencyTests`.

## Invariants

- The runtime starts before the listener.
- Modifiers are never consumed; only the primary key of a matched shortcut, from press to release.
- `KeyCombination` is mutable but used as a dictionary key: clone or normalize at every boundary.
- On Linux the grab must always be released on failure, or the user loses the keyboard.

## Tests

`src/WindowSwitcher.Tests/Platform/Keybinds/`: `GlobalWindowKeybindRuntimeServiceTests`, `KeyCombinationParserTests`, `KeybindCatalogBuilderTests`, `KeyMappingConsistencyTests`, `WindowsHotkeyMapperTests`, `WindowKeybindManagerTests`, `WindowKeybindTargetCatalogServiceTests`, `WindowKeybindActivatorTests`. `Platform/Input/`: `GlobalKeyboardServiceTests`, `GlobalKeyboardEventMapperTests`, `WindowsKeyboardHookProcessorTests`, `LinuxGlobalKeyboardListenerTests`, `LinuxEvdevReaderTests`, `LinuxIoctlTests`, `NullGlobalKeyboardListenerTests`, `RuntimeGlobalKeyboardListenerFactoryTests`. `Windows/KeybindSettingsViewModelTests`, `Windows/AvaloniaKeybindCaptureMapperTests`, `Services/GlobalKeyboardStartupStatusServiceTests`.
