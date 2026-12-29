namespace ExilePulse2.Core.Models;

public enum ItemLanguage
{
    English,
    Russian
}

public enum Poe2ItemRarity
{
    Normal,
    Magic,
    Rare,
    Unique,
    Currency,
    Gem,
    DivinationCard,
    Quest,
    Unknown
}

public enum ModDomain
{
    Explicit,
    Implicit,
    Fractured,
    Enchant,
    Rune,
    Crafted,
    Desecrated,
    Sanctum,
    Skill,
    Pseudo
}

public enum StatBetterDirection
{
    PositiveRoll = 1,
    NegativeRoll = -1,
    NotComparable = 0
}

public enum RarityFilterOption
{
    Auto,
    Any,
    NonUnique,
    Normal,
    Magic,
    Unique,
    UniqueFoil
}

public sealed record AugmentEffectLine(string SlotLabel, string EffectText);

public sealed class ParsedItemMod
{
    public string RawText { get; init; } = string.Empty;
    public string CleanText { get; init; } = string.Empty;
    public string Skeleton { get; init; } = string.Empty;
    public ModDomain Domain { get; set; } = ModDomain.Explicit;
    public ModDomain OriginalDomain { get; init; } = ModDomain.Explicit;
    public List<double> Values { get; init; } = new();
    public StatDefinition? MatchedStat { get; set; }
    public StatDefinition? ExplicitStat { get; init; }
    public StatDefinition? FracturedStat { get; init; }
    public IReadOnlyList<StatDefinition> CandidateStats { get; set; } = Array.Empty<StatDefinition>();
    public IReadOnlyList<StatDefinition> ExplicitCandidateStats { get; init; } = Array.Empty<StatDefinition>();
    public IReadOnlyList<StatDefinition> FracturedCandidateStats { get; init; } = Array.Empty<StatDefinition>();
    public double? FilterMin { get; set; }
    public double? FilterMax { get; set; }
    public bool IsChecked { get; set; }
    public bool IsSmartPriority { get; set; }
    public bool IsSynthesizedPseudo { get; init; }
    public string TierTag { get; init; } = string.Empty;
    public bool IsUnscalable { get; init; }
    public bool IsNegated { get; init; }
    public bool IsHiddenByDefault { get; set; }
    public string? HiddenReason { get; set; }
    public bool HasRollBounds { get; init; }
    public double? RollBoundMin { get; init; }
    public double? RollBoundMax { get; init; }
    public StatBetterDirection BetterDirection { get; init; } = StatBetterDirection.PositiveRoll;
    public string GenerationTag { get; init; } = string.Empty;
    public string ModAffixName { get; init; } = string.Empty;

    public bool IsOriginallyFractured => OriginalDomain == ModDomain.Fractured;
    public bool CanToggleFractured => !IsSynthesizedPseudo && FracturedStat != null && ExplicitStat != null &&
                                      Domain is ModDomain.Explicit or ModDomain.Fractured;

    public bool ToggleFractured(bool? forceFractured = null)
    {
        var wantFractured = forceFractured ?? (Domain != ModDomain.Fractured);
        if (wantFractured && FracturedStat != null)
        {
            Domain = ModDomain.Fractured;
            MatchedStat = FracturedStat;
            CandidateStats = FracturedCandidateStats.Count > 0 ? FracturedCandidateStats : [FracturedStat];
            return true;
        }
        if (!wantFractured && ExplicitStat != null)
        {
            Domain = ModDomain.Explicit;
            MatchedStat = ExplicitStat;
            CandidateStats = ExplicitCandidateStats.Count > 0 ? ExplicitCandidateStats : [ExplicitStat];
            return true;
        }
        return false;
    }

    public string DomainLabel => Domain switch
    {
        ModDomain.Implicit => "IMPLICIT",
        ModDomain.Fractured => "FRACTURED",
        ModDomain.Enchant => "ENCHANT",
        ModDomain.Rune => "RUNE",
        ModDomain.Crafted => "CRAFTED",
        ModDomain.Desecrated => "DESECRATED",
        ModDomain.Sanctum => "SANCTUM",
        ModDomain.Skill => "SKILL",
        ModDomain.Pseudo => "PSEUDO",
        _ => "EXPLICIT"
    };
}

public sealed class EquipmentMetrics
{
    public double PhysicalDps { get; set; }
    public double RawPhysicalDps { get; set; }
    public double ElementalDps { get; set; }
    public double ChaosDps { get; set; }
    public double TotalDps { get; set; }
    public double RawTotalDps { get; set; }
    public double AttacksPerSecond { get; set; }
    public double CritChance { get; set; }
    public double ReloadTime { get; set; }
    public bool IsQualityNormalizedTo20 { get; set; }

    public int Armour { get; set; }
    public int RawArmour { get; set; }
    public int Evasion { get; set; }
    public int RawEvasion { get; set; }
    public int EnergyShield { get; set; }
    public int RawEnergyShield { get; set; }
    public int BlockChance { get; set; }
    public int Spirit { get; set; }
    public int AugmentSockets { get; set; }

    public bool HasWeaponDps => TotalDps > 0.5;
    public bool HasDefences => Armour > 0 || Evasion > 0 || EnergyShield > 0 || BlockChance > 0;
}

public sealed class ParsedPoe2Item
{
    public string RawClipboardText { get; init; } = string.Empty;
    public ItemLanguage Language { get; set; } = ItemLanguage.English;
    public string ItemClassRaw { get; set; } = string.Empty;
    public string? TradeCategory { get; set; }
    public Poe2ItemRarity Rarity { get; set; } = Poe2ItemRarity.Unknown;

    public string Name { get; set; } = string.Empty;
    public string BaseType { get; set; } = string.Empty;
    public string EnglishName { get; set; } = string.Empty;
    public string EnglishBaseType { get; set; } = string.Empty;

    public int ItemLevel { get; set; }
    public int Quality { get; set; }
    public int StackSize { get; set; } = 1;
    public int StackMax { get; set; } = 1;
    public int WaystoneTier { get; set; }
    public int GemLevel { get; set; }
    public int GemSockets { get; set; }

    public bool Corrupted { get; set; }
    public bool Mirrored { get; set; }
    public bool Sanctified { get; set; }
    public bool Identified { get; set; } = true;
    public bool Fractured { get; set; }
    public bool Desecrated { get; set; }
    public bool Unmodifiable { get; set; }
    public bool IsFoil { get; set; }
    public bool IsExceptional { get; set; }
    public string? StaticTradeTag { get; set; }

    public EquipmentMetrics Metrics { get; init; } = new();
    public List<ParsedItemMod> Mods { get; init; } = new();
    public List<AugmentEffectLine> AugmentEffects { get; init; } = new();

    public string? ParseError { get; set; }
    public bool IsValid => string.IsNullOrEmpty(ParseError) && Rarity != Poe2ItemRarity.Unknown;

    public string EffectiveSearchName => !string.IsNullOrWhiteSpace(EnglishName) ? EnglishName : Name;
    public string EffectiveSearchBaseType => !string.IsNullOrWhiteSpace(EnglishBaseType) ? EnglishBaseType : BaseType;

    public bool IsSocketable =>
        TradeCategory is "currency.rune" or "currency.soulcore" or "currency.idol" or "currency.socketable";

    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name) && !string.Equals(Name, BaseType, StringComparison.OrdinalIgnoreCase))
                return $"{Name} — {BaseType}";
            return !string.IsNullOrWhiteSpace(BaseType) ? BaseType : Name;
        }
    }

    public bool IsCurrencyOrExchange =>
        Rarity == Poe2ItemRarity.Currency ||
        (TradeCategory != null && TradeCategory.StartsWith("currency", StringComparison.OrdinalIgnoreCase)) ||
        ItemCategoryMapperHintIsExchange(TradeCategory) ||
        !string.IsNullOrEmpty(StaticTradeTag);

    private static bool ItemCategoryMapperHintIsExchange(string? cat) =>
        cat is "map.fragment" or "map.breachstone" or "map.bosskey" or "map.ultimatum" or "card";
}
