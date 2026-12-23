using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Saldo.Presentation.Services;

/// <summary>
/// A list a table binds to whose whole contents can be swapped in one go. Clearing and re-adding
/// row by row tells the table about every single row; replacing the list itself makes a grid
/// forget how it was sorted. <see cref="ReplaceAll"/> announces one change, and the grid keeps
/// its sort.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
