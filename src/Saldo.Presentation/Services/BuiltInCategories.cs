using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;

namespace Saldo.Presentation.Services;

/// <summary>
/// The built-in Investment, Pension and Debt categories, made sure of before the first page loads.
/// <para>
/// This runs after the first-time setup has closed, however it was closed, so a new ledger gets
/// them <b>created</b> in the language chosen there, rather than in Windows' language and renamed
/// afterwards. An existing ledger keeps whatever its built-ins are called; this only repairs
/// what is missing (see <see cref="ICategoryService.EnsureFixedCategoriesAsync"/>).
/// </para>
/// </summary>
public static class BuiltInCategories
{
    public static async Task EnsureAsync(ICategoryService categories)
    {
        var before = (await categories.GetPortfolioCategoriesAsync())
            .Concat(await categories.GetPortfolioCategoriesAsync(PortfolioCategory.Debt))
            .ToList();
        await categories.EnsureFixedCategoriesAsync(Loc.T("Investment"), Loc.T("Pension"), Loc.T("Debt"));

        // The page behind the setup may already have loaded without them. An existing ledger
        // gets Debt this way on its first start with 0.4.0.
        if (before.Count < 3 || before.Any(c => c.IsArchived))
        {
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
        }
    }
}
