using Avalonia.Controls;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.ViewModels;
using Saldo.UI.Controls;
using Saldo.UI.Views.Dialogs;

namespace Saldo.UI.Services;

/// <summary>
/// Shows each dialog as a card over the page, not as a window of its own: a phone has no windows,
/// and one way for both keeps the dialogs alike. The view model never knows the difference — it
/// is awaited, as <see cref="IDialogService"/> has always asked.
/// </summary>
/// <param name="layer">Where dialogs are shown: the shell's top layer.</param>
/// <param name="beforeShow">Makes sure there is something to show the dialog in (at startup the window may not be up yet).</param>
public sealed class DialogService(DialogLayer layer, Action beforeShow) : IDialogService
{
    // Which view draws which dialog.
    private static readonly Dictionary<Type, Func<Control>> Views = new()
    {
        [typeof(MessageViewModel)] = () => new MessageDialog(),
        [typeof(RestoreBackupViewModel)] = () => new RestoreBackupDialog(),
        [typeof(EntryEditViewModel)] = () => new EntryEditDialog(),
        [typeof(EntryFilterViewModel)] = () => new EntryFilterDialog(),
        [typeof(ValuationEditViewModel)] = () => new ValuationEditDialog(),
        [typeof(DebtEditViewModel)] = () => new DebtEditDialog(),
        [typeof(DebtBalanceEditViewModel)] = () => new DebtBalanceEditDialog(),
        [typeof(StartingBalanceEditViewModel)] = () => new StartingBalanceEditDialog(),
        [typeof(ChangeDatesViewModel)] = () => new ChangeDatesDialog(),
        [typeof(BalanceCheckEditViewModel)] = () => new BalanceCheckEditDialog(),
        [typeof(BalanceChecksViewModel)] = () => new BalanceChecksDialog(),
        [typeof(CurrencyChangeViewModel)] = () => new CurrencyChangeDialog(),
        [typeof(NewNameViewModel)] = () => new NewNameDialog(),
        [typeof(BugReportViewModel)] = () => new BugReportDialog(),
        [typeof(LicencesViewModel)] = () => new LicencesDialog(),
        [typeof(GuideChooserViewModel)] = () => new GuideChooserDialog(),
        [typeof(WelcomeViewModel)] = () => new WelcomeDialog(),
        [typeof(ImportViewModel)] = () => new ImportDialog(),
        [typeof(CloudPassphraseViewModel)] = () => new CloudPassphraseDialog(),
        [typeof(ServerSignInViewModel)] = () => new ServerSignInDialog(),
        [typeof(CloudRestoreViewModel)] = () => new CloudRestoreDialog(),
        [typeof(SyncConflictsViewModel)] = () => new SyncConflictsDialog(),
        [typeof(SyncJoinViewModel)] = () => new SyncJoinDialog(),
    };

    public bool IsDialogOpen => layer.HasDialog;

    public async Task<bool> ShowAsync(IClosableDialog viewModel)
    {
        if (!Views.TryGetValue(viewModel.GetType(), out var create))
        {
            throw new InvalidOperationException($"No dialog is registered for {viewModel.GetType().Name}.");
        }

        beforeShow();

        var view = create();
        view.DataContext = viewModel;

        var closed = new TaskCompletionSource<bool>();
        void OnRequestClose(object? sender, bool result) => closed.TrySetResult(result);

        viewModel.RequestClose += OnRequestClose;
        layer.Push(view, () =>
        {
            if (viewModel.OnDismiss())
            {
                closed.TrySetResult(false);
            }
        });
        try
        {
            return await closed.Task;
        }
        finally
        {
            viewModel.RequestClose -= OnRequestClose;
            layer.Remove(view);
        }
    }

    public Task ShowMessageAsync(string title, string message) =>
        ShowAsync(new MessageViewModel(title, message, Loc.T("OK"), null));

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, string? cancelText = null) =>
        ShowAsync(new MessageViewModel(title, message, confirmText, cancelText ?? Loc.T("Cancel")));
}
