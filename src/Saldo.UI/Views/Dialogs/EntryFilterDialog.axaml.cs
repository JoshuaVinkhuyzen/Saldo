using Avalonia.Controls;

namespace Saldo.UI.Views.Dialogs;

public partial class EntryFilterDialog : UserControl
{
    public EntryFilterDialog()
    {
        InitializeComponent();

        // The list keeps the height it had when the search began: shrinking to what is found, it
        // made the dialog smaller with every letter, and the search box moved under the typing.
        CategorySearch.GotFocus += (_, _) => CategoryList.MinHeight = Math.Max(CategoryList.MinHeight, CategoryList.Bounds.Height);
    }
}
