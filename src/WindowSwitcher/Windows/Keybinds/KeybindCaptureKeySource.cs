namespace WindowSwitcher.Windows.Keybinds;

/// <summary>
/// Which Avalonia key a captured shortcut is read from. It must match how the platform listener
/// identifies keys, or the shortcut fires on another key than the one pressed during capture.
/// </summary>
internal enum KeybindCaptureKeySource
{
    /// <summary>
    /// Key position, named after the US layout (<c>PhysicalKey</c>). Linux reads evdev codes,
    /// which are positions too.
    /// </summary>
    PhysicalKey,

    /// <summary>
    /// Key produced by the current keyboard layout (<c>Key</c>). Windows matches virtual key codes,
    /// which follow the layout: on a QWERTZ keyboard the key labelled Y sends <c>VK_Y</c>.
    /// </summary>
    LogicalKey,
}
