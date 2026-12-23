using System.Globalization;
using System.Text;

namespace Saldo.Core.Cloud.Sync;

/// <summary>How two versions of one row stand to each other.</summary>
public enum VersionOrder
{
    Same,

    /// <summary>This one came before the other: the other was made knowing it.</summary>
    Before,

    /// <summary>This one came after the other.</summary>
    After,

    /// <summary>Neither knew of the other: two devices changed the row independently.</summary>
    Concurrent,
}

/// <summary>
/// Which changes a version of a row includes: per device, the last of that device's changes it
/// was made knowing. A version made after seeing another includes all of the other's, so "which
/// came after which" is decided without any clock: a phone's clock minutes (or a year) off can't
/// make an edit lose to the one it replaced. Only two versions neither of which saw the other are
/// concurrent; then the change time picks one (<see cref="SyncMerge"/>) and the other is kept.
/// </summary>
public sealed class VersionVector : IEquatable<VersionVector>
{
    public static readonly VersionVector Empty = new(new SortedDictionary<Guid, long>());

    private readonly SortedDictionary<Guid, long> _counters;

    private VersionVector(SortedDictionary<Guid, long> counters) => _counters = counters;

    public IReadOnlyDictionary<Guid, long> Counters => _counters;

    public long this[Guid device] => _counters.GetValueOrDefault(device);

    /// <summary>This version with the device's counter set (a new change made on it).</summary>
    public VersionVector With(Guid device, long counter)
    {
        var copy = new SortedDictionary<Guid, long>(_counters) { [device] = Math.Max(counter, this[device]) };
        return new VersionVector(copy);
    }

    /// <summary>What both know: the larger counter of each device.</summary>
    public VersionVector Merge(VersionVector other)
    {
        var copy = new SortedDictionary<Guid, long>(_counters);
        foreach (var (device, counter) in other._counters)
        {
            copy[device] = Math.Max(counter, copy.GetValueOrDefault(device));
        }

        return new VersionVector(copy);
    }

    public VersionOrder Compare(VersionVector other)
    {
        bool less = false, more = false;
        foreach (var device in _counters.Keys.Union(other._counters.Keys))
        {
            var mine = this[device];
            var theirs = other[device];
            less |= mine < theirs;
            more |= mine > theirs;
        }

        return (less, more) switch
        {
            (false, false) => VersionOrder.Same,
            (true, false) => VersionOrder.Before,
            (false, true) => VersionOrder.After,
            _ => VersionOrder.Concurrent,
        };
    }

    /// <summary>"device:counter" pairs, devices as 32 hex digits, in a fixed order.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (var (device, counter) in _counters)
        {
            if (text.Length > 0)
            {
                text.Append(',');
            }

            text.Append(device.ToString("N")).Append(':').Append(counter.ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    public static VersionVector Parse(string? text)
    {
        var counters = new SortedDictionary<Guid, long>();
        if (string.IsNullOrEmpty(text))
        {
            return new VersionVector(counters);
        }

        foreach (var pair in text.Split(','))
        {
            var colon = pair.IndexOf(':');
            if (colon <= 0
                || !Guid.TryParseExact(pair[..colon], "N", out var device)
                || !long.TryParse(pair[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var counter))
            {
                throw new FormatException("Not a version vector.");
            }

            counters[device] = Math.Max(counter, counters.GetValueOrDefault(device));
        }

        return new VersionVector(counters);
    }

    public bool Equals(VersionVector? other) => other is not null && Compare(other) == VersionOrder.Same;

    public override bool Equals(object? obj) => Equals(obj as VersionVector);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);
}
