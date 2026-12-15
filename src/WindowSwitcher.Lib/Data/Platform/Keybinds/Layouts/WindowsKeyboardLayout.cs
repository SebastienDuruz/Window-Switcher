using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Runtime;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;

/// <summary>
/// Layout of the calling thread, read through the virtual key code Windows assigns to a scan
/// code. The Windows listener receives virtual key codes, which Windows already derived from the
/// foreground layout, so this layout serves shortcut capture: called on the UI thread, it uses
/// the layout of the settings window, which is the active one while the user types.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsKeyboardLayout : IKeyboardLayout
{
    private const uint MapScanCodeToVirtualKey = 1; // MAPVK_VSC_TO_VK

    /// <inheritdoc />
    public KeybindPrimaryKey Resolve(KeyboardPosition position)
    {
        if (!KeyboardLayoutPositions.ScanCodes.TryGetValue(position.UsLayoutKey, out int scanCode))
            return position.UsLayoutKey;

        uint virtualKeyCode = MapVirtualKeyEx(
            (uint)scanCode,
            MapScanCodeToVirtualKey,
            GetKeyboardLayout(0)
        );
        return GlobalKeyEventKeyResolver.TryResolveWindowsPrimaryKey(
            (int)virtualKeyCode,
            out KeybindPrimaryKey key
        )
            ? key
            : KeybindPrimaryKey.None;
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr keyboardLayout);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint threadId);
}
