using System.Buffers;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using Serilog;
using WindowSwitcher.Lib.Data.Platform.WindowAccess.Updates;
using WindowSwitcher.Lib.Data.Updates.Abstractions;
using WindowSwitcher.Lib.Models;

namespace WindowSwitcher.Lib.Data.Updates;

/// <summary>
/// Checks updates from the Window Switcher GitHub releases feed.
/// </summary>
public sealed class GitHubAppUpdateService : IAppUpdateService
{
    private const string ReleasesLatestEndpoint =
        "https://api.github.com/repos/SebastienDuruz/Window-Switcher/releases/latest";
    private const string ReleaseDownloadPath = "/SebastienDuruz/Window-Switcher/releases/download/";
    private const int MaxReleaseNotesLength = 1200;
    private static readonly ILogger Logger = Log.ForContext<GitHubAppUpdateService>();

    private readonly HttpClient _httpClient;
    private readonly IUpdateLinkLauncher _updateLinkLauncher;
    private readonly Func<InstalledUpdate?> _getInstalledUpdate;

    /// <summary>
    /// Creates a GitHub-based app update service.
    /// </summary>
    public GitHubAppUpdateService(HttpClient httpClient)
        : this(httpClient, new ProcessUpdateLinkLauncher(), InstalledUpdate.Detect) { }

    internal GitHubAppUpdateService(
        HttpClient httpClient,
        IUpdateLinkLauncher updateLinkLauncher,
        Func<InstalledUpdate?>? getInstalledUpdate = null
    )
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(updateLinkLauncher);

        _httpClient = httpClient;
        _updateLinkLauncher = updateLinkLauncher;
        _getInstalledUpdate = getInstalledUpdate ?? (() => null);
    }

    /// <inheritdoc />
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken cancellationToken = default
    )
    {
        if (!TryParseComparableVersion(currentVersion, out Version currentComparableVersion))
        {
            return new UpdateCheckResult
            {
                CurrentVersion = currentVersion,
                Message = "Current version format is invalid.",
            };
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesLatestEndpoint);
        request.Headers.UserAgent.Add(
            new ProductInfoHeaderValue("WindowSwitcher", NormalizeVersionLabel(currentVersion))
        );
        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json")
        );
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Release feed could not be reached");
            return new UpdateCheckResult
            {
                CurrentVersion = currentVersion,
                Message = $"Unable to reach release feed: {ex.Message}",
            };
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                Logger.Warning("Release feed returned HTTP {StatusCode}", (int)response.StatusCode);
                return new UpdateCheckResult
                {
                    CurrentVersion = currentVersion,
                    Message = $"Release feed returned HTTP {(int)response.StatusCode}.",
                };
            }

            string json = await response
                .Content.ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);

            JObject payload;
            try
            {
                payload = JObject.Parse(json);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Release feed payload is invalid");
                return new UpdateCheckResult
                {
                    CurrentVersion = currentVersion,
                    Message = $"Release feed payload is invalid: {ex.Message}",
                };
            }

            string latestRawVersion = payload.Value<string>("tag_name") ?? string.Empty;
            if (!TryParseComparableVersion(latestRawVersion, out Version latestComparableVersion))
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = currentVersion,
                    Message = "Latest release version format is invalid.",
                };
            }

            string normalizedCurrent = NormalizeVersionLabel(currentVersion);
            string normalizedLatest = NormalizeVersionLabel(latestRawVersion);
            if (latestComparableVersion <= currentComparableVersion)
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = normalizedCurrent,
                    LatestVersion = normalizedLatest,
                };
            }

            string? releasePageUrl = payload.Value<string>("html_url");
            string? releaseNotes = TrimReleaseNotes(payload.Value<string>("body"));
            JObject? asset = SelectAsset(payload["assets"] as JArray, latestRawVersion);
            string? assetUrl = asset?.Value<string>("browser_download_url");

            return new UpdateCheckResult
            {
                CurrentVersion = normalizedCurrent,
                LatestVersion = normalizedLatest,
                IsUpdateAvailable = true,
                ReleasePageUrl = releasePageUrl,
                ReleaseNotes = releaseNotes,
                AssetName = asset?.Value<string>("name"),
                AssetDigest = asset?.Value<string>("digest"),
                SupportsIntegratedUpdate =
                    assetUrl is not null && _getInstalledUpdate() is not null,
                AssetDownloadUrl = assetUrl,
                Message = string.IsNullOrWhiteSpace(assetUrl)
                    ? "Update found but no compatible direct asset was detected."
                    : null,
            };
        }
    }

    /// <inheritdoc />
    public async Task<UpdateLaunchResult> LaunchUpdateAsync(
        UpdateCheckResult updateCheckResult,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(updateCheckResult);
        cancellationToken.ThrowIfCancellationRequested();

        if (updateCheckResult.SupportsIntegratedUpdate)
        {
            InstalledUpdate? installation = _getInstalledUpdate();
            if (installation is null)
                return new UpdateLaunchResult
                {
                    Message = "The installation could not be located.",
                };

            return await DownloadAndInstallAsync(updateCheckResult, installation, cancellationToken)
                .ConfigureAwait(false);
        }

        // The Linux asset is the AppImage. An app that does not run from one may come from a .deb, .rpm or
        // pacman package, so the release page lets the user pick the matching format.
        bool preferReleasePage =
            OperatingSystem.IsLinux()
            && !string.IsNullOrWhiteSpace(updateCheckResult.ReleasePageUrl);
        string? launchTarget =
            !preferReleasePage && !string.IsNullOrWhiteSpace(updateCheckResult.AssetDownloadUrl)
                ? updateCheckResult.AssetDownloadUrl
                : updateCheckResult.ReleasePageUrl;
        if (string.IsNullOrWhiteSpace(launchTarget))
            return new UpdateLaunchResult { Message = "No update launch target is available." };

        bool launched = _updateLinkLauncher.TryLaunch(launchTarget, out string? launchError);
        return new UpdateLaunchResult
        {
            Launched = launched,
            LaunchTarget = launchTarget,
            Message = launched ? null : launchError ?? "Unable to start update target.",
        };
    }

    private async Task<UpdateLaunchResult> DownloadAndInstallAsync(
        UpdateCheckResult result,
        InstalledUpdate installation,
        CancellationToken cancellationToken
    )
    {
        const string digestPrefix = "sha256:";
        byte[] expectedHash = new byte[SHA256.HashSizeInBytes];
        if (
            result.AssetDigest is not { } digest
            || !digest.StartsWith(digestPrefix, StringComparison.Ordinal)
            || Convert.FromHexString(
                digest.AsSpan(digestPrefix.Length),
                expectedHash,
                out _,
                out int written
            ) != OperationStatus.Done
            || written != expectedHash.Length
        )
        {
            return new UpdateLaunchResult
            {
                Message = "GitHub did not provide a valid SHA-256 for this update.",
            };
        }

        if (
            !Uri.TryCreate(result.AssetDownloadUrl, UriKind.Absolute, out Uri? url)
            || url.Scheme != Uri.UriSchemeHttps
            || url.Host != "github.com"
            || !url.IsDefaultPort
            || url.UserInfo.Length != 0
            || !url.AbsolutePath.StartsWith(ReleaseDownloadPath, StringComparison.Ordinal)
            || url.Segments.Length != 7
            || Uri.UnescapeDataString(url.Segments[^1]) != result.AssetName
            || NormalizeVersionLabel(Uri.UnescapeDataString(url.Segments[^2].TrimEnd('/')))
                != result.LatestVersion
        )
        {
            return new UpdateLaunchResult
            {
                Message = "The download URL does not match the selected GitHub release.",
            };
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        CancellationToken downloadToken = timeout.Token;
        string stagedFile = installation.CreateStagingPath();
        bool handedOff = false;
        bool createdFile = false;
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, downloadToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            byte[] actualHash;
            await using (
                var file = new FileStream(
                    stagedFile,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true
                )
            )
            {
                createdFile = true;
                await response.Content.CopyToAsync(file, downloadToken).ConfigureAwait(false);
                file.Position = 0;
                actualHash = await SHA256.HashDataAsync(file, downloadToken).ConfigureAwait(false);
            }

            if (!actualHash.AsSpan().SequenceEqual(expectedHash))
            {
                Logger.Warning("Downloaded update failed SHA-256 verification");
                return new UpdateLaunchResult
                {
                    Message = "The downloaded update failed SHA-256 verification.",
                };
            }

            downloadToken.ThrowIfCancellationRequested();
            installation.Start(stagedFile);
            handedOff = true;
            return new UpdateLaunchResult { Launched = true, ShouldCloseApplication = true };
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            Logger.Warning(ex, "Update download timed out");
            return new UpdateLaunchResult { Message = "The update download timed out." };
        }
        catch (Exception ex)
            when (ex
                    is HttpRequestException
                        or IOException
                        or UnauthorizedAccessException
                        or System.ComponentModel.Win32Exception
                        or InvalidOperationException
            )
        {
            Logger.Warning(ex, "Verified release update could not be prepared or started");
            return new UpdateLaunchResult
            {
                Message =
                    "Could not download or start the update. Check your connection and installation permissions.",
            };
        }
        finally
        {
            if (createdFile && !handedOff)
            {
                try
                {
                    File.Delete(stagedFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Logger.Debug(ex, "Incomplete update download could not be removed");
                }
            }
        }
    }

    private static JObject? SelectAsset(JArray? assets, string releaseTag)
    {
        if (assets is null)
            return null;

        string version = releaseTag.Trim();
        if (version.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            version = version[1..];

        string? expectedName = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 when OperatingSystem.IsLinux() =>
                $"WindowSwitcher-{version}-x86_64.AppImage",
            Architecture.X64 when OperatingSystem.IsWindows() =>
                $"WindowSwitcher-setup-{version}-x86_64.exe",
            Architecture.Arm64 when OperatingSystem.IsWindows() =>
                $"WindowSwitcher-setup-{version}-arm64.exe",
            _ => null,
        };

        if (expectedName is null)
            return null;

        return assets
            .OfType<JObject>()
            .FirstOrDefault(asset =>
                asset.Value<string>("name") == expectedName
                && !string.IsNullOrWhiteSpace(asset.Value<string>("browser_download_url"))
            );
    }

    private static string? TrimReleaseNotes(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        string trimmed = value.Trim();
        if (trimmed.Length <= MaxReleaseNotesLength)
            return trimmed;

        return $"{trimmed[..MaxReleaseNotesLength]}...";
    }

    private static bool TryParseComparableVersion(string? rawVersion, out Version version)
    {
        version = new Version();
        if (string.IsNullOrWhiteSpace(rawVersion))
            return false;

        string normalized = NormalizeVersionLabel(rawVersion);
        if (!Version.TryParse(normalized, out Version? parsedVersion) || parsedVersion is null)
            return false;

        version = parsedVersion;
        return true;
    }

    internal static string NormalizeVersionLabel(string rawVersion)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
            return string.Empty;

        string normalized = rawVersion.Trim();
        if (normalized.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            normalized = normalized[1..];

        int separatorIndex = normalized.IndexOfAny(new[] { '-', '+' });
        if (separatorIndex > 0)
            normalized = normalized[..separatorIndex];

        return normalized;
    }
}

internal interface IUpdateLinkLauncher
{
    bool TryLaunch(string launchTarget, out string? errorMessage);
}

internal sealed class ProcessUpdateLinkLauncher : IUpdateLinkLauncher
{
    private static readonly ILogger Logger = Log.ForContext<ProcessUpdateLinkLauncher>();

    public bool TryLaunch(string launchTarget, out string? errorMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launchTarget);

        try
        {
            Process? process = Process.Start(
                new ProcessStartInfo { FileName = launchTarget, UseShellExecute = true }
            );
            if (process is null)
            {
                errorMessage = "The operating system did not start the update target.";
                return false;
            }

            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Update target could not be launched");
            errorMessage = ex.Message;
            return false;
        }
    }
}
