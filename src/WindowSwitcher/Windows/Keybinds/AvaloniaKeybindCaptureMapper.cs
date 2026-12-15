using System;
using Avalonia.Input;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Utilities;
using WindowSwitcher.ViewModels;

namespace WindowSwitcher.Windows.Keybinds;

internal static class AvaloniaKeybindCaptureMapper
{
    public static KeybindCaptureResult Create(
        Key key,
        PhysicalKey physicalKey,
        KeyModifiers modifiers,
        IKeyboardLayout keyboardLayout
    )
    {
        return TryCreate(
            key,
            physicalKey,
            modifiers,
            keyboardLayout,
            out KeyCombination combination,
            out string message
        )
            ? KeybindCaptureResult.Success(combination)
            : KeybindCaptureResult.Failure(message);
    }

    public static bool TryCreate(
        Key key,
        PhysicalKey physicalKey,
        KeyModifiers modifiers,
        IKeyboardLayout keyboardLayout,
        out KeyCombination combination,
        out string message
    )
    {
        ArgumentNullException.ThrowIfNull(keyboardLayout);

        combination = new KeyCombination();
        message = string.Empty;

        if (IsModifierOnlyKey(key) || IsModifierOnlyKey(physicalKey))
        {
            message = "A shortcut must contain a primary key.";
            return false;
        }

        if (!TryMapPrimaryKey(key, physicalKey, keyboardLayout, out KeybindPrimaryKey primaryKey))
        {
            message = "Unsupported key. Use any non-modifier keyboard key.";
            return false;
        }

        combination = new KeyCombination
        {
            Ctrl = modifiers.HasFlag(KeyModifiers.Control),
            Alt = modifiers.HasFlag(KeyModifiers.Alt),
            Shift = modifiers.HasFlag(KeyModifiers.Shift),
            Meta = modifiers.HasFlag(KeyModifiers.Meta),
            Key = primaryKey,
        };

        return true;
    }

    private static bool IsModifierOnlyKey(Key key)
    {
        return key
            is Key.LeftCtrl
                or Key.RightCtrl
                or Key.LeftShift
                or Key.RightShift
                or Key.LeftAlt
                or Key.RightAlt
                or Key.LWin
                or Key.RWin;
    }

    private static bool IsModifierOnlyKey(PhysicalKey key)
    {
        return key
            is PhysicalKey.ControlLeft
                or PhysicalKey.ControlRight
                or PhysicalKey.ShiftLeft
                or PhysicalKey.ShiftRight
                or PhysicalKey.AltLeft
                or PhysicalKey.AltRight
                or PhysicalKey.MetaLeft
                or PhysicalKey.MetaRight;
    }

    /// <summary>
    /// Names the pressed position through the same layout as the global listeners, so the
    /// captured key is the one that later triggers the shortcut. Without a position (virtual
    /// input), Avalonia's key already follows the layout.
    /// </summary>
    private static bool TryMapPrimaryKey(
        Key key,
        PhysicalKey physicalKey,
        IKeyboardLayout keyboardLayout,
        out KeybindPrimaryKey primaryKey
    )
    {
        if (
            physicalKey != PhysicalKey.None
            && KeyCombinationParser.TryParsePrimaryToken(
                physicalKey.ToString(),
                out KeybindPrimaryKey position
            )
        )
        {
            primaryKey = keyboardLayout.Resolve(new KeyboardPosition(position));
            return primaryKey != KeybindPrimaryKey.None;
        }

        if (
            key != Key.None
            && KeyCombinationParser.TryParsePrimaryToken(key.ToString(), out primaryKey)
        )
            return true;

        primaryKey = KeybindPrimaryKey.None;
        return false;
    }
}
