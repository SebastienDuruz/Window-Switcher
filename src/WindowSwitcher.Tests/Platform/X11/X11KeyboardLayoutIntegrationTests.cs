using System.Runtime.Versioning;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Layouts;
using WindowSwitcher.Lib.Data.Platform.Keybinds.Models;
using Xunit;

namespace WindowSwitcher.Tests.Platform.X11;

[Trait("Category", "Integration")]
[SupportedOSPlatform("linux")]
public sealed class X11KeyboardLayoutIntegrationTests
{
    [Fact]
    public void Create_ReadsTheServerKeymap()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux()
                && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")),
            "Requires an X11 server (DISPLAY), for example Xvfb."
        );

        using X11KeyboardLayout layout = X11KeyboardLayout.Create(
            followActiveGroup: true,
            Serilog.Core.Logger.None
        );

        // Whatever the layout, the key at the US A position carries a Latin letter.
        KeybindPrimaryKey key = layout.Resolve(new KeyboardPosition(KeybindPrimaryKey.A));
        Assert.InRange(key, KeybindPrimaryKey.A, KeybindPrimaryKey.Z);
        Assert.Equal(
            KeybindPrimaryKey.F5,
            layout.Resolve(new KeyboardPosition(KeybindPrimaryKey.F5))
        );
    }
}
