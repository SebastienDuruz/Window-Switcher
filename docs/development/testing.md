# Testing

Rules are in [`AGENTS.md`](../../AGENTS.md#testing-guidelines); this page explains the tooling and conventions in `src/WindowSwitcher.Tests/`.

## Commands

| Command | Purpose |
| --- | --- |
| `dotnet test --project src/WindowSwitcher.Tests/WindowSwitcher.Tests.csproj` | Full suite (includes Sentry tests, since the default build has Sentry). |
| `make test` | Same, compiled **without** Sentry (`SENTRY_TELEMETRY=false` by default in the Makefile). |
| `make coverage` | Tests with coverage; report in `artifacts/coverage/report`. |
| `xvfb-run --auto-servernum dotnet test --project ...` | Linux X11 integration tests without a desktop (as in CI). |
| `dotnet csharpier check .` | Formatting check (CI on Linux). |

CI (`.github/workflows/tests.yml`) runs on `ubuntu-24.04` (with `build-essential`, `pkg-config`, `libpipewire-0.3-dev`, Xvfb) and `windows-2025`.

## Stack

- xUnit.net v3 (`xunit.v3` 4.x) on Microsoft.Testing.Platform; the test project is an `Exe`. `global.json` selects the platform for `dotnet test` (`"test": { "runner": "Microsoft.Testing.Platform" }`), so the project is passed with `--project` and options such as `--no-build`, `--results-directory` or `--output Detailed` go straight to the platform. There is no VSTest adapter (`Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`).
- **No mocking library and no assertion library.** Fakes are hand-written, usually private nested classes in the test file (`FakeSettingsRepository`, `FakeAppUpdateService`, `ManualTimeProvider`, …). Use plain `Assert.*`.
- Both production assemblies grant `InternalsVisibleTo("WindowSwitcher.Tests")`, so internal types and internal test constructors (seams) are available.
- Test names follow `Member_Behavior` (for example `FetchWindowsWithFiltersAsync_KeepsWindows_WhenSnapshotIsUnavailable`).

## Helpers

| Helper | Use |
| --- | --- |
| `ImmediateViewModelDispatcher` | Synchronous `IViewModelDispatcher` for view model tests. |
| `TestConfig/ConfigFileAccessorTestFactory` | `CreateTempDataFolder()`, `CreateAccessor(folder)` (swaps `StaticData.DataFolder` and uses the internal constructor), `DeleteDirectory`. |
| `ConfigFileAccessorIsolationCollection` | `[Collection(ConfigFileAccessorIsolationCollection.Name)]` for any test touching `ConfigFileAccessor` or `StaticData.DataFolder` (parallelization disabled). |
| `TestLogging/TestLogger.Create(out CollectingSink sink)` | Verbose Serilog logger; assert with `sink.Contains(level, fragment)` or `sink.AtLevel(level)`. Inject through the class's optional `ILogger` constructor parameter. |
| `FakeDisconnectedException` | Tmds.DBus disconnection stand-in for the Sentry filter tests. |

## Conventions

- **View models** are tested without Avalonia: build them with fakes and lambdas (`new SettingsViewModel(fakeRepo, () => applyCount++, c => applied = c)`).
- **Platform-specific tests** skip with `Assert.Skip`, `Assert.SkipUnless(OperatingSystem.IsLinux(), "...")` or `Assert.SkipWhen`; never return early.
- **Native integration tests** carry `[Trait("Category", "Integration")]`. X11 tests need `DISPLAY`. Capture tests draw only off-screen override-redirect windows and skip under rootless Xwayland; the keyboard layout test only reads the server keymap and runs there too.
- A test documenting a confirmed, unfixed bug may be skipped with a `Known bug:` reason; remove the skip with the fix.
- Sentry-only tests (`AppExceptionTests.cs`, `Diagnostics/SentryBreadcrumbSinkTests.cs`) are excluded from the project when `EnableSentryTelemetry` is not `true`.

## Folder mapping

| Test folder | Production area |
| --- | --- |
| `Data/` | `WindowSwitcher.Lib/Data` (config accessor) |
| `Models/` | `WindowSwitcher.Lib/Models` |
| `Platform/` (+ `Input/`, `Keybinds/`, `X11/`) | `WindowSwitcher.Lib/Data/Platform` |
| `Services/` | update services, preview provider factory, keyboard startup status |
| `Windows/` | `WindowSwitcher/ViewModels` and `WindowSwitcher/Windows/Services` |
| `Hosting/`, `Diagnostics/` | same folders in `WindowSwitcher` |
| root | telemetry (`AppExceptionTests`, `NoOpAppTelemetryTests`) and shared helpers |

Each feature page lists its own tests: [window discovery](../features/window-discovery-and-filters.md#tests), [preview capture](../features/preview-capture.md#tests), [floating previews](../features/floating-previews.md#tests), [global keybinds](../features/global-keybinds.md#tests), [settings and UI](../features/settings-and-ui.md#tests), [diagnostics and updates](../features/diagnostics-and-updates.md#tests).

## Coverage

Coverage is collected by `Microsoft.Testing.Extensions.CodeCoverage` (`--coverage --coverage-output-format cobertura --coverage-settings coverage.runsettings`), which writes `artifacts/coverage/raw/coverage.cobertura.xml`; ReportGenerator turns it into the report. `coverage.runsettings` includes `WindowSwitcher.dll` and `WindowSwitcher.Lib.dll` and excludes P/Invoke declaration files (`Data/Platform/Interop/*`, `X11Native.cs`, `X11KeyboardNative.cs`, `LinuxNative.cs`, `LibPipeWireNative.cs`, `WindowSwitcherPipeWireNative.cs`), `*.axaml` and `*.axaml.cs`, `Program.cs`, `Hosting/AppServiceProvider.cs`, `SentrySdkAdapter.cs`, and generated code. Logic placed in code-behind is therefore not measured: keep it in view models or services.
