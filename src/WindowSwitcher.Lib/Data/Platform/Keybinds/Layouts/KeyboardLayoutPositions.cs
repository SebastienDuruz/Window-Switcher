using System.Collections.Frozen;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;

/// <summary>
/// Positions whose key depends on the layout: the alphanumeric block. Every other key (function,
/// navigation, keypad, Enter, Space, ...) keeps its name on every layout.
/// </summary>
internal static class KeyboardLayoutPositions
{
    /// <summary>
    /// Each position with its PC scan code (set 1). For the alphanumeric block, Linux evdev codes
    /// are equal to these scan codes, so one table serves both platforms.
    /// </summary>
    public static FrozenDictionary<KeybindPrimaryKey, int> ScanCodes { get; } =
        new Dictionary<KeybindPrimaryKey, int>
        {
            [KeybindPrimaryKey.Grave] = 41,
            [KeybindPrimaryKey.D1] = 2,
            [KeybindPrimaryKey.D2] = 3,
            [KeybindPrimaryKey.D3] = 4,
            [KeybindPrimaryKey.D4] = 5,
            [KeybindPrimaryKey.D5] = 6,
            [KeybindPrimaryKey.D6] = 7,
            [KeybindPrimaryKey.D7] = 8,
            [KeybindPrimaryKey.D8] = 9,
            [KeybindPrimaryKey.D9] = 10,
            [KeybindPrimaryKey.D0] = 11,
            [KeybindPrimaryKey.Minus] = 12,
            [KeybindPrimaryKey.Equal] = 13,
            [KeybindPrimaryKey.Q] = 16,
            [KeybindPrimaryKey.W] = 17,
            [KeybindPrimaryKey.E] = 18,
            [KeybindPrimaryKey.R] = 19,
            [KeybindPrimaryKey.T] = 20,
            [KeybindPrimaryKey.Y] = 21,
            [KeybindPrimaryKey.U] = 22,
            [KeybindPrimaryKey.I] = 23,
            [KeybindPrimaryKey.O] = 24,
            [KeybindPrimaryKey.P] = 25,
            [KeybindPrimaryKey.LeftBracket] = 26,
            [KeybindPrimaryKey.RightBracket] = 27,
            [KeybindPrimaryKey.A] = 30,
            [KeybindPrimaryKey.S] = 31,
            [KeybindPrimaryKey.D] = 32,
            [KeybindPrimaryKey.F] = 33,
            [KeybindPrimaryKey.G] = 34,
            [KeybindPrimaryKey.H] = 35,
            [KeybindPrimaryKey.J] = 36,
            [KeybindPrimaryKey.K] = 37,
            [KeybindPrimaryKey.L] = 38,
            [KeybindPrimaryKey.Semicolon] = 39,
            [KeybindPrimaryKey.Apostrophe] = 40,
            [KeybindPrimaryKey.Backslash] = 43,
            [KeybindPrimaryKey.Z] = 44,
            [KeybindPrimaryKey.X] = 45,
            [KeybindPrimaryKey.C] = 46,
            [KeybindPrimaryKey.V] = 47,
            [KeybindPrimaryKey.B] = 48,
            [KeybindPrimaryKey.N] = 49,
            [KeybindPrimaryKey.M] = 50,
            [KeybindPrimaryKey.Comma] = 51,
            [KeybindPrimaryKey.Period] = 52,
            [KeybindPrimaryKey.Slash] = 53,
            [KeybindPrimaryKey.IntlBackslash] = 86,
        }.ToFrozenDictionary();
}
