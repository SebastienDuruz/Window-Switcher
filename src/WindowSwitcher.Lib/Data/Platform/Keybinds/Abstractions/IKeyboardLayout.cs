using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;

/// <summary>
/// Active keyboard layout of the session. Shortcut capture and the global listeners name keys
/// through it, so a shortcut is the key that carries its name on the user's layout, on every
/// platform.
/// </summary>
public interface IKeyboardLayout
{
    /// <summary>
    /// Returns the key that the active layout produces at <paramref name="position"/>.
    /// </summary>
    /// <param name="position">Physical position of the key.</param>
    /// <returns>
    /// The layout key, or <see cref="KeybindPrimaryKey.None"/> when the key at that position
    /// cannot be named without clashing with another key of the layout.
    /// </returns>
    KeybindPrimaryKey Resolve(KeyboardPosition position);
}
