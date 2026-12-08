using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Listeners.Windows;

/// <summary>
/// Converts a key combination into the arguments of <c>RegisterHotKey</c>.
/// </summary>
internal static class WindowsHotkeyMapper
{
    internal const uint ModAlt = 0x0001;
    internal const uint ModControl = 0x0002;
    internal const uint ModShift = 0x0004;
    internal const uint ModWin = 0x0008;
    internal const uint ModNoRepeat = 0x4000;

    /// <summary>
    /// Maps a combination to hotkey modifiers and a virtual key code.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> when one virtual key code cannot stand for the key: Enter and
    /// keypad Enter share <c>VK_RETURN</c>, the keypad decimal key has two codes, and Print Screen
    /// is not reported as a key press. Those shortcuts stay handled by the keyboard hook.
    /// </returns>
    public static bool TryMap(
        KeyCombination combination,
        out uint modifiers,
        out uint virtualKeyCode
    )
    {
        ArgumentNullException.ThrowIfNull(combination);

        modifiers =
            (combination.Alt ? ModAlt : 0)
            | (combination.Ctrl ? ModControl : 0)
            | (combination.Shift ? ModShift : 0)
            | (combination.Meta ? ModWin : 0);
        virtualKeyCode = ToVirtualKeyCode(combination.Key);
        return virtualKeyCode != 0;
    }

    private static uint ToVirtualKeyCode(KeybindPrimaryKey key)
    {
        if (key is >= KeybindPrimaryKey.A and <= KeybindPrimaryKey.Z)
            return 0x41 + (uint)(key - KeybindPrimaryKey.A);

        if (key is >= KeybindPrimaryKey.D0 and <= KeybindPrimaryKey.D9)
            return 0x30 + (uint)(key - KeybindPrimaryKey.D0);

        if (key is >= KeybindPrimaryKey.F1 and <= KeybindPrimaryKey.F24)
            return 0x70 + (uint)(key - KeybindPrimaryKey.F1);

        if (key is >= KeybindPrimaryKey.NumPad0 and <= KeybindPrimaryKey.NumPad9)
            return 0x60 + (uint)(key - KeybindPrimaryKey.NumPad0);

        return key switch
        {
            KeybindPrimaryKey.Backspace => 0x08,
            KeybindPrimaryKey.Tab => 0x09,
            KeybindPrimaryKey.Pause => 0x13,
            KeybindPrimaryKey.CapsLock => 0x14,
            KeybindPrimaryKey.Escape => 0x1B,
            KeybindPrimaryKey.Space => 0x20,
            KeybindPrimaryKey.PageUp => 0x21,
            KeybindPrimaryKey.PageDown => 0x22,
            KeybindPrimaryKey.End => 0x23,
            KeybindPrimaryKey.Home => 0x24,
            KeybindPrimaryKey.Left => 0x25,
            KeybindPrimaryKey.Up => 0x26,
            KeybindPrimaryKey.Right => 0x27,
            KeybindPrimaryKey.Down => 0x28,
            KeybindPrimaryKey.Insert => 0x2D,
            KeybindPrimaryKey.Delete => 0x2E,
            KeybindPrimaryKey.Menu => 0x5D,
            KeybindPrimaryKey.NumPadMultiply => 0x6A,
            KeybindPrimaryKey.NumPadAdd => 0x6B,
            KeybindPrimaryKey.NumPadSubtract => 0x6D,
            KeybindPrimaryKey.NumPadDivide => 0x6F,
            KeybindPrimaryKey.NumLock => 0x90,
            KeybindPrimaryKey.ScrollLock => 0x91,
            KeybindPrimaryKey.Semicolon => 0xBA,
            KeybindPrimaryKey.Equal => 0xBB,
            KeybindPrimaryKey.Comma => 0xBC,
            KeybindPrimaryKey.Minus => 0xBD,
            KeybindPrimaryKey.Period => 0xBE,
            KeybindPrimaryKey.Slash => 0xBF,
            KeybindPrimaryKey.Grave => 0xC0,
            KeybindPrimaryKey.LeftBracket => 0xDB,
            KeybindPrimaryKey.Backslash => 0xDC,
            KeybindPrimaryKey.RightBracket => 0xDD,
            KeybindPrimaryKey.Apostrophe => 0xDE,
            KeybindPrimaryKey.IntlBackslash => 0xE2,
            _ => 0,
        };
    }
}
