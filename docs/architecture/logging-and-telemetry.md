# Logging and telemetry

The normative rules (levels, privacy, Sentry free tier) are in [`AGENTS.md`](../../AGENTS.md#logging). This page explains how they are implemented.

## Serilog

Configured once in `src/WindowSwitcher/Hosting/AppLogging.cs`, called in `Program.Main` right after the single-instance check, before any service is resolved.

| Aspect | Value |
| --- | --- |
| Minimum level | `Debug` in `DEBUG` builds, `Information` otherwise |
| Sink | `WriteTo.Async(File(...))`, buffer 10 000, `blockWhenFull: false` (lines are dropped rather than blocking the UI) |
| File | `{StaticData.LogFolder}/window-switcher-<yyyyMMdd>.log`, daily roll, 10 MiB roll, 7 files retained |
| Template | `{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] ({SourceContext}) {Message:lj}{NewLine}{Exception}` |
| Global filter | `RepeatedLogEventFilter` (`src/WindowSwitcher.Lib/Data/Diagnostics/Logging/`): drops an event identical in level, rendered message and exception type within 30 s; tracks 64 signatures |
| Header | version, OS/arch, session type, build/distribution channel, package kind (`AppRuntimeInfo`) |
| Sentry breadcrumbs | `SentryBreadcrumbSink` at `Information`+, only in Sentry builds |

Conventions:

- Classes take `Serilog.ILogger` through an optional constructor parameter when tests build them; `Log.ForContext<T>()` is the default at composition points and in static native helpers.
- Message templates are constant strings with named properties; pass the exception as the first argument.
- Never log window titles, keystrokes, key combinations, keybind target ids (they embed titles), credentials, or DSNs. Window ids, process ids and device paths are allowed.
- Hot paths need no throttling: the global filter does it.

Tests capture logs with `src/WindowSwitcher.Tests/TestLogging/TestLogger.Create(out CollectingSink sink)`.

## Sentry

### Compile-time switch

`EnableSentryTelemetry` (default `true`, in `Directory.Build.props`) defines the `SENTRY_TELEMETRY` constant. When `false`:

- the `Sentry` package and `SentryAppTelemetry.cs`, `SentrySdkAdapter.cs`, `SentryBreadcrumbSink.cs` are removed from `src/WindowSwitcher/WindowSwitcher.csproj`;
- `AppExceptionTests.cs` and `Diagnostics/SentryBreadcrumbSinkTests.cs` are removed from the test project;
- DI registers `NoOpAppTelemetry`.

`make` targets default to `SENTRY_TELEMETRY=false`; plain `dotnet build` includes Sentry. Code using Sentry types must sit in those three files or under `#if SENTRY_TELEMETRY`. Build both variants when touching telemetry.

### Classes (`src/WindowSwitcher/Diagnostics/`)

| Type | Role |
| --- | --- |
| `IAppTelemetry` | `Initialize`, `RecordAppStartedAsync(previewMode)`, `CaptureUnhandledException(ex, source)`, `CaptureHandledException(ex, source, tags)`, `ShutdownAsync` |
| `SentryAppTelemetry` | Sentry implementation; `TelemetrySchemaVersion = "2"` |
| `NoOpAppTelemetry` | Validates arguments only |
| `ISentrySdkAdapter` / `SentrySdkAdapter` | Thin wrapper over the static `SentrySdk` (mockable) |
| `ITelemetrySettingsProvider` / `ConfigFileTelemetrySettingsProvider` | DSN and installation id from `config.json`, with fallbacks |
| `SentryBreadcrumbSink` | Serilog sink: breadcrumb with **message template text only**, source context, level, exception type |
| `AppRuntimeInfo` | Version, OS, arch, session, channel tags |
| `AppTelemetrySanitizer` | Wraps non-`Exception` payloads; normalizes preview mode to `pipewire`, `screenshots`, `dwm`, `other`, `unknown` |
| `AppTelemetryEvents` | Metric names (`window_switcher.app_started`) |

`SentryAppTelemetry.Initialize` options: `SendDefaultPii = false`; SDK's own unhandled-exception, unobserved-task, process-exit and metrics integrations disabled (the app handles them); metrics need no opt-in since Sentry 7 (`EnableMetrics` was removed); `BeforeSend` drops events whose exceptions are all `OperationCanceledException` or Tmds.DBus disconnections. Base scope: `User.Id` = installation id, tags `telemetry_schema_version`, `os`, `os_arch`, `session_type`, `app_version`, `build_channel`, `distribution_channel`, `package_kind`. Initialization failure only logs a warning.

### What is sent

- Unhandled exceptions, from the three handlers installed in `App` (`dispatcher_unhandled`, `appdomain_unhandled`, `task_unobserved`), tagged `capture_source`.
- One handled event: `config_load_failure` (see [Configuration](configuration.md#persistence-behavior)). Do not add others: handled errors are logged only.
- One counter per session: `window_switcher.app_started` with `preview_mode`.

The user-facing description is in the README section "Privacy and error reporting"; keep it in sync when this changes.

## Tests

`Diagnostics/RepeatedLogEventFilterTests.cs`, `Diagnostics/LogFolderResolutionTests.cs`, `Diagnostics/SentryBreadcrumbSinkTests.cs` and `AppExceptionTests.cs` (Sentry builds), `NoOpAppTelemetryTests.cs`.
