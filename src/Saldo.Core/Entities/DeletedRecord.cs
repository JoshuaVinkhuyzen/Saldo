namespace Saldo.Core.Entities;

/// <summary>
/// A note that a row was removed for good: which one (<see cref="Uid"/>), from where
/// (<see cref="Kind"/>, the table) and when. Without it, a copy of the database that still has
/// the row could not tell "deleted there" from "never seen there".
/// </summary>
public class DeletedRecord
{
    public int Id { get; set; }

    public Guid Uid { get; set; }

    public required string Kind { get; set; }

    public DateTime DeletedUtc { get; set; }
}
