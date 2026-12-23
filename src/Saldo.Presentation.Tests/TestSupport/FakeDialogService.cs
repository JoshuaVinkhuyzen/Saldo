using Saldo.Presentation.Services;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests.TestSupport;

/// <summary>A question a view model asked through <see cref="IDialogService.ConfirmAsync"/>.</summary>
public sealed record AskedQuestion(string Title, string Message, string ConfirmText, string? CancelText);

/// <summary>
/// Dialogs without a screen: a test says beforehand what the user would answer, and reads back
/// afterwards what was asked and shown.
/// </summary>
public sealed class FakeDialogService : IDialogService
{
    /// <summary>What "the user" answers to every question. No, until a test says otherwise.</summary>
    public bool ConfirmAnswer { get; set; }

    /// <summary>
    /// What happens when a dialog is shown: a test fills the dialog's view model in and says
    /// whether it was closed with "done". Without one, every dialog is cancelled.
    /// </summary>
    public Func<IClosableDialog, Task<bool>>? OnShow { get; set; }

    /// <summary>Whether "a dialog is up", for the shortcuts that refuse to open another.</summary>
    public bool IsDialogOpen { get; set; }

    public List<AskedQuestion> Questions { get; } = [];

    public List<(string Title, string Message)> Messages { get; } = [];

    public List<IClosableDialog> Shown { get; } = [];

    public Task<bool> ShowAsync(IClosableDialog viewModel)
    {
        Shown.Add(viewModel);
        return OnShow is null ? Task.FromResult(false) : OnShow(viewModel);
    }

    public Task ShowMessageAsync(string title, string message)
    {
        Messages.Add((title, message));
        return Task.CompletedTask;
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, string? cancelText = null)
    {
        Questions.Add(new AskedQuestion(title, message, confirmText, cancelText));
        return Task.FromResult(ConfirmAnswer);
    }
}
