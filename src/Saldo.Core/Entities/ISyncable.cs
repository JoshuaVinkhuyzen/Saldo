namespace Saldo.Core.Entities;

/// <summary>
/// A row that can be told apart from, and compared with, the same row on another device.
/// The integer <c>Id</c> only means something inside one database; <see cref="Uid"/> is the row's
/// identity everywhere, and <see cref="ModifiedUtc"/> says which copy is newer. Both are filled in
/// by <see cref="Data.SaldoDbContext"/> on save, which also notes every row deleted for good in
/// <see cref="DeletedRecord"/>. Nothing merges databases yet — this is the groundwork that is
/// cheap before real data exists and painful after.
/// </summary>
public interface ISyncable
{
    Guid Uid { get; set; }

    DateTime ModifiedUtc { get; set; }
}
