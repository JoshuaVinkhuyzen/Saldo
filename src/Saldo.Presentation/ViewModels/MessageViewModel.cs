using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// A message or a question in the app's own look: a title, a sentence or two, and one or two
/// buttons. It replaces the Windows message box, which ignored the theme and the language.
/// </summary>
public partial class MessageViewModel(string title, string message, string confirmText, string? cancelText) : IClosableDialog
{
    public event EventHandler<bool>? RequestClose;

    public string Title { get; } = title;

    public string Message { get; } = message;

    public string ConfirmText { get; } = confirmText;

    /// <summary>Null for a message with nothing to decide.</summary>
    public string? CancelText { get; } = cancelText;

    public bool HasCancel => CancelText is not null;

    [RelayCommand]
    private void Confirm() => RequestClose?.Invoke(this, true);

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
