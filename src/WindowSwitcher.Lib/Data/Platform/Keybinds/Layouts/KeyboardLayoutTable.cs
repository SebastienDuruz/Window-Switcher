using System.Collections.Frozen;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;

/// <summary>
/// Immutable snapshot of a layout: the key each alphanumeric position produces. Positions outside
/// <see cref="KeyboardLayoutPositions"/> resolve to themselves.
/// </summary>
internal sealed class KeyboardLayoutTable : IKeyboardLayout
{
    /// <summary>
    /// Number of groups (layouts) an XKB keymap can hold.
    /// </summary>
    private const int MaxGroups = 4;

    private readonly FrozenDictionary<KeybindPrimaryKey, KeybindPrimaryKey> _keys;

    private KeyboardLayoutTable(FrozenDictionary<KeybindPrimaryKey, KeybindPrimaryKey> keys)
    {
        _keys = keys;
    }

    /// <summary>
    /// The US layout: every position keeps its name. Used when no layout can be read.
    /// </summary>
    public static KeyboardLayoutTable UsLayout { get; } =
        new(FrozenDictionary<KeybindPrimaryKey, KeybindPrimaryKey>.Empty);

    /// <inheritdoc />
    public KeybindPrimaryKey Resolve(KeyboardPosition position)
    {
        return _keys.TryGetValue(position.UsLayoutKey, out KeybindPrimaryKey key)
            ? key
            : position.UsLayoutKey;
    }

    /// <summary>
    /// Names each alphanumeric position after the keysyms of its key, the way Windows assigns
    /// virtual key codes, so that both platforms give a shortcut the same name:
    /// <list type="number">
    /// <item>a Latin letter on the unshifted or shifted level names the key (QWERTZ, AZERTY);</item>
    /// <item>else a digit (the AZERTY top row has its digits on the shifted level);</item>
    /// <item>else a punctuation sign that has a <see cref="KeybindPrimaryKey"/>;</item>
    /// <item>else a Latin letter of another group, for non-Latin layouts such as Cyrillic;</item>
    /// <item>else the US name of the position, unless another position already produces it,
    /// in which case the key cannot be bound.</item>
    /// </list>
    /// </summary>
    /// <param name="keysymAt">
    /// Keysym at (scan code, group, level), or 0 when the key has none there.
    /// </param>
    /// <param name="group">Group whose keys name the positions.</param>
    public static KeyboardLayoutTable FromKeysyms(Func<int, int, int, uint> keysymAt, int group)
    {
        ArgumentNullException.ThrowIfNull(keysymAt);

        var keys = new Dictionary<KeybindPrimaryKey, KeybindPrimaryKey>();
        foreach ((KeybindPrimaryKey position, int scanCode) in KeyboardLayoutPositions.ScanCodes)
        {
            KeybindPrimaryKey key = KeyAt(keysymAt, scanCode, group, lettersOnly: false);
            for (
                int otherGroup = 0;
                key == KeybindPrimaryKey.None && otherGroup < MaxGroups;
                otherGroup++
            )
            {
                if (otherGroup != group)
                    key = KeyAt(keysymAt, scanCode, otherGroup, lettersOnly: true);
            }

            keys[position] = key;
        }

        HashSet<KeybindPrimaryKey> producedKeys = keys.Values.ToHashSet();
        foreach (KeybindPrimaryKey position in KeyboardLayoutPositions.ScanCodes.Keys)
        {
            if (keys[position] == KeybindPrimaryKey.None && !producedKeys.Contains(position))
                keys[position] = position;
        }

        return new KeyboardLayoutTable(keys.ToFrozenDictionary());
    }

    private static KeybindPrimaryKey KeyAt(
        Func<int, int, int, uint> keysymAt,
        int scanCode,
        int group,
        bool lettersOnly
    )
    {
        uint unshifted = keysymAt(scanCode, group, 0);
        uint shifted = keysymAt(scanCode, group, 1);

        KeybindPrimaryKey key = FirstKey(LatinLetter(unshifted), LatinLetter(shifted));
        if (key != KeybindPrimaryKey.None || lettersOnly)
            return key;

        key = FirstKey(Digit(unshifted), Digit(shifted));
        if (key != KeybindPrimaryKey.None)
            return key;

        return FirstKey(Punctuation(unshifted), Punctuation(shifted));
    }

    private static KeybindPrimaryKey FirstKey(KeybindPrimaryKey first, KeybindPrimaryKey second)
    {
        return first != KeybindPrimaryKey.None ? first : second;
    }

    private static KeybindPrimaryKey LatinLetter(uint keysym)
    {
        // Latin keysyms are their ASCII codes: XK_A..XK_Z and XK_a..XK_z.
        if (keysym is >= 'A' and <= 'Z')
            return (KeybindPrimaryKey)((int)KeybindPrimaryKey.A + (int)(keysym - 'A'));
        if (keysym is >= 'a' and <= 'z')
            return (KeybindPrimaryKey)((int)KeybindPrimaryKey.A + (int)(keysym - 'a'));
        return KeybindPrimaryKey.None;
    }

    private static KeybindPrimaryKey Digit(uint keysym)
    {
        return keysym is >= '0' and <= '9'
            ? (KeybindPrimaryKey)((int)KeybindPrimaryKey.D0 + (int)(keysym - '0'))
            : KeybindPrimaryKey.None;
    }

    private static KeybindPrimaryKey Punctuation(uint keysym)
    {
        return keysym switch
        {
            '-' => KeybindPrimaryKey.Minus,
            '=' => KeybindPrimaryKey.Equal,
            '[' => KeybindPrimaryKey.LeftBracket,
            ']' => KeybindPrimaryKey.RightBracket,
            '\\' => KeybindPrimaryKey.Backslash,
            ';' => KeybindPrimaryKey.Semicolon,
            '\'' => KeybindPrimaryKey.Apostrophe,
            '`' => KeybindPrimaryKey.Grave,
            ',' => KeybindPrimaryKey.Comma,
            '.' => KeybindPrimaryKey.Period,
            '/' => KeybindPrimaryKey.Slash,
            _ => KeybindPrimaryKey.None,
        };
    }
}
