using System.ComponentModel;
using Avalonia.Controls;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views.Dialogs;

public partial class LicencesDialog : UserControl
{
    public LicencesDialog()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is LicencesViewModel licences)
            {
                licences.PropertyChanged += OnChanged;
            }
        };
    }

    // Another text starts at its top, not where the last one was left.
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LicencesViewModel.Paragraphs))
        {
            Scroller.ScrollToHome();
        }
    }
}
