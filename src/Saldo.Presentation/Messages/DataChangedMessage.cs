namespace Saldo.Presentation.Messages;

/// <summary>What kind of stored data changed.</summary>
public enum DataKind
{
    /// <summary>An entry was added, changed, deleted or restored.</summary>
    Entries,

    /// <summary>A category or subcategory was added, renamed, recoloured, archived, restored or deleted.</summary>
    Categories,

    /// <summary>A valuation was added, changed or deleted.</summary>
    Valuations,

    /// <summary>How things are written changed: the amount and date formats, or the language.</summary>
    Formats,
}

/// <summary>
/// Sent whenever stored data changes. The page on screen reloads at once; the others only note
/// that they are out of date and reload when they are next shown (see
/// <see cref="ViewModels.PageViewModel"/>) — every change used to reload all four pages, shown or not.
/// </summary>
public sealed record DataChangedMessage(DataKind Kind);
