# AGENTS

Purpose: Define strict, enforceable engineering guidelines for contributing to Window Switcher. This document targets senior .NET developers and MUST be followed during development and code review.

For the contribution process (branches, commit messages, pull requests), see [`CONTRIBUTING.md`](CONTRIBUTING.md). User-facing documentation and build-from-source instructions live in [`README.md`](README.md).

---

## Start Here: Developer Documentation

The [`docs/`](docs/README.md) folder documents the architecture, the features, and their real implementation. It is the starting point for any agent or developer looking for information about the project. Before changing code, read [`docs/README.md`](docs/README.md) and the page of the area you are changing.

| Page | Read it when you work on |
| --- | --- |
| [`docs/README.md`](docs/README.md) | Index, "where to change what" table, glossary, documentation maintenance rules |
| [`docs/architecture/overview.md`](docs/architecture/overview.md) | Projects, layers, folder map, main runtime objects, threading |
| [`docs/architecture/startup-and-composition.md`](docs/architecture/startup-and-composition.md) | `Program`, `App`, DI registrations, `MainWindow` composition, shutdown |
| [`docs/architecture/configuration.md`](docs/architecture/configuration.md) | `config.json`, `ConfigFile`, `ConfigFileAccessor` |
| [`docs/architecture/logging-and-telemetry.md`](docs/architecture/logging-and-telemetry.md) | Serilog, Sentry, telemetry |
| [`docs/architecture/platform-matrix.md`](docs/architecture/platform-matrix.md) | OS/session/desktop detection, implementation per platform |
| [`docs/features/window-discovery-and-filters.md`](docs/features/window-discovery-and-filters.md) | Window accessors, filters, main list, activation, rename |
| [`docs/features/preview-capture.md`](docs/features/preview-capture.md) | DWM, X11 and PipeWire capture backends |
| [`docs/features/floating-previews.md`](docs/features/floating-previews.md) | Floating preview windows, placement, size, interaction |
| [`docs/features/global-keybinds.md`](docs/features/global-keybinds.md) | Global keyboard listeners, keybind runtime, activation, keybind settings |
| [`docs/features/settings-and-ui.md`](docs/features/settings-and-ui.md) | Settings window, settings reference, main window, theming, mock-up |
| [`docs/features/diagnostics-and-updates.md`](docs/features/diagnostics-and-updates.md) | About page, dependency reporting, update services |
| [`docs/development/testing.md`](docs/development/testing.md) | Test stack, helpers, conventions, coverage |
| [`docs/development/build-and-packaging.md`](docs/development/build-and-packaging.md) | Project files, native PipeWire build, packaging |
| [`docs/mock-up/index.html`](docs/mock-up/index.html) | Every UI change (update it first) |

Documentation rules:

- The documentation in `docs/` MUST be updated in the same change as any code modification that alters behavior, structure, a public contract, a configuration property, a platform decision, or a test convention. The mapping from code area to page is in [`docs/README.md`](docs/README.md#keeping-this-documentation-current).
- A new subsystem MUST get its own page in `docs/features/`, linked from `docs/README.md` and from the table above.
- Documentation MUST be written in English and MUST describe the code as it is.
- A pull request whose documentation is out of date with its code MUST NOT be approved.

---

## Stack and Structure

- Solution: `Window-Switcher.slnx`
- UI: `src/WindowSwitcher/` (Avalonia)
- Core/Library: `src/WindowSwitcher.Lib/`
- Tests: `src/WindowSwitcher.Tests/`
- Target framework: `.NET 10` (`net10.0`)
- MVVM: `CommunityToolkit.Mvvm`

---

## Build, Run, Test (Local)

- Build: `dotnet build Window-Switcher.slnx`
- Run: `dotnet run --project src/WindowSwitcher/WindowSwitcher.csproj`
- Tests: `dotnet test --project src/WindowSwitcher.Tests/WindowSwitcher.Tests.csproj` (Microsoft.Testing.Platform, selected in `global.json`)
- Coverage: `make coverage` (HTML and text report in `artifacts/coverage/report`, exclusions in `coverage.runsettings`)

All changes MUST compile and all tests MUST pass before submission.

---

## Architecture Rules

- UI layer MUST NOT contain business logic.
- ViewModels MUST NOT perform direct I/O or OS calls.
- All system/OS interactions MUST go through `WindowSwitcher.Lib`.
- OS-specific code MUST be isolated in `src/WindowSwitcher.Lib/Data/Platform/WindowAccess`.
- Direct access from UI to OS APIs (including P/Invoke) is strictly forbidden.
- No cross-layer shortcuts are allowed.

---

## MVVM Rules

- ViewModels MUST be UI-agnostic.
- Code-behind MUST remain minimal and contain no business logic.
- Commands MUST be used instead of event handlers.
- Use `ObservableObject` and `[ObservableProperty]` consistently.

---

## Coding Conventions (Microsoft-Aligned)

### Nullability

- `<Nullable>enable</Nullable>` MUST remain enabled.
- Null-forgiving operator (`!`) MUST NOT be used unless strictly justified.
- Use `ArgumentNullException.ThrowIfNull` for validation.

### Asynchronous Programming

- All I/O and long-running operations MUST be asynchronous.
- Blocking calls (`.Result`, `.Wait()`) are strictly forbidden.
- UI thread MUST NEVER be blocked.
- UI updates MUST use `Dispatcher.UIThread`.

### Concurrency

- Long-running operations MUST support `CancellationToken`.
- Shared state MUST be protected (no unsafe concurrent access).
- Prefer immutable data over locking.
- Resources MUST be properly disposed (`IDisposable`).

### Collections

- Prefer `IReadOnlyCollection` (or stricter abstractions) for inputs.
- Avoid concurrent mutations of shared collections.

---

## API Design

- Public APIs MUST be minimal, explicit, and intention-revealing.
- Implementation details MUST NOT leak through public contracts.
- Prefer immutable models.
- Avoid `object`, `dynamic`, or weakly-typed APIs.

---

## Exceptions and Error Handling

- Exceptions MUST represent programmer errors or unexpected failures.
- Exceptions MUST NOT be used for control flow.
- Fail fast on invalid states.
- Expected errors MUST be handled and translated into user-facing messages.

---

## Configuration

- All configuration access MUST go through `ConfigFileAccessor`.
- Direct file I/O from the UI layer is forbidden.

---

## Logging

- All unexpected errors MUST be logged.
- Silent failures are forbidden.
- Logs MUST NOT contain sensitive data (no window titles, keystrokes, credentials or DSNs).
- Logging uses Serilog through `Serilog.ILogger`. Classes receive the logger through their constructor when they are constructed by tests; `Log.ForContext<T>()` is only used as the default at composition points or in static native helpers.
- The process-wide logger is configured in `Program.Main` right after the single-instance check, before any service is resolved (`Hosting/AppLogging.cs`): rolling file under the platform log folder (`StaticData.LogFolder`), asynchronous writes, and a global filter that drops identical messages repeated within 30 seconds. Call sites in hot paths do not need their own throttling.
- Message templates MUST be constant strings with named properties; pass the exception object as the first argument instead of formatting `exception.Message`.
- Level classification:
  - `Debug`: best-effort cleanup failures (dispose, stop during shutdown).
  - `Information` / `Warning`: expected environment conditions (missing optional dependency, portal declined or timed out, device unavailable).
  - `Error`: unexpected failures that leave a feature degraded.
  - `Fatal`: unhandled exceptions.
- An empty `catch` is only allowed for cancellation, disposal races and validation guards, and MUST carry a comment explaining why nothing is logged.

### Sentry (Error Tracking & Usage Metrics)
- Sentry is used to capture unhandled exceptions and basic usage metrics.
- Only the free tier of Sentry is used; event volume MUST be controlled.
- All unhandled exceptions MUST be reported to Sentry.
- Expected/user errors MUST NOT be sent as exceptions; use logging instead.
- PII and sensitive data MUST NOT be sent to Sentry (scrub or omit).
- Breadcrumbs SHOULD be used to provide minimal context for failures. Log events at `Information` and above are forwarded as breadcrumbs by `SentryBreadcrumbSink`, which sends only the message template, source context, level and exception type, never property values.
- Handled errors MUST NOT create Sentry events; only unhandled exceptions (and the existing config-load report) do.
- Sampling SHOULD be applied when necessary to stay within free-tier limits.
- Network failures to Sentry MUST NOT impact application behavior.

---

## Performance

- UI interactions MUST remain responsive (no perceptible blocking).
- Avoid unnecessary allocations in hot paths.
- Expensive OS calls SHOULD be cached when appropriate.

---

## Testing Guidelines

- All business logic MUST be covered by unit tests.
- ViewModels MUST be testable without UI runtime.
- External dependencies MUST be mockable.
- Avoid static dependencies; prefer dependency injection.
- Tests that only apply to one platform MUST call `Assert.Skip`/`Assert.SkipUnless` instead of returning early, so they are reported as skipped rather than passed.
- A test that documents a confirmed, not yet fixed bug MAY be skipped with a `Known bug:` reason; remove the skip together with the fix.
- Native integration tests carry `[Trait("Category", "Integration")]`. X11 tests need a display (`DISPLAY`, Xvfb in CI). Capture tests draw only off-screen override-redirect windows and skip under rootless Xwayland (Wayland desktops), which the X11 capture backend does not target; the keyboard layout test only reads the server keymap and runs there too.

---

## Naming Conventions

- Use PascalCase for public members.
- Use meaningful, intention-revealing names.
- Avoid abbreviations unless widely accepted.

---

## Quality Requirements

- Public APIs in `WindowSwitcher.Lib` MUST include XML documentation.
- Code MUST be readable, maintainable, and self-explanatory.

---

## Contribution Rules

- Changes MUST be small, focused, and reviewable.
- All changes SHOULD include tests when applicable.
- Changes MUST update the affected pages in `docs/` (see [Start Here](#start-here-developer-documentation)).
- Code MUST comply with this document before submission.
- Any deviation MUST be explicitly justified in the PR.

---

## Non-Goals

- This document does not cover UI/UX design decisions.
- This document does not replace architectural discussions for major changes.

