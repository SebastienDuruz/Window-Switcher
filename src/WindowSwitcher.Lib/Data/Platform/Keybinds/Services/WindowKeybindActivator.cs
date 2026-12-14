using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Utilities;
using WindowSwitcher.Lib.Data.Platform.WindowAccess.Accessors.Abstractions;
using WindowSwitcher.Lib.Models;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Services;

/// <summary>
/// Activates runtime windows from a configured target id.
/// </summary>
public sealed class WindowKeybindActivator : IWindowKeybindActivator
{
    // The window list refresh runs every 250 ms; an older snapshot means the refresh stopped and
    // a fresh enumeration is safer.
    private static readonly TimeSpan RecentWindowsMaxAge = TimeSpan.FromSeconds(1);

    private readonly object _syncRoot = new();

    // One activation at a time: two overlapping activations race on the OS foreground, and a
    // cycle step must start from the window the previous step activated. No wait handle is ever
    // created, so the semaphore holds no OS resource and is not disposed.
    private readonly SemaphoreSlim _activationGate = new(1, 1);
    private readonly WinAccessorBase _accessor;
    private readonly Func<
        IReadOnlyCollection<WindowConfig>,
        IReadOnlyList<WindowConfig>
    > _cycleCandidatesResolver;
    private readonly List<string> _cycleOrderWindowIds = [];
    private string _lastActivatedClientId = string.Empty;

    /// <inheritdoc />
    public event EventHandler<string>? WindowActivated;

    /// <summary>
    /// Creates an activator using the shared runtime window accessor.
    /// </summary>
    public WindowKeybindActivator(WinAccessorBase accessor)
        : this(accessor, ResolveSelectedCycleCandidates) { }

    internal WindowKeybindActivator(
        WinAccessorBase accessor,
        Func<IReadOnlyCollection<WindowConfig>, IReadOnlyList<WindowConfig>> cycleCandidatesResolver
    )
    {
        ArgumentNullException.ThrowIfNull(accessor);
        ArgumentNullException.ThrowIfNull(cycleCandidatesResolver);

        _accessor = accessor;
        _cycleCandidatesResolver = cycleCandidatesResolver;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Activations run one at a time. The Windows runtime queues shortcuts in delivery order.
    /// </remarks>
    public async Task<bool> TryActivateTargetAsync(
        string targetId,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(targetId))
            return false;

        await _activationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await TryActivateTargetCoreAsync(targetId, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _activationGate.Release();
        }
    }

    private async Task<bool> TryActivateTargetCoreAsync(
        string targetId,
        CancellationToken cancellationToken
    )
    {
        string normalizedTargetId = targetId.Trim().ToLowerInvariant();
        if (
            string.Equals(
                normalizedTargetId,
                KeybindBuiltInTargets.NextClientTargetId,
                StringComparison.Ordinal
            )
        )
            return await TryActivateRelativeClientAsync(step: 1, cancellationToken)
                .ConfigureAwait(false);

        if (
            string.Equals(
                normalizedTargetId,
                KeybindBuiltInTargets.PreviousClientTargetId,
                StringComparison.Ordinal
            )
        )
            return await TryActivateRelativeClientAsync(step: -1, cancellationToken)
                .ConfigureAwait(false);

        if (
            string.Equals(
                normalizedTargetId,
                KeybindBuiltInTargets.FocusActiveClientTargetId,
                StringComparison.Ordinal
            )
        )
            return await TryFocusActiveClientAsync(cancellationToken).ConfigureAwait(false);

        WindowConfig? matchingWindow = await FindWindowAsync(
                window =>
                    string.Equals(
                        WindowTargetKeyFactory.Create(window),
                        normalizedTargetId,
                        StringComparison.Ordinal
                    ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (matchingWindow is null)
            return false;

        if (
            !await _accessor
                .TryActivateWindowFromKeybindAsync(matchingWindow.WindowId, cancellationToken)
                .ConfigureAwait(false)
        )
            return false;
        lock (_syncRoot)
        {
            _lastActivatedClientId = matchingWindow.WindowId;
        }

        WindowActivated?.Invoke(this, matchingWindow.WindowId);
        return true;
    }

    /// <inheritdoc />
    public void NotifyWindowActivated(string windowId)
    {
        if (string.IsNullOrWhiteSpace(windowId))
            return;

        lock (_syncRoot)
        {
            _lastActivatedClientId = windowId;
        }
    }

    private async Task<bool> TryActivateRelativeClientAsync(
        int step,
        CancellationToken cancellationToken
    )
    {
        if (step is not (1 or -1))
            throw new ArgumentOutOfRangeException(nameof(step));

        IReadOnlyList<WindowConfig> candidates = await GetCycleCandidatesAsync(cancellationToken)
            .ConfigureAwait(false);
        if (candidates.Count == 0)
            return false;

        string? activeWindowId = await _accessor
            .TryGetActiveWindowIdAsync(cancellationToken)
            .ConfigureAwait(false);

        WindowConfig target;
        lock (_syncRoot)
        {
            IReadOnlyList<WindowConfig> orderedCandidates = StabilizeCycleOrder(candidates);

            // The client that really has the keyboard wins over the last one activated here: the
            // user may have switched clients with the mouse or Alt+Tab since.
            int currentIndex = FindIndexByWindowId(orderedCandidates, activeWindowId);
            if (currentIndex < 0)
                currentIndex = FindIndexByWindowId(orderedCandidates, _lastActivatedClientId);

            int nextIndex;
            if (currentIndex < 0)
                nextIndex = step > 0 ? 0 : orderedCandidates.Count - 1;
            else
                nextIndex =
                    step > 0
                        ? (currentIndex + 1) % orderedCandidates.Count
                        : (currentIndex - 1 + orderedCandidates.Count) % orderedCandidates.Count;

            target = orderedCandidates[nextIndex];
        }

        if (
            !await _accessor
                .TryActivateWindowFromKeybindAsync(target.WindowId, cancellationToken)
                .ConfigureAwait(false)
        )
            return false;
        lock (_syncRoot)
        {
            _lastActivatedClientId = target.WindowId;
        }
        WindowActivated?.Invoke(this, target.WindowId);
        return true;
    }

    private async Task<bool> TryFocusActiveClientAsync(CancellationToken cancellationToken)
    {
        string activeWindowId;
        lock (_syncRoot)
        {
            activeWindowId = _lastActivatedClientId;
        }

        if (string.IsNullOrWhiteSpace(activeWindowId))
            return false;

        WindowConfig? matchingWindow = await FindWindowAsync(
                window => string.Equals(window.WindowId, activeWindowId, StringComparison.Ordinal),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (matchingWindow is null)
            return false;

        if (
            !await _accessor
                .TryActivateWindowFromKeybindAsync(matchingWindow.WindowId, cancellationToken)
                .ConfigureAwait(false)
        )
            return false;
        lock (_syncRoot)
        {
            _lastActivatedClientId = matchingWindow.WindowId;
        }

        WindowActivated?.Invoke(this, matchingWindow.WindowId);
        return true;
    }

    private IReadOnlyList<WindowConfig> StabilizeCycleOrder(IReadOnlyList<WindowConfig> candidates)
    {
        var windowsById = new Dictionary<string, WindowConfig>(StringComparer.Ordinal);
        foreach (WindowConfig candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate.WindowId))
                continue;

            windowsById[candidate.WindowId] = candidate;
        }

        var ordered = new List<WindowConfig>(capacity: windowsById.Count);
        foreach (string windowId in _cycleOrderWindowIds)
        {
            if (!windowsById.Remove(windowId, out WindowConfig? candidate))
                continue;

            ordered.Add(candidate);
        }

        foreach (WindowConfig candidate in candidates)
        {
            if (!windowsById.Remove(candidate.WindowId, out WindowConfig? remaining))
                continue;

            ordered.Add(remaining);
        }

        _cycleOrderWindowIds.Clear();
        _cycleOrderWindowIds.AddRange(ordered.Select(window => window.WindowId));
        return ordered;
    }

    /// <summary>
    /// Looks for a window in the recent snapshot first, then in a fresh enumeration: a window
    /// opened or renamed since the last refresh is not in the snapshot yet.
    /// </summary>
    private async Task<WindowConfig?> FindWindowAsync(
        Func<WindowConfig, bool> predicate,
        CancellationToken cancellationToken
    )
    {
        if (
            _accessor.TryGetRecentWindows(
                RecentWindowsMaxAge,
                out IReadOnlyCollection<WindowConfig> recentWindows
            )
        )
        {
            WindowConfig? recentMatch = recentWindows.FirstOrDefault(predicate);
            if (recentMatch is not null)
                return recentMatch;
        }

        IReadOnlyCollection<WindowConfig> windows = await _accessor
            .GetWindowsAsync(cancellationToken)
            .ConfigureAwait(false);
        return windows.FirstOrDefault(predicate);
    }

    private async Task<IReadOnlyList<WindowConfig>> GetCycleCandidatesAsync(
        CancellationToken cancellationToken
    )
    {
        if (
            _accessor.TryGetRecentWindows(
                RecentWindowsMaxAge,
                out IReadOnlyCollection<WindowConfig> recentWindows
            )
        )
        {
            IReadOnlyList<WindowConfig> recentCandidates = _cycleCandidatesResolver(recentWindows);
            if (recentCandidates.Count > 0)
                return recentCandidates;
        }

        IReadOnlyCollection<WindowConfig> windows = await _accessor
            .GetWindowsAsync(cancellationToken)
            .ConfigureAwait(false);
        return _cycleCandidatesResolver(windows);
    }

    private static int FindIndexByWindowId(IReadOnlyList<WindowConfig> windows, string? windowId)
    {
        if (string.IsNullOrWhiteSpace(windowId))
            return -1;

        for (int i = 0; i < windows.Count; i++)
        {
            if (string.Equals(windows[i].WindowId, windowId, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    private static IReadOnlyList<WindowConfig> ResolveSelectedCycleCandidates(
        IReadOnlyCollection<WindowConfig> windows
    )
    {
        ArgumentNullException.ThrowIfNull(windows);

        SelectionSnapshot snapshot = ConfigFileAccessor
            .GetInstance()
            .ReadConfig(config => new SelectionSnapshot(
                config.BlacklistPrefixes.ToHashSet(StringComparer.OrdinalIgnoreCase),
                config
                    .WhitelistPrefixes.Where(prefix => !string.IsNullOrWhiteSpace(prefix))
                    .ToArray()
            ));

        var selected = new List<WindowConfig>(capacity: windows.Count);
        foreach (WindowConfig window in windows)
        {
            if (string.IsNullOrWhiteSpace(window.WindowId))
                continue;

            if (snapshot.Blacklist.Contains(window.WindowTitle))
                continue;

            bool matchesWhitelist = snapshot.Whitelist.Any(prefix =>
                window.WindowTitle.Contains(prefix, StringComparison.OrdinalIgnoreCase)
            );
            if (!matchesWhitelist)
                continue;

            selected.Add(window);
        }

        return selected;
    }

    private sealed record SelectionSnapshot(HashSet<string> Blacklist, string[] Whitelist);
}
