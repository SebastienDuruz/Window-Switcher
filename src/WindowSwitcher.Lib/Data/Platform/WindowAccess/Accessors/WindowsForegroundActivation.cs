using System.Diagnostics;
using Serilog;

namespace WindowSwitcher.Lib.Data.Platform.WindowAccess.Accessors;

internal sealed class WindowsForegroundActivation(
    Func<IntPtr> getForegroundWindow,
    Func<IntPtr, IntPtr> getRootOwner,
    Func<IntPtr, bool> setForegroundWindow,
    Func<bool> sendEmptyMouseInput,
    Action<IntPtr> restoreIfMinimized,
    ILogger logger
)
{
    private static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan ConfirmationInterval = TimeSpan.FromMilliseconds(10);
    private readonly object _requestLock = new();
    private long _requestVersion;

    internal async Task<bool> TryActivateAsync(IntPtr target, CancellationToken cancellationToken)
    {
        long requestVersion;
        lock (_requestLock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            requestVersion = ++_requestVersion;
            IntPtr previousForeground = getForegroundWindow();
            if (BelongsToTarget(previousForeground, target))
                return true;

            if (!TryRequestForeground(target, previousForeground, cancellationToken))
            {
                logger.Warning(
                    "Windows refused to bring window {WindowHandle} to the foreground",
                    target
                );
                return false;
            }

            restoreIfMinimized(target);
        }

        // For another input queue, Windows can accept the request before publishing the HWND.
        // Observe the result without sending another foreground request.
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_requestLock)
            {
                if (requestVersion != _requestVersion)
                    return false;
                if (BelongsToTarget(getForegroundWindow(), target))
                    return true;
            }

            TimeSpan remaining = ConfirmationTimeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
                break;

            await Task.Delay(
                    remaining < ConfirmationInterval ? remaining : ConfirmationInterval,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        logger.Warning(
            "Windows did not confirm foreground for window {WindowHandle} in time",
            target
        );
        return false;
    }

    private bool TryRequestForeground(
        IntPtr target,
        IntPtr previousForeground,
        CancellationToken cancellationToken
    )
    {
        if (setForegroundWindow(target))
            return true;

        // A keyboard-hook shortcut may need the empty mouse input fallback. Use it only
        // after a refusal and while the previous window still owns the foreground.
        if (getForegroundWindow() != previousForeground)
            return false;

        cancellationToken.ThrowIfCancellationRequested();
        if (!sendEmptyMouseInput() || getForegroundWindow() != previousForeground)
            return false;

        cancellationToken.ThrowIfCancellationRequested();
        return setForegroundWindow(target);
    }

    private bool BelongsToTarget(IntPtr foreground, IntPtr target) =>
        foreground != IntPtr.Zero && (foreground == target || getRootOwner(foreground) == target);
}
