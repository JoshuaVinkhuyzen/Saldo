using Saldo.Presentation.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

/// <summary>A dialog that closes itself with a result: saved (true) or cancelled (false).</summary>
public interface IClosableDialog
{
    event EventHandler<bool>? RequestClose;

    /// <summary>
    /// Esc, or a phone's Back, asks to leave: true lets the dialog close as a cancel. The
    /// first-time setup goes back a step instead, and says false.
    /// </summary>
    bool OnDismiss() => true;
}

/// <summary>A choice between a few named things, shown as pills: which portfolio a new holding goes under.</summary>
public sealed record NameOption(int Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The "New category", "New subcategory" and "New holding" dialog: a name and, for a category
/// only, a colour; for a holding, which portfolio it belongs to when that is not already clear.
/// What creating means is passed in, so the dialog knows nothing of categories; when the creator
/// fails — a name already taken, say — its message is shown in the dialog rather than closing it.
/// </summary>
public partial class NewNameViewModel : ObservableObject, IClosableDialog
{
    private readonly Func<string, string?, Task> _create;

    public event EventHandler<bool>? RequestClose;

    public NewNameViewModel(string title, string? context, Func<string, string?, Task> create,
        IReadOnlyList<string>? colors = null, string? initialColor = null)
    {
        Title = title;
        Context = context;
        _create = create;
        Colors = colors ?? [];
        _selectedColor = initialColor ?? Colors.FirstOrDefault();
    }

    public string Title { get; }

    /// <summary>"Under Car" for a subcategory; null for a category.</summary>
    public string? Context { get; }

    public IReadOnlyList<string> Colors { get; }

    public bool ShowsColors => Colors.Count > 0;

    /// <summary>Where the new thing goes, when there is a choice: Investment or Pension for a holding.</summary>
    public IReadOnlyList<NameOption> Parents { get; init; } = [];

    public bool ShowsParents => Parents.Count > 1;

    [ObservableProperty]
    private NameOption? _selectedParent;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name = string.Empty;

    [ObservableProperty]
    private string? _selectedColor;

    [ObservableProperty]
    private string? _errorMessage;

    private bool CanSave() => !string.IsNullOrWhiteSpace(Name);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        try
        {
            await _create(Name.Trim(), ShowsColors ? SelectedColor : null);
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
