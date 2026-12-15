using Avalonia.Input;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.ViewModels;
using WindowSwitcher.Windows.Keybinds;
using Xunit;

namespace WindowSwitcher.Tests.Windows;

public sealed class AvaloniaKeybindCaptureMapperTests
{
    [Fact]
    public void EveryPrimaryKey_CanBeCapturedFromAPhysicalKey()
    {
        HashSet<KeybindPrimaryKey> captured = Enum.GetValues<PhysicalKey>()
            .Select(physicalKey =>
                AvaloniaKeybindCaptureMapper.Create(
                    Key.None,
                    physicalKey,
                    keySymbol: null,
                    KeyModifiers.None,
                    KeybindCaptureKeySource.PhysicalKey
                )
            )
            .Where(result => result.Succeeded)
            .Select(result => result.Combination!.Key)
            .ToHashSet();

        KeybindPrimaryKey[] missing = Enum.GetValues<KeybindPrimaryKey>()
            .Where(key => key != KeybindPrimaryKey.None && !captured.Contains(key))
            .ToArray();
        Assert.Empty(missing);
    }

    [Fact]
    public void EveryPrimaryKeyExceptKeypadEnter_CanBeCapturedFromALogicalKey()
    {
        HashSet<KeybindPrimaryKey> captured = Enum.GetValues<Key>()
            .Select(key =>
                AvaloniaKeybindCaptureMapper.Create(
                    key,
                    PhysicalKey.None,
                    keySymbol: null,
                    KeyModifiers.None,
                    KeybindCaptureKeySource.LogicalKey
                )
            )
            .Where(result => result.Succeeded)
            .Select(result => result.Combination!.Key)
            .ToHashSet();

        // Avalonia reports both Enter keys as Key.Enter, so keypad Enter is captured as Enter.
        KeybindPrimaryKey[] missing = Enum.GetValues<KeybindPrimaryKey>()
            .Where(key =>
                key is not (KeybindPrimaryKey.None or KeybindPrimaryKey.NumPadEnter)
                && !captured.Contains(key)
            )
            .ToArray();
        Assert.Empty(missing);
    }

    [Fact]
    public void Create_WithLogicalKeySource_UsesTheLayoutKey()
    {
        // On a QWERTZ layout the key labelled Y sits at the US Z position and sends VK_Y.
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.Y,
            PhysicalKey.Z,
            keySymbol: "y",
            KeyModifiers.None,
            KeybindCaptureKeySource.LogicalKey
        );

        Assert.True(result.Succeeded);
        Assert.Equal(KeybindPrimaryKey.Y, result.Combination!.Key);
    }

    [Fact]
    public void Create_WithLogicalKeySource_DoesNotFallBackToPositionOrSymbol()
    {
        // Another key may own the virtual key code of that position or symbol on this layout.
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.Oem8,
            PhysicalKey.Backquote,
            keySymbol: "/",
            KeyModifiers.None,
            KeybindCaptureKeySource.LogicalKey
        );

        Assert.False(result.Succeeded);
        Assert.Equal("Unsupported key. Use any non-modifier keyboard key.", result.Message);
    }

    [Fact]
    public void Create_WithPhysicalKeySource_PrefersThePosition()
    {
        // On an AZERTY layout the physical Q position produces the logical A key; evdev reports
        // positions, so the Linux listener matches KEY_Q.
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.A,
            PhysicalKey.Q,
            keySymbol: "a",
            KeyModifiers.None,
            KeybindCaptureKeySource.PhysicalKey
        );

        Assert.True(result.Succeeded);
        Assert.Equal(KeybindPrimaryKey.Q, result.Combination!.Key);
    }

    [Fact]
    public void Create_WithPhysicalKeySource_FallsBackToLogicalKey_WhenPhysicalKeyIsUnknown()
    {
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.F5,
            PhysicalKey.None,
            keySymbol: null,
            KeyModifiers.None,
            KeybindCaptureKeySource.PhysicalKey
        );

        Assert.Equal(KeybindPrimaryKey.F5, result.Combination!.Key);
    }

    [Fact]
    public void Create_WithPhysicalKeySource_FallsBackToKeySymbol_WhenKeysAreNotRecognized()
    {
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.None,
            PhysicalKey.None,
            keySymbol: " / ",
            KeyModifiers.None,
            KeybindCaptureKeySource.PhysicalKey
        );

        Assert.Equal(KeybindPrimaryKey.Slash, result.Combination!.Key);
    }

    [Fact]
    public void Create_CopiesEveryModifier()
    {
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.K,
            PhysicalKey.K,
            keySymbol: "k",
            KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Meta,
            KeybindCaptureKeySource.PhysicalKey
        );

        KeyCombination combination = result.Combination!;
        Assert.True(combination.Ctrl);
        Assert.True(combination.Alt);
        Assert.True(combination.Shift);
        Assert.True(combination.Meta);
        Assert.Equal(KeybindPrimaryKey.K, combination.Key);
    }

    [Theory]
    [InlineData(Key.LeftCtrl, PhysicalKey.None)]
    [InlineData(Key.RWin, PhysicalKey.None)]
    [InlineData(Key.None, PhysicalKey.ShiftLeft)]
    [InlineData(Key.None, PhysicalKey.AltRight)]
    [InlineData(Key.A, PhysicalKey.MetaLeft)]
    public void Create_RejectsModifierOnlyKeys(Key key, PhysicalKey physicalKey)
    {
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            key,
            physicalKey,
            keySymbol: null,
            KeyModifiers.Control,
            KeybindCaptureKeySource.PhysicalKey
        );

        Assert.False(result.Succeeded);
        Assert.Null(result.Combination);
        Assert.Equal("A shortcut must contain a primary key.", result.Message);
    }

    [Fact]
    public void Create_RejectsUnsupportedKeys()
    {
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.VolumeUp,
            PhysicalKey.AudioVolumeUp,
            keySymbol: null,
            KeyModifiers.None,
            KeybindCaptureKeySource.PhysicalKey
        );

        Assert.False(result.Succeeded);
        Assert.Equal("Unsupported key. Use any non-modifier keyboard key.", result.Message);
    }
}
