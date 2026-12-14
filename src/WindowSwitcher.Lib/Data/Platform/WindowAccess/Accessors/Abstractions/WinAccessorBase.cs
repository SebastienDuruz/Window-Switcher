using WindowSwitcher.Lib.Models;

namespace WindowSwitcher.Lib.Data.Platform.WindowAccess.Accessors.Abstractions;

/// <summary>
/// Provides asynchronous access to the operating system's top-level windows.
/// </summary>
public abstract class WinAccessorBase : IDisposable
{
    private readonly TimeProvider _timeProvider;
    private RecentWindows? _recentWindows;

    /// <summary>
    /// Creates an accessor that dates its recent snapshot with the system clock.
    /// </summary>
    protected WinAccessorBase()
        : this(TimeProvider.System) { }

    /// <summary>
    /// Creates an accessor that dates its recent snapshot with <paramref name="timeProvider"/>.
    /// </summary>
    /// <param name="timeProvider">Clock used to measure the age of the recent snapshot.</param>
    protected WinAccessorBase(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Gets the current top-level window snapshot.
    /// </summary>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns>
    /// The current window snapshot, or an empty collection when the window list cannot be read.
    /// </returns>
    public async Task<IReadOnlyCollection<WindowConfig>> GetWindowsAsync(
        CancellationToken cancellationToken = default
    )
    {
        return await TryGetWindowsAsync(cancellationToken).ConfigureAwait(false) ?? [];
    }

    /// <summary>
    /// Reads the current top-level window snapshot and keeps it as the recent snapshot returned
    /// by <see cref="TryGetRecentWindows"/>. Meant for the periodic window list refresh.
    /// </summary>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns>
    /// The current window snapshot, or <see langword="null" /> when the window list cannot be
    /// read; the previous recent snapshot is then kept.
    /// </returns>
    public async Task<IReadOnlyCollection<WindowConfig>?> RefreshWindowsAsync(
        CancellationToken cancellationToken = default
    )
    {
        IReadOnlyCollection<WindowConfig>? windows = await TryGetWindowsAsync(cancellationToken)
            .ConfigureAwait(false);
        if (windows is not null)
        {
            Volatile.Write(
                ref _recentWindows,
                new RecentWindows([.. windows], _timeProvider.GetTimestamp())
            );
        }

        return windows;
    }

    /// <summary>
    /// Returns the snapshot read by the last <see cref="RefreshWindowsAsync"/> call, so that a
    /// keybind does not wait for a full window enumeration.
    /// </summary>
    /// <param name="maxAge">Age above which the snapshot is considered outdated.</param>
    /// <param name="windows">The recent snapshot, or an empty collection.</param>
    /// <returns><see langword="true" /> when a snapshot younger than <paramref name="maxAge"/> exists.</returns>
    public bool TryGetRecentWindows(TimeSpan maxAge, out IReadOnlyCollection<WindowConfig> windows)
    {
        RecentWindows? recentWindows = Volatile.Read(ref _recentWindows);
        if (recentWindows is null || _timeProvider.GetElapsedTime(recentWindows.ReadAt) > maxAge)
        {
            windows = [];
            return false;
        }

        windows = recentWindows.Windows;
        return true;
    }

    /// <summary>
    /// Attempts to read the identifier of the window that currently receives keyboard input.
    /// </summary>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns>
    /// The identifier in the format of <see cref="WindowConfig.WindowId"/>, or
    /// <see langword="null" /> when it is unknown or the platform does not report it.
    /// </returns>
    public virtual Task<string?> TryGetActiveWindowIdAsync(
        CancellationToken cancellationToken = default
    )
    {
        return Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Attempts to read the current top-level window snapshot.
    /// </summary>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns>
    /// The current window snapshot, or <see langword="null" /> when the window list cannot be
    /// read. An empty collection means that no eligible window is open.
    /// </returns>
    public abstract Task<IReadOnlyCollection<WindowConfig>?> TryGetWindowsAsync(
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Attempts to activate a window.
    /// </summary>
    /// <param name="windowId">Stable operating-system window identifier.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns><see langword="true" /> when the activation request was accepted.</returns>
    public abstract Task<bool> TryActivateWindowAsync(
        string windowId,
        CancellationToken cancellationToken = default
    );

    // The Windows shortcut queue already calls this off the UI and keyboard-hook threads.
    internal virtual Task<bool> TryActivateWindowFromKeybindAsync(
        string windowId,
        CancellationToken cancellationToken
    ) => TryActivateWindowAsync(windowId, cancellationToken);

    /// <summary>
    /// Attempts to rename a window.
    /// </summary>
    /// <param name="windowId">Stable operating-system window identifier.</param>
    /// <param name="windowTitle">New title to assign.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns><see langword="true" /> when the rename request was accepted.</returns>
    public abstract Task<bool> TryRenameWindowAsync(
        string windowId,
        string windowTitle,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Releases operating-system resources owned by the accessor.
    /// </summary>
    public virtual void Dispose() { }

    private sealed record RecentWindows(IReadOnlyCollection<WindowConfig> Windows, long ReadAt);
}
