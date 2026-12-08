using WindowSwitcher.Lib.Data.Platform.WindowAccess.Accessors.Abstractions;
using WindowSwitcher.Lib.Models;
using Xunit;

namespace WindowSwitcher.Tests.Platform;

public sealed class WinAccessorBaseTests
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(1);

    [Fact]
    public void TryGetRecentWindows_ReturnsFalseBeforeAnyRefresh()
    {
        var sut = new FakeWinAccessor(new ManualTimeProvider());

        Assert.False(
            sut.TryGetRecentWindows(MaxAge, out IReadOnlyCollection<WindowConfig> windows)
        );
        Assert.Empty(windows);
    }

    [Fact]
    public async Task TryGetRecentWindows_ReturnsTheRefreshedSnapshotUntilItExpires()
    {
        var clock = new ManualTimeProvider();
        var sut = new FakeWinAccessor(clock);
        sut.Windows = [CreateWindow("w-1")];

        _ = await sut.RefreshWindowsAsync();
        clock.Advance(MaxAge);
        Assert.True(sut.TryGetRecentWindows(MaxAge, out IReadOnlyCollection<WindowConfig> recent));
        Assert.Equal(new[] { "w-1" }, recent.Select(window => window.WindowId));

        clock.Advance(TimeSpan.FromTicks(1));
        Assert.False(sut.TryGetRecentWindows(MaxAge, out _));
    }

    [Fact]
    public async Task RefreshWindowsAsync_KeepsThePreviousSnapshotWhenTheListCannotBeRead()
    {
        var sut = new FakeWinAccessor(new ManualTimeProvider());
        sut.Windows = [CreateWindow("w-1")];
        _ = await sut.RefreshWindowsAsync();

        sut.Windows = null;
        Assert.Null(await sut.RefreshWindowsAsync());

        Assert.True(sut.TryGetRecentWindows(MaxAge, out IReadOnlyCollection<WindowConfig> recent));
        Assert.Equal(new[] { "w-1" }, recent.Select(window => window.WindowId));
    }

    [Fact]
    public async Task GetWindowsAsync_DoesNotReplaceTheRecentSnapshot()
    {
        var sut = new FakeWinAccessor(new ManualTimeProvider());
        sut.Windows = [CreateWindow("w-1")];
        _ = await sut.RefreshWindowsAsync();

        sut.Windows = [CreateWindow("w-2")];
        _ = await sut.GetWindowsAsync();

        Assert.True(sut.TryGetRecentWindows(MaxAge, out IReadOnlyCollection<WindowConfig> recent));
        Assert.Equal(new[] { "w-1" }, recent.Select(window => window.WindowId));
    }

    [Fact]
    public async Task TryGetActiveWindowIdAsync_ReturnsNullByDefault()
    {
        var sut = new FakeWinAccessor(new ManualTimeProvider());

        Assert.Null(await sut.TryGetActiveWindowIdAsync());
    }

    private static WindowConfig CreateWindow(string id)
    {
        return new WindowConfig
        {
            WindowId = id,
            WindowTitle = id,
            ProcessName = "process",
        };
    }

    private sealed class FakeWinAccessor(TimeProvider timeProvider) : WinAccessorBase(timeProvider)
    {
        public WindowConfig[]? Windows { get; set; } = [];

        public override Task<IReadOnlyCollection<WindowConfig>?> TryGetWindowsAsync(
            CancellationToken cancellationToken = default
        ) => Task.FromResult<IReadOnlyCollection<WindowConfig>?>(Windows);

        public override Task<bool> TryActivateWindowAsync(
            string windowId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(true);

        public override Task<bool> TryRenameWindowAsync(
            string windowId,
            string windowTitle,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(true);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan delay) => _timestamp += delay.Ticks;
    }
}
