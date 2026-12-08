using WindowSwitcher.Lib.Data.Platform.Keybinds.Listeners.Windows;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Runtime;
using Xunit;

namespace WindowSwitcher.Tests.Platform.Keybinds;

/// <summary>
/// Checks that a shortcut registered with <c>RegisterHotKey</c> names the same key as the one the
/// keyboard hook resolves, so both paths agree on which shortcut was pressed.
/// </summary>
public sealed class WindowsHotkeyMapperTests
{
    private static readonly KeybindPrimaryKey[] KeysWithoutUniqueVirtualKey =
    [
        KeybindPrimaryKey.Enter,
        KeybindPrimaryKey.NumPadEnter,
        KeybindPrimaryKey.NumPadDecimal,
        KeybindPrimaryKey.PrintScreen,
    ];

    public static TheoryData<KeybindPrimaryKey> MappedKeys =>
        new(
            Enum.GetValues<KeybindPrimaryKey>()
                .Where(key => key != KeybindPrimaryKey.None)
                .Except(KeysWithoutUniqueVirtualKey)
        );

    public static TheoryData<KeybindPrimaryKey> UnmappedKeys => new(KeysWithoutUniqueVirtualKey);

    [Theory]
    [MemberData(nameof(MappedKeys))]
    public void TryMap_ReturnsTheVirtualKeyTheHookResolvesToTheSameKey(KeybindPrimaryKey key)
    {
        Assert.True(
            WindowsHotkeyMapper.TryMap(
                new KeyCombination { Key = key },
                out _,
                out uint virtualKeyCode
            )
        );

        GlobalKeyEventArgs keyEvent = GlobalKeyboardEventMapper.FromWindows(
            virtualKeyCode,
            keyName: null,
            GlobalKeyState.Down,
            isRepeat: false
        );
        Assert.True(
            GlobalKeyEventKeyResolver.TryResolve(keyEvent, out ResolvedGlobalKeyEvent resolved)
        );
        Assert.Null(resolved.Modifier);
        Assert.Equal(key, resolved.PrimaryKey);
    }

    [Theory]
    [MemberData(nameof(UnmappedKeys))]
    public void TryMap_LeavesKeysWithoutAUniqueVirtualKeyToTheHook(KeybindPrimaryKey key)
    {
        Assert.False(WindowsHotkeyMapper.TryMap(new KeyCombination { Key = key }, out _, out _));
    }

    [Fact]
    public void TryMap_ReturnsFalseForAMissingKey()
    {
        Assert.False(
            WindowsHotkeyMapper.TryMap(
                new KeyCombination { Ctrl = true, Key = KeybindPrimaryKey.None },
                out _,
                out _
            )
        );
    }

    [Theory]
    [InlineData(false, false, false, false, 0x0u)]
    [InlineData(false, true, false, false, 0x1u)]
    [InlineData(true, false, false, false, 0x2u)]
    [InlineData(false, false, true, false, 0x4u)]
    [InlineData(false, false, false, true, 0x8u)]
    [InlineData(true, true, true, true, 0xFu)]
    public void TryMap_ConvertsModifiers(
        bool ctrl,
        bool alt,
        bool shift,
        bool meta,
        uint expectedModifiers
    )
    {
        var combination = new KeyCombination
        {
            Ctrl = ctrl,
            Alt = alt,
            Shift = shift,
            Meta = meta,
            Key = KeybindPrimaryKey.Tab,
        };

        Assert.True(
            WindowsHotkeyMapper.TryMap(combination, out uint modifiers, out uint virtualKey)
        );
        Assert.Equal(expectedModifiers, modifiers);
        Assert.Equal(0x09u, virtualKey);
    }
}
