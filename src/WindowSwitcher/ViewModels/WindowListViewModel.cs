using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using WindowSwitcher.Lib.Models;
using WindowSwitcher.ViewModels.Abstractions;

namespace WindowSwitcher.ViewModels;

public partial class WindowListViewModel : ObservableObject, IDisposable
{
    private const int WindowListRefreshIntervalMs = 250;
    private readonly CancellationTokenSource _cts = new();
    private readonly IWindowSnapshotProvider _windowSnapshotProvider;
    private readonly IWindowFilterSettingsProvider _windowFilterSettingsProvider;
    private readonly IViewModelDispatcher _dispatcher;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    // Written on the dispatcher thread only, together with the window list.
    private bool _hasLoadedWindows;

    [ObservableProperty]
    private ObservableCollection<WindowConfig> _windowsConfigs = new();

    /// <summary>
    /// Gets or sets the id of the window whose preview is highlighted as active, or
    /// <see langword="null"/> when none is.
    /// </summary>
    [ObservableProperty]
    private string? _activeWindowId;

    /// <summary>
    /// Gets whether at least one window matches the filters.
    /// </summary>
    public bool HasWindows => WindowsConfigs.Count > 0;

    /// <summary>
    /// Gets whether the "no window matches" message is shown: only once a first window list
    /// has been read. Showing it before would make the main window open tall and shrink as
    /// soon as the windows arrive; that resize at startup can leave the window drawn squashed
    /// under XWayland with the Vulkan renderer.
    /// </summary>
    public bool ShowEmptyState => _hasLoadedWindows && !HasWindows;

    public HashSet<string> TempWindowIdsBlacklist { get; } = new(StringComparer.Ordinal);

    public WindowListViewModel(
        IWindowSnapshotProvider windowSnapshotProvider,
        IWindowFilterSettingsProvider windowFilterSettingsProvider,
        IViewModelDispatcher dispatcher,
        ILogger? logger = null
    )
    {
        ArgumentNullException.ThrowIfNull(windowSnapshotProvider);
        ArgumentNullException.ThrowIfNull(windowFilterSettingsProvider);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _windowSnapshotProvider = windowSnapshotProvider;
        _windowFilterSettingsProvider = windowFilterSettingsProvider;
        _dispatcher = dispatcher;
        _logger = logger ?? Log.ForContext<WindowListViewModel>();
        WindowsConfigs.CollectionChanged += OnWindowsConfigsCollectionChanged;
        _ = Task.Run(() => RunPeriodicTask(_cts.Token));
    }

    private async Task RunPeriodicTask(CancellationToken cancellationToken)
    {
        await RefreshWindowsAsync(cancellationToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(WindowListRefreshIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await RefreshWindowsAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown path: the view model was disposed, nothing to report.
        }
    }

    partial void OnWindowsConfigsChanged(
        ObservableCollection<WindowConfig>? oldValue,
        ObservableCollection<WindowConfig> newValue
    )
    {
        if (oldValue is not null)
            oldValue.CollectionChanged -= OnWindowsConfigsCollectionChanged;
        newValue.CollectionChanged += OnWindowsConfigsCollectionChanged;
        NotifyWindowPresenceChanged();
    }

    private void OnWindowsConfigsCollectionChanged(
        object? sender,
        NotifyCollectionChangedEventArgs e
    )
    {
        NotifyWindowPresenceChanged();
    }

    private void NotifyWindowPresenceChanged()
    {
        OnPropertyChanged(nameof(HasWindows));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    private void MarkWindowsLoaded()
    {
        if (_hasLoadedWindows)
            return;

        _hasLoadedWindows = true;
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    public void Dispose()
    {
        if (_cts.IsCancellationRequested)
            return;
        WindowsConfigs.CollectionChanged -= OnWindowsConfigsCollectionChanged;
        _cts.Cancel();
        _cts.Dispose();
    }

    public async Task FetchWindowsWithFiltersAsync(CancellationToken cancellationToken = default)
    {
        await FetchAndApplyWindowsAsync(cancellationToken).ConfigureAwait(false);
    }

    private void ApplyWindowsWithFilters(IReadOnlyCollection<WindowConfig> fetchedWindows)
    {
        WindowFilterSettings filterSettings = _windowFilterSettingsProvider.GetSettings();

        var fetchedIds = new HashSet<string>(StringComparer.Ordinal);
        var existingById = WindowsConfigs.ToDictionary(
            config => config.WindowId,
            StringComparer.Ordinal
        );

        // Apply whitelist/blacklist rules while iterating fetched windows.
        foreach (WindowConfig fetchedWindow in fetchedWindows)
        {
            fetchedIds.Add(fetchedWindow.WindowId);

            bool isOnBlacklist =
                filterSettings.BlacklistPrefixes.Contains(fetchedWindow.WindowTitle)
                || TempWindowIdsBlacklist.Contains(fetchedWindow.WindowId);
            bool isOnWhiteList = filterSettings.WhitelistPrefixes.Any(prefix =>
                fetchedWindow.WindowTitle.Contains(prefix, StringComparison.OrdinalIgnoreCase)
            );
            bool isOnWindowsList = existingById.TryGetValue(
                fetchedWindow.WindowId,
                out WindowConfig? existingConfig
            );

            if (isOnWindowsList && (isOnBlacklist || !isOnWhiteList))
            {
                WindowsConfigs.Remove(existingConfig!);
                existingById.Remove(fetchedWindow.WindowId);
            }
            else if (!isOnBlacklist && !isOnWindowsList && isOnWhiteList)
            {
                WindowsConfigs.Add(fetchedWindow);
                existingById[fetchedWindow.WindowId] = fetchedWindow;
            }
            else if (!isOnBlacklist && isOnWindowsList && isOnWhiteList)
            {
                if (existingConfig!.WindowTitle != fetchedWindow.WindowTitle)
                {
                    existingConfig.WindowTitle = fetchedWindow.WindowTitle;
                }
            }
        }

        // Remove stale windows that are no longer present in accessor output.
        for (int i = WindowsConfigs.Count - 1; i >= 0; i--)
        {
            WindowConfig window = WindowsConfigs[i];
            if (fetchedIds.Contains(window.WindowId))
                continue;

            WindowsConfigs.RemoveAt(i);
        }
    }

    private async Task RefreshWindowsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await FetchAndApplyWindowsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown path: the view model was disposed, nothing to report.
        }
        catch (Exception exception)
        {
            // Keep the periodic refresh alive: the next tick retries with a fresh snapshot.
            _logger.Error(exception, "Window list refresh failed");
        }
    }

    private async Task FetchAndApplyWindowsAsync(CancellationToken cancellationToken)
    {
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyCollection<WindowConfig>? fetchedWindows = await _windowSnapshotProvider
                .TryGetWindowsAsync(cancellationToken)
                .ConfigureAwait(false);
            // An unreadable window list is not an empty desktop: keep the current windows and
            // their previews until the next successful snapshot.
            if (fetchedWindows is null)
                return;
            await _dispatcher.InvokeAsync(() =>
            {
                ApplyWindowsWithFilters(fetchedWindows);
                MarkWindowsLoaded();
            });
        }
        finally
        {
            _refreshGate.Release();
        }
    }
}
