using Avalonia.Controls;
using Avalonia.Interactivity;
using Saldo.UI.Controls;

namespace Saldo.UI.Views.Dialogs;

public partial class BugReportDialog : UserControl
{
    public BugReportDialog() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FirstField.Focus(TitleBox);
    }
}
