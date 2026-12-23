namespace Saldo.Presentation.Charts;

/// <summary>One slice: its share of the whole (0–1), and the text a hover and the legend show.</summary>
public sealed record DonutSlice(string Name, string Color, double Share, string ToolTip, string Amount, string Percent)
{
    // What a screen reader says for the item; a record's own text would be its field list.
    public override string ToString() => ToolTip;
}
