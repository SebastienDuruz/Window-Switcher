using System.Runtime.InteropServices;

namespace WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;

/// <summary>
/// XKB entry points of libX11 used to read the keyboard layout.
/// </summary>
internal static class X11KeyboardNative
{
    public const uint UseCoreKeyboard = 0x0100;
    public const uint StateNotify = 2;
    public const nuint NewKeyboardNotifyMask = 1 << 0;
    public const nuint MapNotifyMask = 1 << 1;
    public const nuint GroupStateMask = 1 << 4;
    public const int Success = 0;

    /// <summary>
    /// X11 key codes are evdev codes shifted by 8.
    /// </summary>
    public const int EvdevKeycodeOffset = 8;

    /// <summary>
    /// Size of the <c>XEvent</c> union on 64-bit platforms (24 longs).
    /// </summary>
    public const int XEventSize = 192;

    private const int XkbMajorVersion = 1;
    private const int XkbMinorVersion = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct XkbState
    {
        public byte Group;
        public byte LockedGroup;
        public ushort BaseGroup;
        public ushort LatchedGroup;
        public byte Mods;
        public byte BaseMods;
        public byte LatchedMods;
        public byte LockedMods;
        public byte CompatState;
        public byte GrabMods;
        public byte CompatGrabMods;
        public byte LookupMods;
        public byte CompatLookupMods;
        public ushort PointerButtons;
    }

    public static bool QueryExtension(IntPtr display)
    {
        int major = XkbMajorVersion;
        int minor = XkbMinorVersion;
        return XkbQueryExtension(display, out _, out _, out _, ref major, ref minor);
    }

    [DllImport("libX11.so.6")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool XkbQueryExtension(
        IntPtr display,
        out int opcode,
        out int eventBase,
        out int errorBase,
        ref int major,
        ref int minor
    );

    [DllImport("libX11.so.6")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool XkbSelectEvents(
        IntPtr display,
        uint deviceSpec,
        nuint bitsToChange,
        nuint valuesForBits
    );

    [DllImport("libX11.so.6")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool XkbSelectEventDetails(
        IntPtr display,
        uint deviceSpec,
        uint eventType,
        nuint bitsToChange,
        nuint valuesForBits
    );

    [DllImport("libX11.so.6")]
    public static extern int XkbGetState(IntPtr display, uint deviceSpec, out XkbState state);

    [DllImport("libX11.so.6")]
    public static extern nuint XkbKeycodeToKeysym(
        IntPtr display,
        byte keycode,
        int group,
        int level
    );

    [DllImport("libX11.so.6")]
    public static extern int XPending(IntPtr display);

    [DllImport("libX11.so.6")]
    public static extern int XNextEvent(IntPtr display, IntPtr eventReturn);
}
