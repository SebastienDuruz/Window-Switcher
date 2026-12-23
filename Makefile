SOLUTION := Window-Switcher.slnx
APP_PROJECT := src/WindowSwitcher/WindowSwitcher.csproj
TEST_PROJECT := src/WindowSwitcher.Tests/WindowSwitcher.Tests.csproj
COVERAGE_DIR := artifacts/coverage
SENTRY_TELEMETRY ?= false
TELEMETRY_DISTRIBUTION_CHANNEL ?= source
TELEMETRY_PACKAGE_KIND ?= unpackaged
MSBUILD_SENTRY_PROPERTY := -p:EnableSentryTelemetry=$(SENTRY_TELEMETRY) -p:TelemetryDistributionChannel=$(TELEMETRY_DISTRIBUTION_CHANNEL) -p:TelemetryPackageKind=$(TELEMETRY_PACKAGE_KIND)
BUILD_SENTRY_ARGUMENT := --enable-sentry-telemetry $(SENTRY_TELEMETRY)
BUILD_TELEMETRY_ARGUMENTS := $(BUILD_SENTRY_ARGUMENT) --distribution-channel $(TELEMETRY_DISTRIBUTION_CHANNEL) --package-kind $(TELEMETRY_PACKAGE_KIND)
BUILD_SCRIPT := ./build/build.sh
PACKAGE_PROJECTS := src/WindowSwitcher.Lib/WindowSwitcher.Lib.csproj $(APP_PROJECT) $(TEST_PROJECT)

.PHONY: help restore build run test test-no-build coverage clean format format-check update-packages artifacts appimage deb rpm pacman linux-packages installer mockup-svg

help:
	@echo "Window Switcher development commands"
	@echo ""
	@echo "  make restore       Restore NuGet packages and local .NET tools"
	@echo "  make build         Build the solution"
	@echo "  make run           Run the desktop app"
	@echo "  make test          Run the test project"
	@echo "  make test-no-build Run tests without rebuilding"
	@echo "  make coverage      Run tests with coverage (report in $(COVERAGE_DIR))"
	@echo "  make clean         Clean the solution"
	@echo "  make format        Format source with CSharpier"
	@echo "  make format-check  Check source formatting with CSharpier"
	@echo "  make update-packages Update every NuGet package and local .NET tool to its latest stable version"
	@echo "  make mockup-svg    Regenerate the README images from docs/mock-up"
	@echo "  make appimage      Build the Linux AppImage with the packaging build"
	@echo "  make deb           Build the Debian/Ubuntu .deb package"
	@echo "  make rpm           Build the Fedora .rpm package"
	@echo "  make pacman        Build the Arch Linux pacman package"
	@echo "  make linux-packages Build the .deb, .rpm and pacman packages"
	@echo "  make installer     Build the Windows installer (requires makensis)"
	@echo "  make artifacts     Build every artifact the current host supports"
	@echo ""
	@echo "Set SENTRY_TELEMETRY=true to compile with Sentry (off by default)."
	@echo "Set TELEMETRY_DISTRIBUTION_CHANNEL and TELEMETRY_PACKAGE_KIND to label packaged builds."

restore:
	dotnet restore $(SOLUTION) $(MSBUILD_SENTRY_PROPERTY)
	dotnet tool restore

build:
	dotnet build $(SOLUTION) $(MSBUILD_SENTRY_PROPERTY)

run:
	dotnet run --project $(APP_PROJECT) $(MSBUILD_SENTRY_PROPERTY)

test:
	dotnet test --project $(TEST_PROJECT) $(MSBUILD_SENTRY_PROPERTY)

test-no-build:
	dotnet test --project $(TEST_PROJECT) --no-build

coverage:
	dotnet tool restore
	rm -rf $(COVERAGE_DIR)
	dotnet test --project $(TEST_PROJECT) $(MSBUILD_SENTRY_PROPERTY) --results-directory $(COVERAGE_DIR)/raw --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml --coverage-settings coverage.runsettings
	dotnet reportgenerator -reports:"$(COVERAGE_DIR)/raw/**/*.cobertura.xml" -targetdir:$(COVERAGE_DIR)/report -reporttypes:"Html;TextSummary;Cobertura"
	@cat $(COVERAGE_DIR)/report/Summary.txt

clean:
	dotnet clean $(SOLUTION)

format:
	dotnet tool restore
	dotnet csharpier format .

format-check:
	dotnet tool restore
	dotnet csharpier check .

# dotnet package update handles one project at a time. MSBuild reads environment variables as
# properties: EnableSentryTelemetry=true keeps the conditional Sentry reference in the update,
# whatever the default in Directory.Build.props. Exit code 2 means "all packages are up to date". NSIS is
# only referenced on Windows hosts, so it is only updated there.
update-packages:
	@for project in $(PACKAGE_PROJECTS); do \
		echo "Updating $$project"; \
		EnableSentryTelemetry=true dotnet package update --project "$$project"; \
		status=$$?; \
		if [ $$status -ne 0 ] && [ $$status -ne 2 ]; then exit $$status; fi; \
	done
	dotnet tool update --all --local

mockup-svg:
	python3 scripts/export-mockup-svg.py

appimage:
	$(BUILD_SCRIPT) --target AppImage $(BUILD_TELEMETRY_ARGUMENTS)

deb:
	$(BUILD_SCRIPT) --target Deb $(BUILD_TELEMETRY_ARGUMENTS)

rpm:
	$(BUILD_SCRIPT) --target Rpm $(BUILD_TELEMETRY_ARGUMENTS)

pacman:
	$(BUILD_SCRIPT) --target Pacman $(BUILD_TELEMETRY_ARGUMENTS)

linux-packages:
	$(BUILD_SCRIPT) --target LinuxPackages $(BUILD_TELEMETRY_ARGUMENTS)

installer:
	$(BUILD_SCRIPT) --target Installer $(BUILD_TELEMETRY_ARGUMENTS)

artifacts:
	$(BUILD_SCRIPT) --target Artifacts $(BUILD_TELEMETRY_ARGUMENTS)
