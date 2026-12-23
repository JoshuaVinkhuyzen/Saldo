using System.ComponentModel;
using Avalonia.Controls;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views.Dialogs;

public partial class WelcomeDialog : UserControl
{
    private WelcomeViewModel? _setup;

    public WelcomeDialog() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_setup is not null)
        {
            _setup.PropertyChanged -= OnSetupChanged;
        }

        _setup = DataContext as WelcomeViewModel;
        if (_setup is not null)
        {
            _setup.PropertyChanged += OnSetupChanged;
        }
    }

    // Each step begins at its top, however far down the one before was scrolled.
    private void OnSetupChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WelcomeViewModel.Step))
        {
            StepScroll.ScrollToHome();
        }
    }
}
