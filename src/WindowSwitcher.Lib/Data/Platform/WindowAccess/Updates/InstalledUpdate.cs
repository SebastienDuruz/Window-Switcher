using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Serilog;

namespace WindowSwitcher.Lib.Data.Platform.WindowAccess.Updates;

internal sealed record InstalledUpdate(
    string StagingDirectory,
    string StagingExtension,
    Action<string> Start
)
{
    private static readonly ILogger Logger = Log.ForContext<InstalledUpdate>();

    public string CreateStagingPath() =>
        Path.Combine(
            StagingDirectory,
            $".windowswitcher-update-{Guid.NewGuid():N}{StagingExtension}"
        );

    public static InstalledUpdate? Detect()
    {
        try
        {
            if (OperatingSystem.IsLinux())
                return DetectAppImage();

            if (OperatingSystem.IsWindows())
                return DetectWindowsInstaller();
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or System.Security.SecurityException
            )
        {
            Logger.Warning(ex, "Installed update target could not be located");
        }

        return null;
    }

    [SupportedOSPlatform("linux")]
    private static InstalledUpdate? DetectAppImage()
    {
        string? appImage = Environment.GetEnvironmentVariable("APPIMAGE");
        if (string.IsNullOrWhiteSpace(appImage) || !Path.IsPathFullyQualified(appImage))
            return null;

        var image = new FileInfo(appImage);
        if (!image.Exists)
            return null;

        string target = image.ResolveLinkTarget(returnFinalTarget: true)?.FullName
            ?? image.FullName;
        string directory = Path.GetDirectoryName(target)
            ?? throw new InvalidOperationException("The AppImage has no parent directory.");
        return new InstalledUpdate(directory, ".AppImage", stagedFile =>
            StartAppImage(stagedFile, target, directory)
        );
    }

    [SupportedOSPlatform("linux")]
    private static void StartAppImage(string stagedFile, string target, string directory)
    {
        const UnixFileMode permissions =
            UnixFileMode.UserRead
            | UnixFileMode.UserWrite
            | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead
            | UnixFileMode.GroupWrite
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead
            | UnixFileMode.OtherWrite
            | UnixFileMode.OtherExecute;

        File.SetUnixFileMode(
            stagedFile,
            (File.GetUnixFileMode(target) & permissions) | UnixFileMode.UserExecute
        );

        // Wait for the application's mutex and resources to be released before replacing or relaunching it.
        // The new file is in the same directory, so mv replaces the original with a single rename.
        const string command = """
            remaining=120
            while kill -0 "$1" 2>/dev/null; do
                if [ "$remaining" -eq 0 ]; then
                    rm -f -- "$2"
                    echo "Window Switcher update timed out waiting for the application to exit." >&2
                    exit 1
                fi
                sleep 1
                remaining=$((remaining - 1))
            done
            if ! mv -fT -- "$2" "$3"; then
                rm -f -- "$2"
                echo "Window Switcher update could not replace the AppImage. Restarting the previous version." >&2
            fi
            exec "$3"
            """;
        var startInfo = new ProcessStartInfo("/bin/sh") { WorkingDirectory = directory };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(command);
        startInfo.ArgumentList.Add("windowswitcher-update");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(stagedFile);
        startInfo.ArgumentList.Add(target);

        foreach (string variable in new[] { "APPIMAGE", "APPDIR", "ARGV0", "OWD" })
            startInfo.Environment.Remove(variable);

        StartProcess(startInfo);
    }

    [SupportedOSPlatform("windows")]
    private static InstalledUpdate? DetectWindowsInstaller()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
            @"Software\Window Switcher\Window Switcher"
        );
        if (
            key?.GetValue("InstallDir") is not string directory
            || !Path.IsPathFullyQualified(directory)
        )
            return null;

        if (
            !string.Equals(
                Path.Combine(Path.GetFullPath(directory), "WindowSwitcher.exe"),
                Environment.ProcessPath,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return null;
        }

        return new InstalledUpdate(Path.GetTempPath(), ".exe", StartWindowsInstaller);
    }

    private static void StartWindowsInstaller(string stagedFile)
    {
        var startInfo = new ProcessStartInfo(stagedFile);
        startInfo.ArgumentList.Add("/S");
        startInfo.ArgumentList.Add(
            $"/UPDATEPID={Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}"
        );
        StartProcess(startInfo);
    }

    private static void StartProcess(ProcessStartInfo startInfo)
    {
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(
                "The operating system did not start the updater."
            );
    }
}
