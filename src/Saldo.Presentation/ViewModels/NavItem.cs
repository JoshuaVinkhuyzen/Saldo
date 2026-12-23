using Saldo.Presentation.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Saldo.Presentation.ViewModels;

/// <summary>One entry in the sidebar. <see cref="Target"/> is the view model it switches to.</summary>
public partial class NavItem : ObservableObject
{
    private readonly string _englishLabel;

    public NavItem(string label, string pageKey, ObservableObject target)
    {
        _englishLabel = label;
        PageKey = pageKey;
        Target = target;
        Loc.Changed += (_, _) => OnPropertyChanged(nameof(Label));
    }

    /// <summary>The label in the current language.</summary>
    public string Label => Loc.T(_englishLabel);

    /// <summary>The page's name for guides ("Ledger", "EmergencyFund"), whatever the language.</summary>
    public string PageKey { get; }

    public ObservableObject Target { get; }

    [ObservableProperty]
    private bool _isSelected;

    // What a screen reader announces for the item, rather than the class name.
    public override string ToString() => Label;
}
