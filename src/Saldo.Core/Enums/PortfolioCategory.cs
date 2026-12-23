namespace Saldo.Core.Enums;

/// <summary>
/// Marks a category as feeding the investment, pension or debt tracking, instead of relying on
/// matching the category's display name. Exactly one category carries each role: the three
/// built-in categories seeded by <c>ICategoryService.EnsureFixedCategoriesAsync</c>. They cannot be
/// deleted or archived, and no other category can take a role — separate brokers, funds and
/// debts are subcategories of the built-in one.
/// <para>
/// Investment and Pension are <b>portfolios</b> (see <see cref="PortfolioCategoryExtensions.IsPortfolio"/>);
/// Debt is not, and every rule written for "a portfolio" must say which it means.
/// </para>
/// </summary>
public enum PortfolioCategory
{
    None = 0,
    Investment = 1,

    /// <summary>Retirement savings. Stored as 2, which it was when this was called Retirement.</summary>
    Pension = 2,

    /// <summary>Money owed: each debt (a student loan, a car loan, a mortgage) is a subcategory. Since 0.4.0.</summary>
    Debt = 3,
}

public static class PortfolioCategoryExtensions
{
    /// <summary>Investment or Pension: money put aside, valued, and projected to grow. Not Debt.</summary>
    public static bool IsPortfolio(this PortfolioCategory role) => role is PortfolioCategory.Investment or PortfolioCategory.Pension;
}
