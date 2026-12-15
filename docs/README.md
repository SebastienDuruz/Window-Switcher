# Window Switcher developer documentation

This folder describes how Window Switcher is built: architecture, features, and their real implementation. It is written for developers and AI agents who need to find **where** and **how** to implement or change something.

- Users: read the root [`README.md`](../README.md).
- Contribution process (branches, commits, pull requests): [`CONTRIBUTING.md`](../CONTRIBUTING.md).
- Normative engineering rules: [`AGENTS.md`](../AGENTS.md). This documentation explains the code; `AGENTS.md` says what is allowed.

## Reading order

1. [Architecture overview](architecture/overview.md) — projects, layers, folder map, threading.
2. The feature page of the area you are changing (table below).
3. [Testing](development/testing.md) before writing tests.

## Contents

| Page | Covers |
| --- | --- |
| **Architecture** | |
| [Overview](architecture/overview.md) | Projects, layers and dependency rules, Lib folder map, main runtime objects, threading model |
| [Startup and composition](architecture/startup-and-composition.md) | `Program`, `App`, DI registrations, `MainWindow` as UI composition root, shutdown order |
| [Configuration](architecture/configuration.md) | `config.json` schema, `ConfigFileAccessor` API, persistence, normalization, adding a property |
| [Logging and telemetry](architecture/logging-and-telemetry.md) | Serilog setup, repeated-event filter, Sentry build switch, what is sent |
| [Platform matrix](architecture/platform-matrix.md) | OS/session/desktop detection and which implementation runs where |
| **Features** | |
| [Window discovery, filters, activation and renaming](features/window-discovery-and-filters.md) | `WinAccessorBase` and its implementations (Win32, X11/EWMH, KWin, composite), refresh loop, filters, main list commands, rename |
| [Preview capture](features/preview-capture.md) | DWM thumbnails, X11 capture, PipeWire/portal capture, restore tokens, GPU/CPU frames |
| [Floating previews](features/floating-previews.md) | Floating window lifecycle, frame display, placement, size modes, interaction, highlight, hide/show |
| [Global keybinds](features/global-keybinds.md) | Keyboard listeners (Windows hook + `RegisterHotKey`, Linux evdev/uinput), keyboard layouts, filter rules, targets, activation, persistence, settings UI |
| [Settings and UI](features/settings-and-ui.md) | Window/view model map, settings reference, resets, main window, theming, mock-up |
| [Diagnostics and updates](features/diagnostics-and-updates.md) | About page data, missing dependency reporting, update services |
| **Development** | |
| [Testing](development/testing.md) | Test stack, helpers, conventions, folder mapping, coverage |
| [Build and packaging](development/build-and-packaging.md) | MSBuild properties, native PipeWire build, packaging project |
| [Interface mock-up](mock-up/index.html) | HTML/CSS reference of every screen; UI changes start here |

## Where to change what

| I want to… | Read | Main code |
| --- | --- | --- |
| Support a new OS, session or desktop | [Platform matrix](architecture/platform-matrix.md) | `Data/Platform/**/Factories/`, `Hosting/PlatformServiceCollectionExtensions.cs` |
| Change how windows are listed, activated or renamed | [Window discovery](features/window-discovery-and-filters.md) | `Data/Platform/WindowAccess/Accessors/` |
| Change filter semantics | [Window discovery](features/window-discovery-and-filters.md#change-filter-semantics) | `ViewModels/WindowListViewModel.cs`, `Windows/Services/PrefixListService.cs` |
| Add a main-list or preview context menu action | [Window discovery](features/window-discovery-and-filters.md#add-a-per-window-action-to-the-main-list) | `ViewModels/MainWindowViewModel.cs`, `Windows/MainWindow.axaml.cs`, `Windows/FloatingWindow.axaml.cs` |
| Add or fix a preview backend | [Preview capture](features/preview-capture.md#add-a-preview-backend) | `Data/Platform/WindowAccess/PreviewFrames/` |
| Change preview placement, size or interaction | [Floating previews](features/floating-previews.md) | `Windows/FloatingWindow.axaml.cs`, `Windows/Services/Preview*`, `FloatingWindowService.cs` |
| Add a keybind action or key | [Global keybinds](features/global-keybinds.md#recipes) | `Data/Platform/Keybinds/` |
| Add a setting | [Settings and UI](features/settings-and-ui.md#add-a-setting-end-to-end) | `Models/ConfigFile.cs`, `ConfigFileAccessor.CloneConfig`, `ViewModels/SettingsViewModel.cs`, `Windows/Settings/*.axaml` |
| Add a settings page or dialog | [Settings and UI](features/settings-and-ui.md#recipes) | `ViewModels/SettingsPage.cs`, `Windows/SettingsWindow.axaml` |
| Add a diagnostic or a dependency report | [Diagnostics and updates](features/diagnostics-and-updates.md#recipes) | `Data/Platform/Diagnostics/`, `ViewModels/AppInfoViewModel.cs` |
| Add a DI service | [Startup and composition](architecture/startup-and-composition.md#adding-a-service) | `Hosting/PlatformServiceCollectionExtensions.cs` |
| Log something or touch Sentry | [Logging and telemetry](architecture/logging-and-telemetry.md) | `Hosting/AppLogging.cs`, `Diagnostics/` |

Paths in this table are relative to `src/WindowSwitcher/` (UI) or `src/WindowSwitcher.Lib/` (`Data/`, `Models/`).

## Glossary

| Term | Meaning |
| --- | --- |
| Accessor | A `WinAccessorBase` implementation: lists, activates and renames windows of other applications. |
| Window id | Opaque per-backend id of a window (`HWND` decimal, `0x…` X11 id, `kwin:<guid>`). Not persistent. |
| Config key | Persistent identity of a preview layout: `"<process>|<title>"`, lowercased. |
| Target id | Persistent identity of a keybind target: `action:<name>` or `"<process>|<title>"`, lowercased. |
| Whitelist / blacklist | "Shown windows" (substring match) / "Hidden windows" (whole-title match); stored as `WhitelistPrefixes` / `BlacklistPrefixes`. |
| Temporary blacklist | In-memory list of window ids hidden until restart. |
| Preview / floating window | The always-on-top `FloatingWindow` that shows one target window. |
| Active preview | The preview of the client last activated through Window Switcher; drives the highlight and "Hide active preview". |
| Frame provider | An `IPreviewFrameProvider`: streams frames (X11, PipeWire) or does nothing (Windows, unavailable backends). |
| Restore token | Single-use XDG ScreenCast portal token that re-selects a window without a picker. |
| Recent snapshot | Last window list read by the 250 ms refresh, reused by keybinds for up to 1 s. |

## Keeping this documentation current

This documentation is part of the code. **Every change that alters behavior, structure, a public contract, a configuration property, a platform decision, or a test convention must update the affected pages in the same change.**

| When you change… | Update |
| --- | --- |
| A project, layer, top-level folder, or the threading model | [Overview](architecture/overview.md) |
| `Program`, `App`, DI registrations, startup or shutdown order | [Startup and composition](architecture/startup-and-composition.md) |
| `ConfigFile`, `WindowConfig`, `ConfigFileAccessor` | [Configuration](architecture/configuration.md) (and README "Configuration and data") |
| Logging setup, Sentry options, telemetry events | [Logging and telemetry](architecture/logging-and-telemetry.md) (and README "Privacy and error reporting") |
| Detection rules or a `Runtime*Factory` | [Platform matrix](architecture/platform-matrix.md) (and README "Platform support") |
| A feature subsystem | Its page under `features/`, including recipes, invariants and the test list |
| A setting | [Settings and UI](features/settings-and-ui.md) settings table (and README "Settings reference") |
| Test helpers or conventions | [Testing](development/testing.md) |
| Project files, native build, packaging | [Build and packaging](development/build-and-packaging.md) |
| A screen | [`mock-up/index.html`](mock-up/index.html) first, then `make mockup-svg` |
| A new subsystem | A new page in `features/`, linked from this index and from `AGENTS.md` |

Writing rules:

- English only.
- Name types, members and files exactly; prefer member names over line numbers (line numbers rot).
- State facts that are true in the code; mark limitations and known bugs explicitly.
- Keep recipes actionable: the list of files to touch, in order, and the tests to update.
- Use Mermaid for diagrams (rendered by GitHub).
- Do not duplicate user documentation from the root README; link to it.
