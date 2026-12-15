using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Utilities;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Runtime;

internal sealed class KeybindFilterCatalogSnapshot
{
    private static readonly KeybindFilterCatalogSnapshot EmptySnapshot = new(
        new KeybindCatalog(
            [],
            new Dictionary<string, WindowKeybindTargetConfig>(StringComparer.Ordinal),
            new Dictionary<KeyCombination, string>()
        )
    );
    private readonly KeybindCatalog _catalog;

    private KeybindFilterCatalogSnapshot(KeybindCatalog catalog)
    {
        _catalog = catalog;
    }

    public static KeybindFilterCatalogSnapshot Empty => EmptySnapshot;

    public static KeybindFilterCatalogSnapshot Create(
        IReadOnlyCollection<WindowKeybindTargetConfig> targets
    )
    {
        ArgumentNullException.ThrowIfNull(targets);

        return new KeybindFilterCatalogSnapshot(KeybindCatalogBuilder.Build(targets));
    }

    public IReadOnlyCollection<KeyCombination> GetCombinations()
    {
        return _catalog.GetCombinations();
    }

    /// <summary>
    /// Finds the target of a pressed combination. Both Enter keys trigger a shortcut bound to
    /// either of them: Windows captures keypad Enter as Enter, while older captures and Linux
    /// store <see cref="KeybindPrimaryKey.NumPadEnter"/>. An exact binding wins.
    /// </summary>
    public bool TryResolveTarget(KeyCombination combination, out string targetId)
    {
        if (_catalog.TryResolveTarget(combination, out targetId))
            return true;

        KeybindPrimaryKey otherEnterKey = combination.Key switch
        {
            KeybindPrimaryKey.Enter => KeybindPrimaryKey.NumPadEnter,
            KeybindPrimaryKey.NumPadEnter => KeybindPrimaryKey.Enter,
            _ => KeybindPrimaryKey.None,
        };
        if (otherEnterKey == KeybindPrimaryKey.None)
            return false;

        KeyCombination otherEnterCombination = KeyCombinationParser.Normalize(combination);
        otherEnterCombination.Key = otherEnterKey;
        return _catalog.TryResolveTarget(otherEnterCombination, out targetId);
    }
}
