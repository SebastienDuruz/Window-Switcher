# Configuration (`config.json`)

All persisted user data lives in one JSON file, read and written only through `ConfigFileAccessor` (rule in [`AGENTS.md`](../../AGENTS.md)).

Files: `src/WindowSwitcher.Lib/Data/ConfigFileAccessor.cs`, `src/WindowSwitcher.Lib/Data/StaticData.cs`, `src/WindowSwitcher.Lib/Models/ConfigFile.cs`, `src/WindowSwitcher.Lib/Models/WindowConfig.cs`.

## Paths (`StaticData`)

| Item | Windows | Linux |
| --- | --- | --- |
| `DataFolder` (contains `config.json`) | `%APPDATA%\WindowSwitcher` | `~/.config/WindowSwitcher` (`SpecialFolder.ApplicationData`) |
| `LogFolder` | `%LOCALAPPDATA%\WindowSwitcher\logs` | `$XDG_STATE_HOME/WindowSwitcher/logs`, default `~/.local/state/WindowSwitcher/logs` (relative `XDG_STATE_HOME` ignored) |

`StaticData` also holds `AppName = "WindowSwitcher"`, the global shutdown flag `AppClosing`, and `enum PrefixWindowType { whitelist, blacklist }`. `DataFolder` has a public setter used by tests.

## Schema: `ConfigFile`

Serialized with Newtonsoft.Json (default settings, indented, PascalCase property names). There is no schema version: `NormalizeConfig` is the migration layer.

| Property | Type | Default | Used by |
| --- | --- | --- | --- |
| `ResizeWindows` | bool | `true` | per-preview resize by dragging edges (`FloatingWindow.ApplySettingsCore`) |
| `MoveWindows` | bool | `true` | "Drag previews" (read at pointer press) |
| `StartMinimized` | bool | `false` | read once by `MainWindow` at construction |
| `SentryDsn` | string | built-in DSN | Sentry target for custom builds; **not** an opt-out |
| `TelemetryInstallationId` | string | new GUID | anonymous Sentry user id |
| `UseFixedWindowSize` | bool | `false` | "Fixed" size mode |
| `FocusOnHover` | bool | `false` | hover activation (read at pointer enter) |
| `WindowWidth` / `WindowHeight` | int | `300` / `200` | fixed preview size (UI range 10–2000) |
| `PreviewHighlightColor` | string | `#E3008C` | `HighlightColorApplier`, preview label and outline |
| `EnablePreviews` | bool | `true` | "Live content"; capture runs only when `EnablePreviews && ShowFloatingWindows` |
| `ShowFloatingWindows` | bool | `true` | "Show floating previews" |
| `HideActivePreview` | bool | `false` | `FloatingPreviewCoordinator` |
| `WhitelistPrefixes` | `List<string>` | `[]` | "Shown windows" — substring match (see [filters](../features/window-discovery-and-filters.md#filter-semantics)) |
| `BlacklistPrefixes` | `List<string>` | `[]` | "Hidden windows" — whole-title match |
| `FloatingWindowsConfig` | `List<WindowConfig?>` | `[]` | per-preview geometry and original title, keyed by `ConfigKey` |
| `WindowKeybindTargets` | `List<WindowKeybindTargetConfig>` | `[]` | global keybinds (see [Global keybinds](../features/global-keybinds.md#persistence)) |
| `ScreenCastRestoreTokens` | `Dictionary<string,string>` | `{}` | Wayland portal restore tokens (see [Preview capture](../features/preview-capture.md#restore-tokens)) |

`WindowConfig` fields are described in [Window discovery](../features/window-discovery-and-filters.md#window-model-windowconfig). When persisted, `WindowId` is blanked and `ConfigKey` is the identity: `"<process>|<title>"`, both trimmed and lowercased (title only when there is no process name), computed by `ConfigFileAccessor.CreateConfigKey`.

## `ConfigFileAccessor` API

Process-wide singleton: `ConfigFileAccessor.GetInstance()` (`Lazy`). The `internal` constructor exists for tests. It is **not** in the DI container; about fifteen classes call `GetInstance()` directly.

| Member | Behavior |
| --- | --- |
| `GetFilePath()` | Absolute path of `config.json`. |
| `ConsumeLastReadFailure()` | Returns and clears the `ConfigLoadFailure(Reason, ExceptionType, DefaultsRestored)` of the startup read. |
| `Config` | Deep-cloned snapshot. |
| `ReadConfig<T>(Func<ConfigFile,T>)` | Runs the reader on a clone, **under the lock**. |
| `UpdateConfig(Action<ConfigFile>)` / `UpdateConfigAsync(...)` | Mutates under the lock, normalizes, bumps the version, writes the file atomically. |
| `WriteUserSettings()` | Writes the current state synchronously (used by `IMainWindowConfigurationService.PersistUserSettings`). `UpdateConfigAsync` is the only asynchronous writer. |
| `SaveFloatingWindowSettings(WindowConfig)` | Upserts a preview entry by `ConfigKey` (clone, `WindowId` blanked). |
| `GetFloatingWindowConfig(WindowConfig)` | Finds the entry by key, falls back to a normalized-title match (rewrites and persists the key); returns a clone carrying the runtime `WindowId` and `ProcessName`. |
| `ResetUserSettings()` | Writes a normalized `new ConfigFile()`. |
| `ResetFloatingWindowSettings()` | Clears `FloatingWindowsConfig`. |
| `SavePrefixesList`, `SaveBlacklist`, `SaveWindowKeybindTargets` | Typed writers. |

UI-side wrappers (`src/WindowSwitcher/Windows/Services/`): `ConfigFileSettingsRepository` (`ISettingsRepository`), `ConfigFileWindowFilterSettingsProvider` (`IWindowFilterSettingsProvider`), `ConfigFileMainWindowConfigurationService` (`IMainWindowConfigurationService`), `ConfigFileFloatingWindowSettingsService` (`IFloatingWindowSettingsService`). Lib-side: `WindowKeybindManager` (keybinds), `ConfigScreenCastRestoreTokenStore` (portal tokens).

## Persistence behavior

- **Every mutation writes the file immediately.** There is no debounce, no file watcher, and no change event. Batch changes on hot paths.
- **Concurrency:** `_syncRoot` protects the in-memory config; `_fileWriteGate` serializes disk writes; `_configVersion` makes the latest change win (`WriteConfigAtomicIfCurrent` skips stale snapshots).
- **Atomic write:** `config.json.<guid>.tmp` then `File.Move(..., overwrite: true)`.
- **Load failures** (`ReadUserSettings`): missing file → defaults written. Unreadable file (`io_error`, `access_denied`, `invalid_json`, `unexpected_error`) → defaults in memory, the file is renamed `config.json.unreadable-<UTC timestamp>`. If that rename fails, `_persistenceSuspended` is set and **nothing is written for the rest of the session** (never overwrite a file that failed to load). The failure is reported once to Sentry as `config_load_failure`.
- **Normalization** (`NormalizeConfig`, on load and every update): null lists become empty; a null `SentryDsn` becomes an empty string; invalid `TelemetryInstallationId` is regenerated; null preview entries are dropped and missing `ConfigKey`s computed; `WindowKeybindTargets` rebuilt through `KeybindCatalogBuilder.Build`; blank `ScreenCastRestoreTokens` entries dropped. If normalization changes the JSON, the file is rewritten at startup.

## Adding a config property

1. Add the property with its default to `ConfigFile`.
2. **Copy it in `ConfigFileAccessor.CloneConfig`.** Properties are copied by hand: a missing line makes every snapshot return the default and the value is lost on the next write.
3. Handle `null` or invalid values from a hand-edited file in `NormalizeConfig`.
4. Expose it to the UI (see [Settings and UI](../features/settings-and-ui.md#add-a-setting-end-to-end)).
5. Tests in `src/WindowSwitcher.Tests/Data/ConfigFileAccessorTests.cs` (use `[Collection(ConfigFileAccessorIsolationCollection.Name)]` and `ConfigFileAccessorTestFactory`).
6. Update the "Configuration and data" section of `README.md` if the file content changes in a user-visible way.

## Invariants

- Never call back into `ConfigFileAccessor` from inside a `ReadConfig`/`UpdateConfig` delegate (it runs under the lock), and never block inside it.
- `WindowConfig.Clone()` is a `MemberwiseClone`; a list item and a preview config are different instances once a persisted config exists.
- Renaming a property breaks existing user files (Newtonsoft ignores unknown members and falls back to defaults). Keep names stable or migrate in `NormalizeConfig`.
- `KeybindPrimaryKey` values are stored by **name**: never rename enum members.
