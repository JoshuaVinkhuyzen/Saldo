using System.Text.Json;
using System.Text.Json.Serialization;

namespace Saldo.Core.Entities;

/// <summary>
/// One of the places a balance check's money was in: a bank account, a pocket in one, cash at home.
/// Its amount is in the main currency; one given in another keeps that beside it, as every amount
/// does (<see cref="IConvertedAmount"/>).
/// <para>
/// Places are no list of accounts of their own: each check holds the places it was made of, and the
/// next one starts from them. They are kept in the check's row as text, so two devices that check on
/// the same day keep one check whole, never a mix of both.
/// </para>
/// </summary>
public sealed record SavingsPlace : IConvertedAmount
{
    public const int MaxNameLength = 60;

    /// <summary>Empty only for a check that is one plain total.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>In the main currency: zero or more, whole cents.</summary>
    public decimal Amount { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? OriginalAmount { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginalCurrency { get; set; }

    /// <summary>The check's day.</summary>
    [JsonIgnore]
    public DateOnly Date { get; set; }

    [JsonIgnore]
    decimal IConvertedAmount.MainAmount
    {
        get => Amount;
        set => Amount = value;
    }
}

/// <summary>A balance check's places as they are stored, exported and synced.</summary>
public static class SavingsPlaces
{
    /// <summary>The check's places; none for one plain total, or for text that can't be read (the total still stands).</summary>
    public static List<SavingsPlace> GetPlaces(this BalanceCheck check)
    {
        var places = Read(check.Places);
        foreach (var place in places)
        {
            place.Date = check.Date;
        }

        return places;
    }

    /// <summary>
    /// Makes the check what <paramref name="places"/> add up to. A single one without a name is a plain
    /// total, stored as checks always were.
    /// </summary>
    /// <exception cref="UserErrorException">A name is missing, too long or there twice, or an amount can't be kept.</exception>
    public static void SetPlaces(this BalanceCheck check, IReadOnlyList<SavingsPlace> places)
    {
        if (places is [{ Name: var only } single] && string.IsNullOrWhiteSpace(only))
        {
            check.Amount = Money.Checked(single.Amount, allowZero: true);
            check.SetOriginal(single.OriginalAmount, single.OriginalCurrency, allowZero: true);
            check.Places = null;
            return;
        }

        if (places.Count == 0)
        {
            throw new UserErrorException("Give at least one place and its amount.");
        }

        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var kept = new List<SavingsPlace>();
        foreach (var place in places)
        {
            var name = place.Name.Trim();
            if (name.Length == 0)
            {
                throw new UserErrorException("Give every place a name.");
            }

            if (name.Length > SavingsPlace.MaxNameLength)
            {
                throw new UserErrorException("Keep the name to {0} characters or fewer.", SavingsPlace.MaxNameLength);
            }

            if (!names.Add(name))
            {
                throw new UserErrorException("There are two places called “{0}”. Give each its own name.", name);
            }

            var copy = new SavingsPlace { Name = name, Amount = Written(Money.Checked(place.Amount, allowZero: true)) };
            copy.SetOriginal(place.OriginalAmount, place.OriginalCurrency, allowZero: true);
            copy.OriginalAmount = copy.OriginalAmount is { } given ? Written(given) : null;
            kept.Add(copy);
        }

        check.Amount = Money.Checked(kept.Sum(p => p.Amount), allowZero: true);
        check.SetOriginal(null, null);
        check.Places = JsonSerializer.Serialize(kept, SavingsPlaceJson.Default.ListSavingsPlace);
    }

    /// <summary>Always two decimals, so the same places are always the same text: sync compares it as it is written.</summary>
    private static decimal Written(decimal amount) => amount + 0.00m;

    private static List<SavingsPlace> Read(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(text, SavingsPlaceJson.Default.ListSavingsPlace) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<SavingsPlace>))]
internal sealed partial class SavingsPlaceJson : JsonSerializerContext;
