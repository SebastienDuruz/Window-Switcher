using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Abstractions;

/// <summary>
/// Keyboard listener that can also register shortcuts with the operating system hotkey service.
/// On Windows, a shortcut reported by that service gives the application the right to move the
/// foreground window, which a shortcut swallowed by the keyboard hook does not.
/// </summary>
internal interface INativeHotkeySource
{
    /// <summary>
    /// Raised when a registered hotkey is pressed, with the combination that was registered.
    /// </summary>
    event EventHandler<KeyCombination>? HotkeyPressed;

    /// <summary>
    /// Replaces the shortcuts to register. Registration happens asynchronously on the listener
    /// thread; a combination the system refuses stays handled by the keyboard hook.
    /// </summary>
    /// <param name="combinations">Every shortcut that should be registered.</param>
    void SetHotkeys(IReadOnlyCollection<KeyCombination> combinations);

    /// <summary>
    /// Returns whether a combination is currently registered with the system.
    /// </summary>
    bool IsHotkeyRegistered(KeyCombination combination);
}
