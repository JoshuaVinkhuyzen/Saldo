using Avalonia.Controls;
using Avalonia.Threading;

namespace Saldo.UI.Controls;

/// <summary>
/// Where the typing starts when a dialog opens. With a mouse and keyboard, the first field takes
/// the focus, so typing can start at once. On a touch screen it does not (0.4.0): focus there
/// raises the on-screen keyboard, which would cover the dialog before it is even seen; a tap on
/// the field brings it up instead.
/// </summary>
public static class FirstField
{
    public static void Focus(TextBox box, bool selectAll = false)
    {
        if (App.Head?.IsTouch == true)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            if (selectAll)
            {
                box.SelectAll();
            }
        }, DispatcherPriority.Loaded);
    }
}
