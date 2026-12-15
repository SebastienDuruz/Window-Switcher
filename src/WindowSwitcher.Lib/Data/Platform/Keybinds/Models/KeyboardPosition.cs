namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Models;

/// <summary>
/// Physical key position, named after the key that the US layout puts there. A position is not a
/// shortcut key: <see cref="Abstractions.IKeyboardLayout.Resolve"/> turns it into the key of the
/// active layout.
/// </summary>
/// <param name="UsLayoutKey">Key that the US layout produces at this position.</param>
public readonly record struct KeyboardPosition(KeybindPrimaryKey UsLayoutKey);
