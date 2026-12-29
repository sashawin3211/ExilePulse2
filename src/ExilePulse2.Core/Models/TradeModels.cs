namespace ExilePulse2.Core.Models;

public sealed record LeagueInfo(string Id, string Text, string Realm);

public enum StatScopeTag
{
    None,
    Local,
    LocalWeapon,
    LocalArmour,
    Global,
    Armour,
    Weapons,
    Jewellery,
    Jewel,
    Charm,
    Flask,
    Tablets,
    GoldPiles,
    Focus,
    Staff,
    Wand,
    Sceptre,
    TwoHandMace,
    Shield,
    BodyArmour,
    BodyArmourRune,
    Gloves,
    Boots,
    Amulet,
    Belt,
    OverseerTablet,
    MapOrTablet,
    UniqueSandstormVisage,
    UniqueVestigeOfDarkness
}

public sealed record StatDefinition(
    string Id,
    string Text,
    string Group,
    string Skeleton,
    bool HasOptionFilter,
    StatScopeTag ScopeTag = StatScopeTag.None,
    StatBetterDirection Better = StatBetterDirection.PositiveRoll);

public sealed record ItemBaseEntry(
    string Type,
    string? Name,
    string Text,
    bool IsUnique,
    string CategoryId);

public sealed record StaticCurrencyEntry(
    string Id,
    string Text,
    string Category,
    string? ImageUrl);

public sealed class NinjaItemQuote
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string BaseType { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string DetailsId { get; init; } = string.Empty;
    public string ImageUrl { get; init; } = string.Empty;
    public double DivineValue { get; init; }
    public double ExaltedValue { get; init; }
    public double ChaosValue { get; init; }
    public double VolumeDivine { get; init; }
    public double Change7dPct { get; init; }
    public List<double> Sparkline { get; init; } = new();
}

public sealed class NinjaExchangeSnapshot
{
    public string League { get; init; } = string.Empty;
    public DateTime FetchedUtc { get; init; }
    public double ExaltedPerDivine { get; init; } = 250.0;
    public double ChaosPerDivine { get; init; } = 18.0;
    public Dictionary<string, NinjaItemQuote> QuotesById { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, NinjaItemQuote> QuotesByName { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, NinjaItemQuote> QuotesByUniqueName { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, NinjaItemQuote> QuotesByUniqueBase { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<NinjaItemQuote> AllQuotes { get; init; } = new();
}

public sealed record RateLimitRuleState(
    string PolicyName,
    int CurrentHits,
    int MaxHits,
    int PeriodSeconds,
    int PenaltySeconds,
    int ActivePenaltyRemainingSeconds);

public sealed class RateLimitStatus
{
    public bool IsBlocked { get; init; }
    public TimeSpan SuggestedWait { get; init; }
    public string Summary { get; init; } = "Лимиты OK";
}

public sealed class TradeListingRow
{
    public string ListingId { get; init; } = string.Empty;
    public double PriceAmount { get; init; }
    public string CurrencyId { get; init; } = string.Empty;
    public string CurrencyLabel { get; init; } = string.Empty;
    public string? CurrencyIconUrl { get; init; }
    public double ExaltedEquivalent { get; init; }
    public double DivineEquivalent { get; init; }
    public bool IsInstantBuyout { get; init; }
    public int GoldFee { get; init; }
    public string SellerAccount { get; init; } = string.Empty;
    public DateTime IndexedUtc { get; init; }
    public string AgeText { get; init; } = string.Empty;
    public int ItemLevel { get; init; }
    public int Quality { get; init; }
    public bool Corrupted { get; init; }
    public List<string> ModLines { get; init; } = new();
    public bool IsPriceFixOutlier { get; set; }

    public string PriceDisplay =>
        CurrencyId.Equals("divine", StringComparison.OrdinalIgnoreCase)
            ? $"{PriceAmount:0.##} div"
            : CurrencyId.Equals("exalted", StringComparison.OrdinalIgnoreCase)
                ? $"{PriceAmount:0.##} ex"
                : CurrencyId.Equals("chaos", StringComparison.OrdinalIgnoreCase)
                    ? $"{PriceAmount:0.##} c"
                    : $"{PriceAmount:0.##} {CurrencyLabel}";
}

public sealed class PriceBucket
{
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double ShareRatio { get; init; }
}

public sealed class TradePriceCheckResult
{
    public string SearchId { get; init; } = string.Empty;
    public string TradeUrl { get; init; } = string.Empty;
    public string RequestJson { get; init; } = string.Empty;
    public int TotalMatches { get; init; }
    public List<string> AllResultIds { get; init; } = new();
    public int FetchedCount { get; set; }
    public List<TradeListingRow> Listings { get; init; } = new();
    public List<PriceBucket> Histogram { get; init; } = new();

    public string FloorSummary { get; set; } = string.Empty;
    public string MedianSummary { get; set; } = string.Empty;
    public string ConfidenceNote { get; set; } = string.Empty;

    public bool FromCache { get; init; }
    public long ElapsedMs { get; init; }
    public string? ErrorMessage { get; init; }
    public bool IsRateLimited { get; init; }
    public double RetryAfterSeconds { get; init; }

    public bool HasMore => FetchedCount < AllResultIds.Count && FetchedCount < 50;
}

public sealed class ExchangeOfferRow
{
    public string ListingId { get; init; } = string.Empty;
    public string HaveCurrency { get; init; } = string.Empty;
    public double ExchangeAmount { get; init; }
    public double ItemAmount { get; init; }
    public double UnitPrice { get; init; }
    public int Stock { get; init; }
    public int FulfillableCount { get; init; }
    public string SellerAccount { get; init; } = string.Empty;
    public string SellerIgn { get; init; } = string.Empty;
    public string AccountStatus { get; init; } = "offline";
    public string AgeText { get; init; } = string.Empty;
    public bool IsStockLow { get; init; }
}

public sealed class ExchangeCurrencyBucket
{
    public string CurrencyId { get; init; } = string.Empty;
    public string CurrencyLabel { get; init; } = string.Empty;
    public int TotalOffers { get; init; }
    public List<ExchangeOfferRow> Offers { get; init; } = new();
}

public sealed class TradeExchangeResult
{
    public string SearchId { get; init; } = string.Empty;
    public string TradeUrl { get; init; } = string.Empty;
    public string WantTag { get; init; } = string.Empty;
    public ExchangeCurrencyBucket? ExaltedBucket { get; init; }
    public ExchangeCurrencyBucket? ChaosBucket { get; init; }
    public ExchangeCurrencyBucket? DivineBucket { get; init; }
    public bool FromCache { get; init; }
    public long ElapsedMs { get; init; }
    public string? ErrorMessage { get; init; }
    public bool IsRateLimited { get; init; }
    public double RetryAfterSeconds { get; init; }
}

public sealed class HistoryEntry
{
    public DateTime TimestampLocal { get; init; } = DateTime.Now;
    public string Title { get; init; } = string.Empty;
    public string RawClipboardText { get; init; } = string.Empty;
    public string SummaryPrice { get; init; } = string.Empty;
    public Poe2ItemRarity Rarity { get; init; }
}
