using Avalonia.Input;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.ViewModels;
using WindowSwitcher.Windows.Keybinds;
using Xunit;

namespace WindowSwitcher.Tests.Windows;

public sealed class AvaloniaKeybindCaptureMapperTests
{
    private static readonly IKeyboardLayout UsLayout = KeyboardLayoutTable.UsLayout;

    [Fact]
    public void EveryPrimaryKey_CanBeCapturedFromAPhysicalKey()
    {
        HashSet<KeybindPrimaryKey> captured = Enum.GetValues<PhysicalKey>()
            .Select(physicalKey =>
                AvaloniaKeybindCaptureMapper.Create(
                    Key.None,
                    physicalKey,
                    KeyModifiers.None,
                    UsLayout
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
    public void Create_NamesThePositionThroughTheLayout()
    {
        // On a QWERTZ layout the key labelled Y sits at the US Z position.
        var qwertz = new FakeKeyboardLayout(
            (KeybindPrimaryKey.Z, KeybindPrimaryKey.Y),
            (KeybindPrimaryKey.Y, KeybindPrimaryKey.Z)
        );

        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.Y,
            PhysicalKey.Z,
            KeyModifiers.None,
            qwertz
        );

        Assert.True(result.Succeeded);
        Assert.Equal(KeybindPrimaryKey.Y, result.Combination!.Key);
    }

    [Fact]
    public void Create_RejectsAPosition_ThatTheLayoutCannotName()
    {
        var layout = new FakeKeyboardLayout((KeybindPrimaryKey.Minus, KeybindPrimaryKey.None));

        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.OemMinus,
            PhysicalKey.Minus,
            KeyModifiers.None,
            layout
        );

        Assert.False(result.Succeeded);
        Assert.Equal("Unsupported key. Use any non-modifier keyboard key.", result.Message);
    }

    [Fact]
    public void Create_FallsBackToTheLayoutKey_WhenThePositionIsUnknown()
    {
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.F5,
            PhysicalKey.None,
            KeyModifiers.None,
            new FakeKeyboardLayout()
        );

        Assert.Equal(KeybindPrimaryKey.F5, result.Combination!.Key);
    }

    [Fact]
    public void Create_CopiesEveryModifier()
    {
        KeybindCaptureResult result = AvaloniaKeybindCaptureMapper.Create(
            Key.K,
            PhysicalKey.K,
            KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Meta,
            UsLayout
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
            KeyModifiers.Control,
            UsLayout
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
            KeyModifiers.None,
            UsLayout
        );

        Assert.False(result.Succeeded);
        Assert.Equal("Unsupported key. Use any non-modifier keyboard key.", result.Message);
    }

    private sealed class FakeKeyboardLayout(
        params (KeybindPrimaryKey Position, KeybindPrimaryKey Key)[] keys
    ) : IKeyboardLayout
    {
        public KeybindPrimaryKey Resolve(KeyboardPosition position)
        {
            foreach ((KeybindPrimaryKey keyPosition, KeybindPrimaryKey key) in keys)
            {
                if (keyPosition == position.UsLayoutKey)
                    return key;
            }

            return position.UsLayoutKey;
        }
    }
}
