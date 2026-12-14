using Serilog.Core;
using WindowSwitcher.Lib.Data.Platform.WindowAccess.Accessors;
using Xunit;

namespace WindowSwitcher.Tests.Platform;

public sealed class WindowsForegroundActivationTests
{
    private static readonly IntPtr Previous = new(1);
    private static readonly IntPtr Target = new(2);
    private static readonly IntPtr Other = new(3);

    [Fact]
    public async Task TryActivateAsync_AcceptedRequestWaitsForForegroundWithoutRetrying()
    {
        var windows = new FakeWindows
        {
            ForegroundReads = new Queue<IntPtr>([Previous, Previous, Target]),
            AcceptRequest = true,
        };

        Assert.True(
            await windows
                .CreateActivation()
                .TryActivateAsync(Target, TestContext.Current.CancellationToken)
        );

        Assert.Equal(new[] { Target }, windows.Requests);
        Assert.Equal(0, windows.EmptyInputs);
        Assert.Equal(new[] { Target }, windows.Restores);
    }

    [Fact]
    public async Task TryActivateAsync_RefusedRequestLeavesThePreviousClientInForeground()
    {
        var windows = new FakeWindows();

        Assert.False(
            await windows
                .CreateActivation()
                .TryActivateAsync(Target, TestContext.Current.CancellationToken)
        );

        Assert.Equal(new[] { Target, Target }, windows.Requests);
        Assert.Equal(1, windows.EmptyInputs);
        Assert.Empty(windows.Restores);
        Assert.Equal(Previous, windows.Foreground);
    }

    [Fact]
    public async Task TryActivateAsync_ForegroundChangeDuringFallbackSkipsTheRetry()
    {
        var windows = new FakeWindows
        {
            ForegroundReads = new Queue<IntPtr>([Previous, Previous, Other]),
        };

        Assert.False(
            await windows
                .CreateActivation()
                .TryActivateAsync(Target, TestContext.Current.CancellationToken)
        );

        Assert.Equal(new[] { Target }, windows.Requests);
        Assert.Equal(1, windows.EmptyInputs);
        Assert.Empty(windows.Restores);
    }

    [Fact]
    public async Task TryActivateAsync_ConfirmationFromSupersededRequestIsIgnored()
    {
        var windows = new FakeWindows { AcceptRequest = true };
        var activation = windows.CreateActivation();

        Task<bool> first = activation.TryActivateAsync(
            Target,
            TestContext.Current.CancellationToken
        );
        windows.Foreground = Other;
        Assert.True(
            await activation.TryActivateAsync(Other, TestContext.Current.CancellationToken)
        );
        windows.Foreground = Target;

        Assert.False(await first);
        Assert.Equal(new[] { Target }, windows.Requests);
    }

    private sealed class FakeWindows
    {
        private IntPtr _foreground = Previous;

        public IntPtr Foreground
        {
            get => Volatile.Read(ref _foreground);
            set => Volatile.Write(ref _foreground, value);
        }

        public Queue<IntPtr> ForegroundReads { get; init; } = new();
        public bool AcceptRequest { get; init; }
        public int EmptyInputs { get; private set; }
        public List<IntPtr> Requests { get; } = [];
        public List<IntPtr> Restores { get; } = [];

        public WindowsForegroundActivation CreateActivation() =>
            new(
                GetForeground,
                _ => IntPtr.Zero,
                SetForeground,
                SendEmptyInput,
                Restores.Add,
                Logger.None
            );

        private IntPtr GetForeground() =>
            ForegroundReads.TryDequeue(out IntPtr handle) ? handle : Foreground;

        private bool SetForeground(IntPtr handle)
        {
            Requests.Add(handle);
            return AcceptRequest;
        }

        private bool SendEmptyInput()
        {
            EmptyInputs++;
            return true;
        }
    }
}
