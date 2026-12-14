using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Serilog;
using WindowSwitcher.Lib.Data.Platform.Interop;
using WindowSwitcher.Lib.Data.Platform.WindowAccess.Accessors.Abstractions;
using WindowSwitcher.Lib.Models;

namespace WindowSwitcher.Lib.Data.Platform.WindowAccess.Accessors;

[SupportedOSPlatform("windows")]
internal sealed class WindowsWinAccessor : WinAccessorBase
{
    private const uint GwOwner = 4;
    private const uint GaRootOwner = 3;
    private const uint InputMouse = 0;
    private const int SwRestore = 9;
    private static readonly ILogger Logger = Log.ForContext<WindowsWinAccessor>();
    private readonly WindowsForegroundActivation _foregroundActivation = new(
        User32Functions.GetForegroundWindow,
        handle => User32Functions.GetAncestor(handle, GaRootOwner),
        User32Functions.SetForegroundWindow,
        SendEmptyMouseInput,
        RestoreIfMinimized,
        Logger
    );

    // Shared across enumerations: the periodic refresh runs every 250 ms and reading the
    // same processes again on each tick is wasted work.
    private readonly ProcessNameCache _processNames = new(
        WindowsProcessNameReader.Read,
        TimeProvider.System
    );

    private IReadOnlyCollection<WindowConfig>? TryGetWindows()
    {
        var windows = new List<WindowConfig>();
        uint currentProcessId = (uint)Environment.ProcessId;

        bool enumerated = User32Functions.EnumWindows(
            (windowHandle, lParam) =>
            {
                try
                {
                    if (!IsEligibleTopLevelWindow(windowHandle))
                        return true;

                    string windowTitle = ReadWindowTitle(windowHandle);
                    if (string.IsNullOrWhiteSpace(windowTitle))
                        return true;
                    if (windowTitle.Equals(StaticData.AppName, StringComparison.OrdinalIgnoreCase))
                        return true;

                    User32Functions.GetWindowThreadProcessId(windowHandle, out uint processId);
                    if (processId == 0 || processId == currentProcessId)
                        return true;

                    string processName = _processNames.GetName(processId);
                    windows.Add(
                        new WindowConfig
                        {
                            WindowTitle = windowTitle,
                            WindowId = windowHandle.ToString(),
                            ProcessName = processName,
                        }
                    );
                }
                catch (Exception exception)
                {
                    // Skip windows we cannot inspect and keep enumerating the others.
                    Logger.Warning(
                        exception,
                        "Cannot inspect window {WindowHandle} during enumeration",
                        windowHandle
                    );
                }

                return true;
            },
            IntPtr.Zero
        );

        // The callback never stops the enumeration, so a false result means that it failed.
        if (!enumerated)
        {
            Logger.Error("Windows window enumeration failed");
            return null;
        }

        return windows;
    }

    public override Task<IReadOnlyCollection<WindowConfig>?> TryGetWindowsAsync(
        CancellationToken cancellationToken = default
    )
    {
        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return TryGetWindows();
            },
            cancellationToken
        );
    }

    private static bool IsEligibleTopLevelWindow(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero)
            return false;
        if (!User32Functions.IsWindowVisible(windowHandle))
            return false;
        if (User32Functions.GetWindow(windowHandle, GwOwner) != IntPtr.Zero)
            return false;
        if (User32Functions.GetWindowTextLength(windowHandle) <= 0)
            return false;

        return true;
    }

    private static string ReadWindowTitle(IntPtr windowHandle)
    {
        int titleLength = User32Functions.GetWindowTextLength(windowHandle);
        if (titleLength <= 0)
            return string.Empty;

        var titleBuffer = new StringBuilder(titleLength + 1);
        int copiedLength = User32Functions.GetWindowText(
            windowHandle,
            titleBuffer,
            titleBuffer.Capacity
        );
        if (copiedLength <= 0)
            return string.Empty;

        return titleBuffer.ToString().Trim();
    }

    public override Task<string?> TryGetActiveWindowIdAsync(
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        IntPtr foregroundWindowHandle = User32Functions.GetForegroundWindow();
        if (foregroundWindowHandle == IntPtr.Zero)
            return Task.FromResult<string?>(null);

        // A dialog opened by a client belongs to that client: report the unowned top-level
        // window, which is the one the enumeration lists.
        IntPtr rootOwnerHandle = User32Functions.GetAncestor(foregroundWindowHandle, GaRootOwner);
        IntPtr activeWindowHandle =
            rootOwnerHandle == IntPtr.Zero ? foregroundWindowHandle : rootOwnerHandle;
        return Task.FromResult<string?>(activeWindowHandle.ToString());
    }

    public override Task<bool> TryActivateWindowAsync(
        string windowId,
        CancellationToken cancellationToken = default
    ) =>
        Task.Run(
            () => TryActivateWindowFromKeybindAsync(windowId, cancellationToken),
            cancellationToken
        );

    internal override Task<bool> TryActivateWindowFromKeybindAsync(
        string windowId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (
            !IntPtr.TryParse(windowId, out IntPtr windowHandle)
            || !User32Functions.IsWindow(windowHandle)
        )
            return Task.FromResult(false);

        return _foregroundActivation.TryActivateAsync(windowHandle, cancellationToken);
    }

    private static void RestoreIfMinimized(IntPtr windowHandle)
    {
        // Post the restore after acceptance. A refused activation must not restore a window.
        if (User32Functions.IsIconic(windowHandle))
            _ = User32Functions.ShowWindowAsync(windowHandle, SwRestore);
    }

    private static bool SendEmptyMouseInput()
    {
        // No movement, no button: the input changes nothing on screen, it only refreshes the
        // "last input event" owner. A failure (UIPI against an elevated foreground) leaves the
        // foreground lock in place and the caller reports the activation as refused.
        User32Functions.MouseInputRecord[] inputs = [new() { Type = InputMouse }];
        return User32Functions.SendInput(
                (uint)inputs.Length,
                inputs,
                Marshal.SizeOf<User32Functions.MouseInputRecord>()
            ) == inputs.Length;
    }

    public override Task<bool> TryRenameWindowAsync(
        string windowId,
        string windowTitle,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(windowTitle);
        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return IntPtr.TryParse(windowId, out IntPtr windowHandle)
                    && windowHandle != IntPtr.Zero
                    && User32Functions.SetWindowText(windowHandle, windowTitle);
            },
            cancellationToken
        );
    }
}
