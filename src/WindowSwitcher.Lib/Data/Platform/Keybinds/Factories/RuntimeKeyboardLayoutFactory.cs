using Serilog;
using WindowSwitcher.Lib.Data.Platform.Commands.Dependencies;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Factories;

/// <summary>
/// Resolves the keyboard layout of the running platform.
/// </summary>
public static class RuntimeKeyboardLayoutFactory
{
    /// <summary>
    /// Creates the layout: Windows layouts on Windows, the XKB keymap on Linux (first layout
    /// under Wayland, active layout under X11), US key names elsewhere.
    /// </summary>
    public static IKeyboardLayout Create()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsKeyboardLayout();

        if (OperatingSystem.IsLinux())
        {
            return X11KeyboardLayout.Create(
                followActiveGroup: LinuxSessionDetector.GetSessionKind() == LinuxSessionKind.X11,
                Log.ForContext<X11KeyboardLayout>()
            );
        }

        return KeyboardLayoutTable.UsLayout;
    }
}
