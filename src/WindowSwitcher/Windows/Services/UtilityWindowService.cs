using System;
using Avalonia.Controls;
using WindowSwitcher.Lib.Data;

namespace WindowSwitcher.Windows.Services;

internal sealed class UtilityWindowService
{
    public bool HandleClosing(
        Window window,
        WindowClosingEventArgs e,
        bool hideWhenCanceled = true,
        bool hideWhenAllowed = false
    )
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(e);

        // Avalonia asks owned windows first when their owner closes; canceling here
        // would cancel the owner's close too, so the user would have to click twice.
        bool ownerIsClosing = e.CloseReason == WindowCloseReason.OwnerWindowClosing;
        e.Cancel = !StaticData.AppClosing && !ownerIsClosing;
        if ((e.Cancel && hideWhenCanceled) || (!e.Cancel && hideWhenAllowed))
            window.Hide();

        return e.Cancel;
    }
}
