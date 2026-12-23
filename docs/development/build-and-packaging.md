# Build and packaging

User-facing build instructions are in the README sections "Build from source" and "Packaging". This page explains what the project files do.

## Shared properties: `Directory.Build.props`

| Property | Default | Effect |
| --- | --- | --- |
| `WindowSwitcherVersion` | current version | Single source of `Version`, `PackageVersion`, `InformationalVersion`. Only the maintainer changes it. |
| `EnableSentryTelemetry` | `true` | Defines `SENTRY_TELEMETRY` (see [Logging and telemetry](../architecture/logging-and-telemetry.md#compile-time-switch)). |
| `TelemetryDistributionChannel` | `source` | Assembly metadata; `windows_store` selects the Store update service. |
| `TelemetryPackageKind` | `unpackaged` | Assembly metadata, telemetry tag. |

## `src/WindowSwitcher/WindowSwitcher.csproj`

`WinExe`, `net10.0`, nullable, unsafe blocks, `app.manifest`, compiled bindings by default, **no implicit usings**. Packages: Avalonia 12 (Desktop, X11, Fluent, ColorPicker, Inter), CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Serilog (+ Async and File sinks), Sentry (only with telemetry), NSIS (Windows hosts). Target `ExcludePipeWireNativeFromNonLinuxPublish` removes `libwindowswitcher-pipewire.so` from non-Linux publish output.

`src/WindowSwitcher/.editorconfig` sets `avalonia_xaml_diagnostic.AVLN3001.severity = none`: `FloatingWindow` and `SettingsWindow` are only created from code with their dependencies, so they have no public parameterless constructor and cannot be loaded by the XAML runtime loader or the previewer. The Avalonia XAML compiler applies this key to the whole project, not per file.

## `src/WindowSwitcher.Lib/WindowSwitcher.Lib.csproj`

`net10.0`, implicit usings, nullable, unsafe blocks. Packages: Avalonia, Newtonsoft.Json, Serilog, Tmds.DBus.

On a Linux host with an empty or `linux-*` runtime identifier (`PipeWireNativeEnabled`), the incremental target `BuildPipeWireNative` compiles `Data/Platform/WindowAccess/PreviewFrames/Pipewire/Native/window_switcher_pipewire.c`:

```text
cc -std=c17 -O2 -fPIC -fvisibility=hidden -Wall -Wextra -Werror -shared \
   $(pkg-config --cflags libpipewire-0.3) window_switcher_pipewire.c \
   -o obj/<Configuration>/net10.0/linux-x64/native/libwindowswitcher-pipewire.so \
   $(pkg-config --libs libpipewire-0.3) -pthread
```

The library is copied to the output and publish folders. `ValidateLinuxRuntimeIdentifier` rejects any Linux RID other than `linux-x64`. Building on Linux therefore needs a C17 compiler, `pkg-config`, and the PipeWire development headers; warnings fail the build.

## Packaging project: `build/`

`build/_build.csproj` is a plain console app started by `build/build.sh` / `build/build.cmd` (`dotnet run --project build/_build.csproj -- --root <repo>`).

| File | Role |
| --- | --- |
| `Build.cs` | Target graph and execution (each target runs once, dependencies first, host-incompatible targets skipped). |
| `BuildTarget.cs` | `BuildTarget(Name, Description, Host, DependsOn, Execute)`. |
| `BuildOptions.cs` | Command-line options (`--target`, `--configuration`, `--version`, `--self-contained`, `--enable-sentry-telemetry`, `--distribution-channel`, `--package-kind`, runtimes, output folders, tool paths). |
| `BuildFailedException.cs` | Fails the build with a message. |
| `assets/installer/WindowSwitcher.nsi` | NSIS installer script. |
| `assets/packaging/linux/` | `AppRun`, `io.github.SebastienDuruz.WindowSwitcher.desktop`, `io.github.SebastienDuruz.WindowSwitcher.appdata.xml` (AppStream metadata). Both files carry the AppStream component id because appimagetool only finds the metadata at `usr/share/metainfo/<desktop file name>.appdata.xml`; when `appstreamcli` is installed, appimagetool also validates it. |
| `assets/packaging/linux/nfpm.yaml` | nFPM configuration of the `.deb`, `.rpm` and pacman packages: metadata and per-format dependencies. |

Target chain: `ValidateParameters` → `Restore` → `Compile` → `PublishWindows` → `Installer`; `PublishLinux` (Linux host, checks the ELF binary and the `.so`) → `AppImage` (gives every user read access to the AppDir and execute access to its directories and executable files, like `chmod -R a+rX`, then runs appimagetool with zsync update information `gh-releases-zsync|SebastienDuruz|Window-Switcher|latest|WindowSwitcher-*-x86_64.AppImage.zsync`). `PublishLinux` → `LinuxPackageRoot` → `Deb`, `Rpm`, `Pacman` (grouped by `LinuxPackages`). `Artifacts` (default) builds everything the host supports. `PublishWindows` asserts the PipeWire `.so` is absent. Outputs go to `build/artifacts/{publish,installer,appimage,packages,tools}`.

## Linux packages

`LinuxPackageRoot` stages one file tree in `build/artifacts/packages/root`, and nFPM copies it as is into the three packages:

| Path | Content |
| --- | --- |
| `/usr/lib/windowswitcher/` | Self-contained publish output. |
| `/usr/bin/WindowSwitcher` | Relative symbolic link to the executable. |
| `/usr/share/{applications,icons,licenses,metainfo}/` | Desktop file (the AppImage's `Exec=AppRun` becomes `Exec=WindowSwitcher`), icon, license, AppStream metadata. |

nFPM is pinned by `NfpmVersion` and `NfpmArchiveSha256` in `Build.cs`; update both together. The packages have no install scripts and are not signed.

Dependencies are declared by hand in `nfpm.yaml`: add an entry for each format when the application loads a new system library. Debian's ICU package name carries its version (`libicu76`), so the list of alternatives needs the new name whenever Debian or Ubuntu updates ICU. The PipeWire library is linked against the glibc of the build machine: build release packages on a distribution at least as old as the oldest one to support.

Keep the installer and AppImage filenames in sync with `GitHubAppUpdateService.SelectAsset`. The integrated updater uses GitHub's SHA-256 asset digest and downloads the complete artifact. The AppImage's `.zsync` remains available for external AppImageUpdate tools. NSIS supports `/S /UPDATEPID=<pid>` for updates launched by the app. The installer waits for that process, checks the registered install directory, and relaunches after a successful update.

## Formatting and tools

`dotnet-tools.json` pins CSharpier (`make format`, `make format-check`) and ReportGenerator (coverage). `.csharpierrc.json` and `.csharpierignore` configure the formatter.

`make update-packages` moves every NuGet package and local tool to its latest stable version, majors included: `dotnet package update` on each project of `PACKAGE_PROJECTS` (the command handles one project at a time and exits with code 2 when nothing changed), then `dotnet tool update --all --local`. It runs with `EnableSentryTelemetry=true` in the environment so the conditional Sentry reference is updated too; NSIS, referenced only on Windows hosts, is only updated from Windows. Review major updates before committing them, then build and run the tests.

## Changing the build

- New package: add it to the right project (and add a new project to `PACKAGE_PROJECTS` in the `Makefile`); keep Lib free of UI-only packages beyond Avalonia types it already uses.
- New native code: follow the `BuildPipeWireNative` pattern (Inputs/Outputs for incremental builds, Linux-only condition, exclusion from Windows publish).
- New packaging option: `BuildOptions.cs`, `Build.cs`, the README "Packaging" section, and the `Makefile` when a shortcut is useful.
