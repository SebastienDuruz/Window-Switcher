using WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using Xunit;

namespace WindowSwitcher.Tests.Platform.Keybinds;

/// <summary>
/// Builds layouts from small fake XKB keymaps. A key absent from a keymap has no keysym.
/// Non-ASCII keysyms only need to be outside the ASCII range, so their values are arbitrary.
/// </summary>
public sealed class KeyboardLayoutTableTests
{
    private const uint SharpS = 0xDF;
    private const uint Degree = 0xB0;
    private const uint CyrillicShortI = 0x6CA;
    private const uint CyrillicEf = 0x6C6;

    [Fact]
    public void UsLayout_KeepsEveryPositionName()
    {
        foreach (KeybindPrimaryKey key in Enum.GetValues<KeybindPrimaryKey>())
            Assert.Equal(key, KeyboardLayoutTable.UsLayout.Resolve(new KeyboardPosition(key)));
    }

    [Fact]
    public void KeymapWithoutKeysyms_KeepsTheUsNames()
    {
        KeyboardLayoutTable table = KeyboardLayoutTable.FromKeysyms((_, _, _) => 0, group: 0);

        foreach (KeybindPrimaryKey position in KeyboardLayoutPositions.ScanCodes.Keys)
            Assert.Equal(position, table.Resolve(new KeyboardPosition(position)));
    }

    [Fact]
    public void Qwertz_NamesKeysAfterTheirLabels()
    {
        KeyboardLayoutTable table = new FakeKeymap()
            .Key(0, KeybindPrimaryKey.Y, 'z', 'Z')
            .Key(0, KeybindPrimaryKey.Z, 'y', 'Y')
            .Key(0, KeybindPrimaryKey.Slash, '-', '_')
            .Key(0, KeybindPrimaryKey.Minus, SharpS, '?')
            .Build(group: 0);

        Assert.Equal(KeybindPrimaryKey.Z, Resolve(table, KeybindPrimaryKey.Y));
        Assert.Equal(KeybindPrimaryKey.Y, Resolve(table, KeybindPrimaryKey.Z));
        Assert.Equal(KeybindPrimaryKey.Minus, Resolve(table, KeybindPrimaryKey.Slash));
        // ß has no name, and Minus already names the key labelled "-".
        Assert.Equal(KeybindPrimaryKey.None, Resolve(table, KeybindPrimaryKey.Minus));
    }

    [Fact]
    public void Azerty_UsesLettersThenShiftedDigitsThenPunctuation()
    {
        KeyboardLayoutTable table = new FakeKeymap()
            .Key(0, KeybindPrimaryKey.Q, 'a', 'A')
            .Key(0, KeybindPrimaryKey.A, 'q', 'Q')
            .Key(0, KeybindPrimaryKey.Semicolon, 'm', 'M')
            .Key(0, KeybindPrimaryKey.M, ',', '?')
            .Key(0, KeybindPrimaryKey.D1, '&', '1')
            .Key(0, KeybindPrimaryKey.D6, '-', '6')
            .Key(0, KeybindPrimaryKey.Minus, ')', Degree)
            .Build(group: 0);

        Assert.Equal(KeybindPrimaryKey.A, Resolve(table, KeybindPrimaryKey.Q));
        Assert.Equal(KeybindPrimaryKey.Q, Resolve(table, KeybindPrimaryKey.A));
        Assert.Equal(KeybindPrimaryKey.M, Resolve(table, KeybindPrimaryKey.Semicolon));
        Assert.Equal(KeybindPrimaryKey.Comma, Resolve(table, KeybindPrimaryKey.M));
        Assert.Equal(KeybindPrimaryKey.D1, Resolve(table, KeybindPrimaryKey.D1));
        Assert.Equal(KeybindPrimaryKey.D6, Resolve(table, KeybindPrimaryKey.D6));
        // ")" has no name, and no other key of this keymap produces "-" first.
        Assert.Equal(KeybindPrimaryKey.Minus, Resolve(table, KeybindPrimaryKey.Minus));
    }

    [Fact]
    public void NonLatinGroup_TakesLettersFromAnotherGroup()
    {
        KeyboardLayoutTable table = new FakeKeymap()
            .Key(0, KeybindPrimaryKey.Q, CyrillicShortI, CyrillicShortI)
            .Key(1, KeybindPrimaryKey.Q, 'q', 'Q')
            .Key(0, KeybindPrimaryKey.A, CyrillicEf, CyrillicEf)
            .Key(1, KeybindPrimaryKey.A, 'a', 'A')
            .Key(0, KeybindPrimaryKey.D1, '1', '!')
            .Build(group: 0);

        Assert.Equal(KeybindPrimaryKey.Q, Resolve(table, KeybindPrimaryKey.Q));
        Assert.Equal(KeybindPrimaryKey.A, Resolve(table, KeybindPrimaryKey.A));
        Assert.Equal(KeybindPrimaryKey.D1, Resolve(table, KeybindPrimaryKey.D1));
    }

    [Theory]
    [InlineData(0, KeybindPrimaryKey.Y)]
    [InlineData(1, KeybindPrimaryKey.Z)]
    public void Group_SelectsTheLayout(int group, KeybindPrimaryKey expected)
    {
        KeyboardLayoutTable table = new FakeKeymap()
            .Key(0, KeybindPrimaryKey.Y, 'y', 'Y')
            .Key(1, KeybindPrimaryKey.Y, 'z', 'Z')
            .Build(group);

        Assert.Equal(expected, Resolve(table, KeybindPrimaryKey.Y));
    }

    [Theory]
    [InlineData(KeybindPrimaryKey.F5)]
    [InlineData(KeybindPrimaryKey.NumPad1)]
    [InlineData(KeybindPrimaryKey.Enter)]
    [InlineData(KeybindPrimaryKey.Space)]
    public void PositionsOutsideTheAlphanumericBlock_KeepTheirName(KeybindPrimaryKey position)
    {
        KeyboardLayoutTable table = KeyboardLayoutTable.FromKeysyms((_, _, _) => 'x', group: 0);

        Assert.Equal(position, Resolve(table, position));
    }

    private static KeybindPrimaryKey Resolve(KeyboardLayoutTable table, KeybindPrimaryKey position)
    {
        return table.Resolve(new KeyboardPosition(position));
    }

    private sealed class FakeKeymap
    {
        private readonly Dictionary<(int ScanCode, int Group, int Level), uint> _keysyms = [];

        public FakeKeymap Key(int group, KeybindPrimaryKey position, uint unshifted, uint shifted)
        {
            int scanCode = KeyboardLayoutPositions.ScanCodes[position];
            _keysyms[(scanCode, group, 0)] = unshifted;
            _keysyms[(scanCode, group, 1)] = shifted;
            return this;
        }

        public KeyboardLayoutTable Build(int group)
        {
            return KeyboardLayoutTable.FromKeysyms(
                (scanCode, keyGroup, level) =>
                    _keysyms.GetValueOrDefault((scanCode, keyGroup, level)),
                group
            );
        }
    }
}
