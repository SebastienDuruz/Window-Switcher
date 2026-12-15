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
    A --> W[WinAccessorBase.TryActivateWindowFromKeybindAsync]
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
| `INativeHotkeySource` (internal) | `K/Abstractions/` | Implemented by `WindowsGlobalKeyboardListener`: registers shortcuts with `RegisterHotKey` and raises `HotkeyPressed` from `WM_HOTKEY`. Its presence makes the runtime create the single-reader activation queue. |
| `WindowsHotkeyMapper` | `K/Listeners/Windows/` | `KeyCombination` → `RegisterHotKey` modifiers and virtual key (`TryMap`). |
| `IKeyboardLayout`, `KeyboardPosition`, `RuntimeKeyboardLayoutFactory` | `K/Abstractions/`, `K/Models/`, `K/Factories/` | Names a physical key position after the active layout (see [Keyboard layouts](#keyboard-layouts)). One shared singleton. |

## Startup order

`App.StartGlobalKeyboardPipelineAsync` (not awaited) starts the runtime service first (it attaches itself as `listener.InputFilter` and pushes native hotkeys), then the keyboard service (starts the OS listener). While the runtime runs, every `BindingsChanged` pushes the new combinations to `INativeHotkeySource.SetHotkeys`; `StopAsync` clears them with `SetHotkeys([])` and returns a task that completes when the Windows activation queue has stopped. The filter must be in place before the first event. The result goes to `IGlobalKeyboardStartupStatusService` (`ReportStarted` / `ReportStartupFailure`); it is only set at startup and is not updated if Linux access changes later. On exit: cancel, stop the runtime, stop the keyboard service.

## Filter rules (`GlobalWindowKeybindRuntimeService.ProcessEvent`)

- Not running or unresolvable key → **Forward**.
- **Modifiers (Ctrl, Alt, Shift, Meta) are always forwarded** and tracked in `_pressedModifiers`, so the system never sees them stuck. Consequence: the desktop may still react to a standalone Alt or Meta tap.
- Key resolution (`GlobalKeyEventKeyResolver.TryResolve` with the shared `IKeyboardLayout`): a Linux event carries an evdev position, which the layout names; a Windows event carries a virtual key code, which Windows already derived from the foreground layout.
- Primary key down → build `KeyCombination` from the pressed modifiers; no match → Forward.
  - `KeybindFilterCatalogSnapshot.TryResolveTarget` treats both Enter keys alike: an exact binding wins, otherwise `Enter` falls back to `NumPadEnter` and the reverse, so either Enter key triggers a shortcut stored with the other one.
  - For a registered Windows hotkey, **Forward** the press and release. Activation comes from `WM_HOTKEY` and Windows needs the release so the next press can trigger it with `MOD_NOREPEAT`.
  - Otherwise enqueue the target on Windows or start `ActivateTargetAsync` on Linux. **Consume** the press and release.
- The initial match determines release routing even if the user releases a modifier first. Autorepeat is consumed for either kind of matched shortcut. Unmatched keys are forwarded.
- `Reset()` clears state when key-ups may have been lost (Linux device regeneration).
- Keybind target ids and combinations are never logged (titles are embedded in target ids).

## Windows listener

`K/Listeners/Windows/WindowsGlobalKeyboardListener.cs` (+ `WindowsKeyboardHookProcessor`, `WindowsHotkeyMapper`):

- A background thread `WindowSwitcher-GlobalKeyboardHook` installs `WH_KEYBOARD_LL` and runs a message loop (`WM_HOTKEY` → hotkey pressed; `WM_APP+1` → re-apply hotkeys; `WM_QUIT` to stop).
- Hook callback: build the event (key down/up, repeat detection, extended flag), ask the filter, raise `KeyEvent`, return 1 to swallow on Consume. Exceptions pass the key through. **Injected events (`LLKHF_INJECTED`) are ignored.**
- `INativeHotkeySource.SetHotkeys` stores the combinations and posts `WM_APP+1`; the hook thread (whose message queue exists once `PeekMessage` ran) unregisters every hotkey, then registers each combination as a thread hotkey with `RegisterHotKey(IntPtr.Zero, id, modifiers | MOD_NOREPEAT, vk)`. Combinations the system refuses stay on the hook path; their number is logged at Information, never the combinations. `WindowsHotkeyMapper.TryMap` returns `false` (hook only) for Enter, NumPadEnter, NumPadDecimal and PrintScreen, whose virtual key is ambiguous. `IsHotkeyRegistered` reads a `FrozenSet` published with `Volatile.Write`; a `WM_HOTKEY` whose id is no longer registered is ignored.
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
- `WindowActivated` is raised after every success (on Windows, success means the foreground was confirmed within 200 ms; a late or superseded confirmation updates neither the active client nor the highlight); `FloatingPreviewCoordinator` marshals it to the UI thread to move the highlight and apply "Hide active preview".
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
3. `SettingsWindow.WindowKeyDown` forwards keys only on the Keybinds page → `AvaloniaKeybindCaptureMapper.Create` with the shared `IKeyboardLayout` (modifier-only keys rejected) → `TryCaptureKey`. The Avalonia `PhysicalKey` gives the position, which the layout names exactly as the listener does (see [Keyboard layouts](#keyboard-layouts)); a position the layout cannot name is rejected as unsupported. Capture falls back to Avalonia `Key`, which already follows the layout, only when there is no position (virtual input) or the position has no `KeybindPrimaryKey` alias.
4. Save → `WindowKeybindManager.AddShortcut`; errors (duplicate, conflict) are shown in the status line and capture stays open.
5. ✕ on a chip → `RemoveShortcut`.
6. Banner from `IGlobalKeyboardStartupStatusService`: Linux input access denied (with `sudo usermod -aG input "$USER"`) or generic failure.

### Keyboard layouts

A shortcut is the key that carries its name on the user's layout, on both platforms: `Y` is the key labelled Y on a QWERTZ keyboard, and switching layout moves the shortcut with the label. Capture and listeners name keys through the same `IKeyboardLayout` (`K/Abstractions/`), so a shortcut always fires on the key pressed during capture.

- `KeyboardPosition` is a physical position, named after the key that the US layout puts there. Avalonia `PhysicalKey` and evdev codes are positions.
- Only the alphanumeric block depends on the layout: letters, the digit row and punctuation, listed with their set-1 scan code in `K/Layouts/KeyboardLayoutPositions` (evdev codes are equal to these scan codes for this block). Every other position keeps its name.
- `RuntimeKeyboardLayoutFactory.Create()` (DI singleton) picks the implementation:

| Platform | Implementation | Source |
| --- | --- | --- |
| Windows | `WindowsKeyboardLayout` | `MapVirtualKeyEx` with the calling thread's layout. Only capture uses it, on the UI thread; the hook and `RegisterHotKey` already work on virtual key codes of the foreground layout. |
| Linux, X11 session | `X11KeyboardLayout` | XKB keymap of the X server (libX11), **active group**. |
| Linux, Wayland session | `X11KeyboardLayout` | XKB keymap of Xwayland, which mirrors the compositor's, **first group**: Xwayland only learns the active group while one of its windows has focus. |
| Other, or no X server / XKB | `KeyboardLayoutTable.UsLayout` | US names (positions). |

`KeyboardLayoutTable.FromKeysyms` builds an immutable table from the keysyms of a group. It names each position the way Windows assigns virtual key codes, so both platforms agree:

1. a Latin letter on the unshifted or shifted level (QWERTZ `Y`, AZERTY `A`);
2. else a digit (the AZERTY top row has its digits on the shifted level);
3. else a punctuation sign that has a `KeybindPrimaryKey`;
4. else a Latin letter of another group (Cyrillic, Greek...);
5. else the US name of the position, unless another position already produces that key: then the key cannot be bound (German `ß` while `-` names another key).

`X11KeyboardLayout` reads the table once at creation, then a long-running task polls its own X connection every 500 ms for XKB keymap events (and group events under X11). After a change it reopens the connection, because Xlib may keep serving the keymap it cached, and publishes the new table with `Volatile.Write`; readers never lock. If the connection is lost, the last table stays in use.

Shortcuts saved before layout support on Linux were positions. On a non-US layout, a letter, digit or punctuation shortcut now fires on the key that carries its name; recapture it if needed. There is no migration.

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
4. `K/Listeners/Windows/WindowsHotkeyMapper` (`ToVirtualKeyCode`: return 0 for an ambiguous VK, so `TryMap` leaves it to the hook, and list it in `WindowsHotkeyMapperTests.KeysWithoutUniqueVirtualKey`).
5. Make sure an Avalonia `PhysicalKey` maps to it (alias if needed), and an Avalonia `Key` for the capture fallback. Do not make the Linux resolver accept Avalonia names.
6. If its key depends on the layout, add its position and scan code to `K/Layouts/KeyboardLayoutPositions` and, for a punctuation sign, its keysym to `KeyboardLayoutTable.Punctuation`.

### Add a platform listener

1. Implement `IGlobalKeyboardListener` like the existing ones: no-op start/stop when already in that state, call `InputFilter?.ProcessEvent` **synchronously** before delivering each key, treat filter exceptions as Forward, swallow on Consume, raise `KeyEvent` with per-subscriber isolation, call `InputFilter.Reset()` when key-ups may be lost.
2. Add `GlobalKeyboardEventMapper.FromXxx` with a new `Platform` string and the matching branch in `GlobalKeyEventKeyResolver.TryResolve`.
3. Optionally implement `INativeHotkeySource` (internal). Its presence makes the runtime route matches through the single-reader activation queue, cancelled on stop; without it, each match starts `ActivateTargetAsync` without cancellation.
4. Register it in `RuntimeGlobalKeyboardListenerFactory` and the OS guard in `PlatformServiceCollectionExtensions`.
5. Map permission exceptions in `GlobalKeyboardStartupStatusService.ReportStartupFailure` (new `GlobalKeyboardStartupIssueKind`, title in `KeybindSettingsViewModel`).
6. Tests: `RuntimeGlobalKeyboardListenerFactoryTests` and reachability tests like `KeyMappingConsistencyTests`.

## Invariants

- The runtime starts before the listener.
- Modifiers are never consumed. A shortcut matched by the hook or evdev consumes its primary key from press to release; a registered Windows hotkey forwards press and release, and only its autorepeat is consumed.
- Capture and listeners name keys through the same `IKeyboardLayout`.
- `KeyCombination` is mutable but used as a dictionary key: clone or normalize at every boundary.
- On Linux the grab must always be released on failure, or the user loses the keyboard.

## Tests

`src/WindowSwitcher.Tests/Platform/Keybinds/`: `GlobalWindowKeybindRuntimeServiceTests`, `KeyCombinationParserTests`, `KeybindCatalogBuilderTests`, `KeyMappingConsistencyTests`, `WindowsHotkeyMapperTests`, `WindowKeybindManagerTests`, `WindowKeybindTargetCatalogServiceTests`, `WindowKeybindActivatorTests`. `Platform/Input/`: `GlobalKeyboardServiceTests`, `GlobalKeyboardEventMapperTests`, `WindowsKeyboardHookProcessorTests`, `LinuxGlobalKeyboardListenerTests`, `LinuxEvdevReaderTests`, `LinuxIoctlTests`, `NullGlobalKeyboardListenerTests`, `RuntimeGlobalKeyboardListenerFactoryTests`. `Windows/KeybindSettingsViewModelTests`, `Windows/AvaloniaKeybindCaptureMapperTests`, `Services/GlobalKeyboardStartupStatusServiceTests`. Layouts: `Platform/Keybinds/KeyboardLayoutTableTests` (fake QWERTZ, AZERTY and Cyrillic keymaps), `KeyMappingConsistencyTests.LayoutScanCodes_AreTheEvdevCodesOfTheirPositions`, `Platform/X11/X11KeyboardLayoutIntegrationTests` (integration, needs `DISPLAY`).
