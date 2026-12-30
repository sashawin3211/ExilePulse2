using System.Globalization;
using System.Text.RegularExpressions;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Services;

namespace ExilePulse2.Core.Parsing;

public static partial class Poe2ClipboardParser
{
    [GeneratedRegex(@"^(\d+)-(\d+)$", RegexOptions.Compiled)]
    private static partial Regex MinMaxDashRegex();

    // Supports thousands separators (',' / ''' / ' ' / '\u00A0' / '\u202F') inside integer min-max bounds without merging ", " list separators:
    // e.g. "414-1,043", "1,050-1,480", "414-1 043", "100-158 (augmented), 2-4, 5-1,122"
    [GeneratedRegex(@"(\d{1,3}(?:[, '\u00A0\u202F]\d{3})*|\d+)\s*[-–—]\s*(\d{1,3}(?:[, '\u00A0\u202F]\d{3})*|\d+)", RegexOptions.Compiled)]
    private static partial Regex AnyDamageRangeRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)", RegexOptions.Compiled)]
    private static partial Regex LeadingNumberRegex();

    [GeneratedRegex(@"^[\d, '\u00A0\u202F]+", RegexOptions.Compiled)]
    private static partial Regex LeadingFormattedIntRegex();

    [GeneratedRegex(@"^(\d+)(?:/(\d+))?", RegexOptions.Compiled)]
    private static partial Regex StackSizeRegex();

    [GeneratedRegex(@"""([^""]+)""", RegexOptions.Compiled)]
    private static partial Regex QuotedAffixNameRegex();

    [GeneratedRegex(@"\((?:Tier|Уровень):\s*(\d+)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TierOrLevelRegex();

    private static bool IsAdvancedHeaderLine(string line)
    {
        var t = line.AsSpan().Trim();
        return t.Length >= 2 && t[0] == '{' && t[^1] == '}';
    }

    public static ParsedPoe2Item Parse(
        string rawClipboard,
        TradeMetadataService? metadata = null,
        double minRollRatio = 0.85)
    {
        var item = new ParsedPoe2Item
        {
            RawClipboardText = rawClipboard ?? string.Empty
        };

        if (string.IsNullOrWhiteSpace(rawClipboard))
        {
            item.ParseError = "Буфер обмена пуст";
            return item;
        }

        var normalized = rawClipboard.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        var sections = normalized.Split("\n--------\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(lines => lines.Length > 0)
            .ToList();

        if (sections.Count == 0)
        {
            item.ParseError = "Не распознан формат предмета PoE 2";
            return item;
        }

        // Section 0: Header (Item Class, Rarity, Name, BaseType)
        if (!ParseHeaderSection(sections[0], item))
        {
            item.ParseError = "В буфере не обнаружен предмет Path of Exile 2";
            return item;
        }

        // Translate RU BaseType/Unique to EN if metadata is available, strip Superior/Exceptional, and clean Magic affixes
        ResolveEnglishNamesAndMagicBase(item, metadata);

        item.TradeCategory = ItemCategoryMapper.MapClassToCategory(item.ItemClassRaw, item.EffectiveSearchBaseType, item.Rarity);

        // Pre-scan standalone item state flags (Corrupted, Mirrored, Sanctified, Unmodifiable, Unidentified, Fractured)
        // BEFORE ParsePropertiesSection runs so @20% Quality normalization knows whether the item is modifiable!
        for (var i = 1; i < sections.Count; i++)
        {
            foreach (var line in sections[i])
                _ = IsFlagLine(line, item);
        }

        // Remaining sections: properties, sockets, ilvl, flags, notes, and mod blocks
        var modSections = new List<(string[] Lines, bool IsImplicitCandidate)>();
        var sawItemLevel = false;

        for (var i = 1; i < sections.Count; i++)
        {
            var lines = sections[i];
            if (lines.Length == 0)
                continue;

            var first = lines[0];

            // Detect Item Level section
            if (TryParseSingleIntLine(lines, "Item Level:", "Уровень предмета:", out var ilvl))
            {
                item.ItemLevel = ilvl;
                sawItemLevel = true;
                continue;
            }

            if (first.StartsWith("Requirements:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Requires:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Требования:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Требуется:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Требует:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (first.StartsWith("Sockets:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Гнёзда:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Гнезда:", StringComparison.OrdinalIgnoreCase))
            {
                item.Metrics.AugmentSockets = CountSockets(first);
                continue;
            }

            if (lines.All(l => IsFlagLine(l, item) || IsIgnoredDescriptiveLine(l, item)))
                continue;

            if (first.StartsWith("Note:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Примечание:", StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith("Заметка:", StringComparison.OrdinalIgnoreCase))
                continue;

            // Check if this block is an item properties/stats block (before Item Level, and not a Socketable effect list)
            if (!sawItemLevel && !item.IsSocketable && LooksLikePropertiesSection(lines))
            {
                ParsePropertiesSection(lines, item);
                continue;
            }

            if (item.Rarity is Poe2ItemRarity.Currency or Poe2ItemRarity.DivinationCard or Poe2ItemRarity.Gem &&
                LooksLikePropertiesSection(lines) &&
                lines.Any(l => l.StartsWith("Stack Size:", StringComparison.OrdinalIgnoreCase) ||
                               l.StartsWith("Размер стопки:", StringComparison.OrdinalIgnoreCase) ||
                               l.StartsWith("Level:", StringComparison.OrdinalIgnoreCase) ||
                               l.StartsWith("Уровень:", StringComparison.OrdinalIgnoreCase) ||
                               l.StartsWith("Quality:", StringComparison.OrdinalIgnoreCase) ||
                               l.StartsWith("Качество:", StringComparison.OrdinalIgnoreCase)))
            {
                ParsePropertiesSection(lines, item);
                continue;
            }

            // Mod section or flavour/description/socketable-effect section:
            modSections.Add((lines, IsImplicitBlockHint(lines)));
        }

        // Resolve static trade tag (Currency, Runes, SoulCores, Fragments, Uncut Skill Gems with level, etc.)
        item.StaticTradeTag = metadata?.ResolveStaticTradeTag(
            item.EffectiveSearchBaseType,
            item.EffectiveSearchName,
            item.GemLevel > 0 ? item.GemLevel : item.ItemLevel);

        // Currency / DivinationCard / Gem do not use Trade2 stat filters; Socketables extract slot effects for preview
        if (item.Rarity is Poe2ItemRarity.Currency or Poe2ItemRarity.DivinationCard or Poe2ItemRarity.Gem)
        {
            if (item.IsSocketable)
            {
                foreach (var (lines, _) in modSections)
                {
                    foreach (var rawLine in lines)
                    {
                        if (IsFlagLine(rawLine, item) || IsIgnoredDescriptiveLine(rawLine, item))
                            continue;
                        var cleanLine = StatTextNormalizer.StripPoe2Markup(rawLine);
                        var colonIdx = cleanLine.IndexOf(':');
                        if (colonIdx > 0 && colonIdx < cleanLine.Length - 1)
                        {
                            var slot = cleanLine[..colonIdx].Trim();
                            var effect = cleanLine[(colonIdx + 1)..].Trim();
                            if (!string.IsNullOrWhiteSpace(slot) && !string.IsNullOrWhiteSpace(effect))
                                item.AugmentEffects.Add(new AugmentEffectLine(slot, effect));
                        }
                    }
                }
            }

            return item;
        }

        // Convert mod sections into ParsedItemMod entries
        for (var sIdx = 0; sIdx < modSections.Count; sIdx++)
        {
            var (lines, _) = modSections[sIdx];
            var pendingAdvancedHeader = string.Empty;

            if (item.Rarity == Poe2ItemRarity.Unique &&
                (sIdx == modSections.Count - 1 || sIdx > 0) &&
                lines.All(l => !IsAdvancedHeaderLine(l) && LooksLikeUniqueFlavourLine(l, metadata, item.TradeCategory)))
            {
                continue;
            }

            var inMultiLineReminder = false;
            for (var lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                var rawLine = lines[lineIdx];
                if (IsFlagLine(rawLine, item) || IsIgnoredDescriptiveLine(rawLine, item))
                    continue;

                if (IsAdvancedHeaderLine(rawLine))
                {
                    pendingAdvancedHeader = rawLine;
                    inMultiLineReminder = false;
                    continue;
                }

                // Skip reminder text lines like "(Right-click ...)" or multi-line "( ... )"
                var trimmedRaw = rawLine.Trim();
                if (trimmedRaw.StartsWith('(') || trimmedRaw.StartsWith('（'))
                {
                    inMultiLineReminder = !trimmedRaw.EndsWith(')') && !trimmedRaw.EndsWith('）');
                    continue;
                }
                if (inMultiLineReminder)
                {
                    if (trimmedRaw.EndsWith(')') || trimmedRaw.EndsWith('）'))
                        inMultiLineReminder = false;
                    continue;
                }

                // Skip unparseable Unique flavor text lines at the bottom (no digits, no brackets, no stat keywords)
                if (item.Rarity == Poe2ItemRarity.Unique &&
                    sIdx == modSections.Count - 1 &&
                    LooksLikeUniqueFlavourLine(rawLine, metadata, item.TradeCategory))
                {
                    continue;
                }

                var headerInfo = ParseAdvancedHeader(pendingAdvancedHeader);
                var cleanText = StatTextNormalizer.StripClipboardSuffixes(rawLine, out var taggedDomain, out var hasExplicitTag, out var isUnscalable);
                if (string.IsNullOrWhiteSpace(cleanText))
                    continue;

                var originalDomain = hasExplicitTag
                    ? taggedDomain
                    : headerInfo.HasDomain
                        ? headerInfo.Domain
                        : ModDomain.Explicit;

                if (!hasExplicitTag && !headerInfo.HasDomain)
                {
                    if (cleanText.StartsWith("Bonded:", StringComparison.OrdinalIgnoreCase))
                        originalDomain = ModDomain.Rune;
                    else if (cleanText.StartsWith("Grants Skill:", StringComparison.OrdinalIgnoreCase) ||
                             cleanText.StartsWith("Дарует умение:", StringComparison.OrdinalIgnoreCase))
                        originalDomain = ModDomain.Skill;
                }

                var searchDomain = GetSearchDomain(originalDomain, item.TradeCategory);
                var hasRollBounds = StatTextNormalizer.ExtractAdvancedRollBounds(rawLine, out var rollMin, out var rollMax);

                var skeleton = StatTextNormalizer.ToCanonicalSkeleton(cleanText, out var vals);
                if (string.IsNullOrWhiteSpace(skeleton))
                    continue;

                var itemHint = BuildItemHint(item);
                var matchedCandidates = TryMatchModCandidatesStrict(metadata, skeleton, searchDomain, originalDomain, headerInfo.GenerationTag, item.TradeCategory, itemHint, out var isNegated);

                // Handle 2-line and 3-line mods (trying both space and newline joining, skipping reminder lines)
                if (matchedCandidates.Count == 0)
                {
                    var candidateIndices = new List<int>(2);
                    for (var look = lineIdx + 1; look < lines.Length && candidateIndices.Count < 2; look++)
                    {
                        var nextL = lines[look].Trim();
                        if (IsAdvancedHeaderLine(nextL) || IsFlagLine(nextL, item) || IsIgnoredDescriptiveLine(nextL, item))
                            break;
                        if (nextL.StartsWith('(') || nextL.StartsWith('（'))
                            break;
                        candidateIndices.Add(look);
                    }

                    foreach (var extraCount in new[] { 1, 2 })
                    {
                        if (candidateIndices.Count < extraCount)
                            break;

                        var joinedParts = new List<string>(1 + extraCount) { rawLine };
                        for (var k = 0; k < extraCount; k++)
                            joinedParts.Add(lines[candidateIndices[k]]);

                        foreach (var sep in new[] { "\n", " " })
                        {
                            var combinedRaw = string.Join(sep, joinedParts);
                            var combinedClean = StatTextNormalizer.StripClipboardSuffixes(
                                combinedRaw, out var cTaggedDom, out var cHasTag, out var cUnscalable);
                            var cOrigDom = cHasTag
                                ? cTaggedDom
                                : headerInfo.HasDomain
                                    ? headerInfo.Domain
                                    : ModDomain.Explicit;
                            var cSearchDom = GetSearchDomain(cOrigDom, item.TradeCategory);
                            var cSkel = StatTextNormalizer.ToCanonicalSkeleton(combinedClean, out var cVals);
                            var cMatches = TryMatchModCandidatesStrict(metadata, cSkel, cSearchDom, cOrigDom, headerInfo.GenerationTag, item.TradeCategory, itemHint, out var cNegated);

                            if (cMatches.Count > 0)
                            {
                                rawLine = combinedRaw;
                                cleanText = combinedClean;
                                originalDomain = cOrigDom;
                                searchDomain = cSearchDom;
                                isUnscalable = cUnscalable;
                                hasRollBounds = StatTextNormalizer.ExtractAdvancedRollBounds(combinedRaw, out rollMin, out rollMax);
                                skeleton = cSkel;
                                vals = cVals;
                                matchedCandidates = cMatches;
                                isNegated = cNegated;
                                lineIdx = candidateIndices[extraCount - 1];
                                break;
                            }
                        }

                        if (matchedCandidates.Count > 0)
                            break;
                    }
                }

                var matched = matchedCandidates.Count > 0 ? matchedCandidates[0] : null;

                // If item text used singular word-form for 1 ("an additional Arrow", "выпускают дополнительную стрелу")
                // while GGG's stat template takes a numeric '#' parameter ("# additional Arrows"), synthesize value = 1.
                if (vals.Count == 0 && matched != null && matched.Skeleton.Contains('#') && !isUnscalable)
                    vals.Add(1.0);

                if (isNegated)
                {
                    for (var vi = 0; vi < vals.Count; vi++)
                        vals[vi] = -vals[vi];
                    if (hasRollBounds && rollMin.HasValue && rollMax.HasValue)
                    {
                        var newMin = -rollMax.Value;
                        var newMax = -rollMin.Value;
                        rollMin = newMin;
                        rollMax = newMax;
                    }
                }

                ModDomain resolvedDomain;
                StatDefinition? explicitStat = null;
                StatDefinition? fracturedStat = null;
                IReadOnlyList<StatDefinition> explicitCandidateStats = Array.Empty<StatDefinition>();
                IReadOnlyList<StatDefinition> fracturedCandidateStats = Array.Empty<StatDefinition>();

                if (originalDomain is ModDomain.Explicit or ModDomain.Fractured or ModDomain.Desecrated or ModDomain.Crafted)
                {
                    if (matched != null && matched.Group.Equals("explicit", StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedDomain = ModDomain.Explicit;
                        explicitStat = matched;
                        explicitCandidateStats = matchedCandidates;
                        fracturedCandidateStats = metadata?.GetFracturedCounterpartCandidates(explicitCandidateStats, skeleton, item.TradeCategory, itemHint)
                                                  ?? Array.Empty<StatDefinition>();
                        fracturedStat = fracturedCandidateStats.Count > 0 ? fracturedCandidateStats[0] : null;
                    }
                    else if (matched != null)
                    {
                        resolvedDomain = ParseGroupToDomain(matched.Group, searchDomain);
                        if (resolvedDomain == ModDomain.Fractured)
                        {
                            fracturedCandidateStats = matchedCandidates;
                            fracturedStat = matched;
                        }
                        else
                        {
                            fracturedCandidateStats = metadata?.GetFracturedCounterpartCandidates(Array.Empty<StatDefinition>(), skeleton, item.TradeCategory, itemHint)
                                                      ?? Array.Empty<StatDefinition>();
                            fracturedStat = fracturedCandidateStats.Count > 0 ? fracturedCandidateStats[0] : null;
                        }
                    }
                    else
                    {
                        resolvedDomain = searchDomain;
                    }
                }
                else
                {
                    resolvedDomain = matched != null ? ParseGroupToDomain(matched.Group, searchDomain) : searchDomain;
                }

                var betterDir = matched?.Better ?? TradeMetadataService.DetectStatBetterDirection(string.Empty, cleanText);

                var mod = new ParsedItemMod
                {
                    RawText = rawLine,
                    CleanText = cleanText,
                    Skeleton = skeleton,
                    Domain = resolvedDomain,
                    OriginalDomain = originalDomain,
                    Values = vals,
                    MatchedStat = matched,
                    ExplicitStat = explicitStat,
                    FracturedStat = fracturedStat,
                    CandidateStats = matchedCandidates,
                    ExplicitCandidateStats = explicitCandidateStats,
                    FracturedCandidateStats = fracturedCandidateStats,
                    TierTag = headerInfo.TierTag,
                    IsUnscalable = isUnscalable,
                    IsNegated = isNegated,
                    HasRollBounds = hasRollBounds,
                    RollBoundMin = rollMin,
                    RollBoundMax = rollMax,
                    BetterDirection = betterDir,
                    GenerationTag = headerInfo.GenerationTag,
                    ModAffixName = headerInfo.AffixName
                };

                AssignDefaultFilterAndCheckState(mod, item, minRollRatio);
                item.Mods.Add(mod);
            }
        }

        SynthesizePseudoMods(item, metadata, minRollRatio);
        return item;
    }

    private static bool ParseHeaderSection(string[] lines, ParsedPoe2Item item)
    {
        var nameLines = new List<string>(2);
        var hasClass = false;
        var hasRarity = false;

        foreach (var line in lines)
        {
            if (line.StartsWith("Item Class:", StringComparison.OrdinalIgnoreCase))
            {
                item.Language = ItemLanguage.English;
                item.ItemClassRaw = line["Item Class:".Length..].Trim();
                hasClass = true;
            }
            else if (line.StartsWith("Класс предмета:", StringComparison.OrdinalIgnoreCase))
            {
                item.Language = ItemLanguage.Russian;
                item.ItemClassRaw = line["Класс предмета:".Length..].Trim();
                hasClass = true;
            }
            else if (line.StartsWith("Rarity:", StringComparison.OrdinalIgnoreCase))
            {
                item.Rarity = ParseRarity(line["Rarity:".Length..].Trim());
                hasRarity = true;
            }
            else if (line.StartsWith("Редкость:", StringComparison.OrdinalIgnoreCase))
            {
                item.Language = ItemLanguage.Russian;
                item.Rarity = ParseRarity(line["Редкость:".Length..].Trim());
                hasRarity = true;
            }
            else
            {
                nameLines.Add(line);
            }
        }

        if (!hasClass && !hasRarity)
            return false;

        if (nameLines.Count >= 2)
        {
            item.Name = nameLines[0];
            item.BaseType = nameLines[1];
        }
        else if (nameLines.Count == 1)
        {
            item.BaseType = nameLines[0];
            if (item.Rarity is Poe2ItemRarity.Currency or Poe2ItemRarity.Gem or Poe2ItemRarity.DivinationCard)
                item.Name = nameLines[0];
        }

        return !string.IsNullOrWhiteSpace(item.BaseType) || !string.IsNullOrWhiteSpace(item.ItemClassRaw);
    }

    private static Poe2ItemRarity ParseRarity(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "normal" or "обычный" or "обычная" or "обычное" => Poe2ItemRarity.Normal,
        "magic" or "волшебный" or "волшебная" or "волшебное" => Poe2ItemRarity.Magic,
        "rare" or "редкий" or "редкая" or "редкое" => Poe2ItemRarity.Rare,
        "unique" or "уникальный" or "уникальная" or "уникальное" => Poe2ItemRarity.Unique,
        "currency" or "валюта" => Poe2ItemRarity.Currency,
        "gem" or "камень" => Poe2ItemRarity.Gem,
        "divination card" or "гадальная карта" => Poe2ItemRarity.DivinationCard,
        "quest" or "квест" => Poe2ItemRarity.Quest,
        _ => Poe2ItemRarity.Unknown
    };

    private static void ResolveEnglishNamesAndMagicBase(ParsedPoe2Item item, TradeMetadataService? metadata)
    {
        var strippedBase = StripSuperiorAndExceptional(item.BaseType, out var isExceptional);
        if (isExceptional)
            item.IsExceptional = true;

        if (item.Rarity == Poe2ItemRarity.Magic)
        {
            if (metadata != null && metadata.TryExtractKnownBaseType(strippedBase, item.Language, out var matchedBase))
                item.BaseType = matchedBase;
            else
                item.BaseType = strippedBase;
        }
        else if (item.Rarity is Poe2ItemRarity.Normal or Poe2ItemRarity.Rare or Poe2ItemRarity.Unique)
        {
            item.BaseType = strippedBase;
            if (string.Equals(item.Name, item.BaseType, StringComparison.Ordinal) == false &&
                item.Rarity == Poe2ItemRarity.Normal)
            {
                item.Name = StripSuperiorAndExceptional(item.Name, out _);
            }
        }

        if (metadata != null)
        {
            if (item.Language == ItemLanguage.Russian)
            {
                if (!string.IsNullOrWhiteSpace(item.Name) && metadata.TryTranslateToEnglishUnique(item.Name, out var enUnique))
                    item.EnglishName = enUnique;
                if (!string.IsNullOrWhiteSpace(item.BaseType) && metadata.TryTranslateToEnglishBase(item.BaseType, out var enBase))
                    item.EnglishBaseType = enBase;
            }
            else
            {
                item.EnglishName = item.Name;
                item.EnglishBaseType = item.BaseType;
            }
        }
        else
        {
            item.EnglishName = item.Name;
            item.EnglishBaseType = item.BaseType;
        }
    }

    private static string StripSuperiorAndExceptional(string text, out bool isExceptional)
    {
        isExceptional = false;
        if (string.IsNullOrWhiteSpace(text))
            return text;

        var s = text.Trim();

        // EN prefixes
        if (s.StartsWith("Superior ", StringComparison.OrdinalIgnoreCase))
            s = s["Superior ".Length..].Trim();
        else if (s.StartsWith("Exceptional ", StringComparison.OrdinalIgnoreCase))
        {
            s = s["Exceptional ".Length..].Trim();
            isExceptional = true;
        }

        // RU Superior suffix: "<BaseType> высокого качества"
        if (s.EndsWith(" высокого качества", StringComparison.OrdinalIgnoreCase))
            s = s[..^" высокого качества".Length].Trim();

        // RU prefixes (Superior fallback + Exceptional)
        foreach (var p in new[] { "Превосходный ", "Превосходная ", "Превосходное ", "Превосходные " })
        {
            if (s.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            {
                s = s[p.Length..].Trim();
                break;
            }
        }

        foreach (var p in new[] { "Образцовый ", "Образцовая ", "Образцовое ", "Образцовые " })
        {
            if (s.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            {
                s = s[p.Length..].Trim();
                isExceptional = true;
                break;
            }
        }

        return s;
    }

    private static bool LooksLikePropertiesSection(string[] lines)
    {
        foreach (var l in lines)
        {
            if (l.Contains(':') && !l.StartsWith("Bonded:", StringComparison.OrdinalIgnoreCase) &&
                !l.StartsWith("Grants Skill:", StringComparison.OrdinalIgnoreCase) &&
                !l.StartsWith("Дарует умение:", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static void ParsePropertiesSection(string[] lines, ParsedPoe2Item item)
    {
        double physMinSum = 0, physMaxSum = 0;
        double elemAvg = 0, chaosAvg = 0;
        var hasRunicWardOnly = false;

        foreach (var raw in lines)
        {
            var line = StatTextNormalizer.StripPoe2Markup(raw);
            var cleanLine = line.Replace(" (augmented)", string.Empty, StringComparison.OrdinalIgnoreCase)
                                .Replace(" (улучшено)", string.Empty, StringComparison.OrdinalIgnoreCase)
                                .Trim();

            if (TryAfterColon(cleanLine, out var val, "Quality:", "Качество:"))
            {
                item.Quality = ParseIntLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Waystone Tier:", "Уровень путевого камня:", "Map Tier:"))
            {
                item.WaystoneTier = ParseIntLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Level:", "Уровень:") && item.Rarity == Poe2ItemRarity.Gem)
            {
                item.GemLevel = ParseIntLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Stack Size:", "Размер стопки:"))
            {
                var m = StackSizeRegex().Match(val.Replace(" ", string.Empty).Replace("\u00A0", string.Empty));
                if (m.Success)
                {
                    if (int.TryParse(m.Groups[1].Value, out var cur)) item.StackSize = cur;
                    if (m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out var max)) item.StackMax = max;
                }
            }
            else if (TryAfterColon(cleanLine, out val, "Physical Damage:", "Физический урон:"))
            {
                var (lo, hi) = SumDamageRangeBounds(val);
                physMinSum += lo;
                physMaxSum += hi;
            }
            else if (TryAfterColon(cleanLine, out val, "Elemental Damage:", "Урон от стихий:") ||
                     TryAfterColon(cleanLine, out val, "Fire Damage:", "Cold Damage:", "Lightning Damage:", "Урон от огня:", "Урон от холода:", "Урон от молнии:"))
            {
                elemAvg += SumRangeAverages(val);
            }
                    else if (TryAfterColon(cleanLine, out val, "Chaos Damage:", "Урон хаосом:", "Урон от хаоса:"))
            {
                chaosAvg += SumRangeAverages(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Attacks per Second:", "Атак в секунду:"))
            {
                item.Metrics.AttacksPerSecond = ParseDoubleLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Critical Hit Chance:", "Critical Strike Chance:", "Шанс крит. попадания:", "Шанс критического удара:"))
            {
                item.Metrics.CritChance = ParseDoubleLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Reload Time:", "Время перезарядки:"))
            {
                item.Metrics.ReloadTime = ParseDoubleLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Armour:", "Броня:"))
            {
                item.Metrics.RawArmour = ParseIntLeading(val);
                item.Metrics.Armour = item.Metrics.RawArmour;
            }
            else if (TryAfterColon(cleanLine, out val, "Evasion Rating:", "Уклонение:"))
            {
                item.Metrics.RawEvasion = ParseIntLeading(val);
                item.Metrics.Evasion = item.Metrics.RawEvasion;
            }
            else if (TryAfterColon(cleanLine, out val, "Energy Shield:", "Энергетический щит:"))
            {
                var es = ParseIntLeading(val);
                item.Metrics.RawEnergyShield = Math.Max(item.Metrics.RawEnergyShield, es);
                item.Metrics.EnergyShield = item.Metrics.RawEnergyShield;
            }
            else if (TryAfterColon(cleanLine, out val, "Runic Ward:", "Рунический барьер:"))
            {
                var rw = ParseIntLeading(val);
                if (item.Metrics.RawEnergyShield == 0)
                    hasRunicWardOnly = true;
                item.Metrics.RawEnergyShield = Math.Max(item.Metrics.RawEnergyShield, rw);
                item.Metrics.EnergyShield = item.Metrics.RawEnergyShield;
            }
            else if (TryAfterColon(cleanLine, out val, "Block chance:", "Chance to Block:", "Шанс блока:"))
            {
                item.Metrics.BlockChance = ParseIntLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Spirit:", "Дух:"))
            {
                item.Metrics.Spirit = ParseIntLeading(val);
            }
            else if (TryAfterColon(cleanLine, out val, "Sockets:", "Гнёзда:", "Гнезда:"))
            {
                item.Metrics.AugmentSockets = Math.Max(item.Metrics.AugmentSockets, CountSockets(cleanLine));
            }
            else if (TryAfterColon(cleanLine, out val, "Charm Slots:", "Ячейки оберегов:", "Radius:", "Радиус:"))
            {
                // Recognized non-mod property lines
            }
        }

        // PoE 2 Quality is a multiplicative MORE multiplier: (1 + Q / 100).
        // Both GGG pathofexile.com/trade2 (extended.pdps / dps / ar / ev / es) and Exiled Exchange 2 normalize
        // modifiable (!Corrupted && !Mirrored && !Sanctified && !Unmodifiable) equipment with Q < 20% to @20% Quality!
        var isModifiable = !item.Corrupted && !item.Mirrored && !item.Sanctified && !item.Unmodifiable;
        var currentQual = Math.Max(0, item.Quality);
        var normalizeToQ20 = isModifiable && currentQual < 20;
        var q20Factor = normalizeToQ20 ? (1.20 / (1.0 + currentQual / 100.0)) : 1.0;

        if (normalizeToQ20)
        {
            if (item.Metrics.RawArmour > 0)
            {
                item.Metrics.Armour = (int)Math.Floor(item.Metrics.RawArmour * q20Factor + 1e-9);
                item.Metrics.IsQualityNormalizedTo20 = true;
            }
            if (item.Metrics.RawEvasion > 0)
            {
                item.Metrics.Evasion = (int)Math.Floor(item.Metrics.RawEvasion * q20Factor + 1e-9);
                item.Metrics.IsQualityNormalizedTo20 = true;
            }
            if (item.Metrics.RawEnergyShield > 0 && !hasRunicWardOnly)
            {
                item.Metrics.EnergyShield = (int)Math.Floor(item.Metrics.RawEnergyShield * q20Factor + 1e-9);
                item.Metrics.IsQualityNormalizedTo20 = true;
            }
        }

        var physAvgRaw = (physMinSum + physMaxSum) * 0.5;
        if (item.Metrics.AttacksPerSecond > 0.01 && (physAvgRaw > 0 || elemAvg > 0 || chaosAvg > 0))
        {
            var aps = item.Metrics.AttacksPerSecond;
            var rawPdps = Math.Round(physAvgRaw * aps, 2);
            var edps = Math.Round(elemAvg * aps, 2);
            var cdps = Math.Round(chaosAvg * aps, 2);

            double effectivePhysAvg = physAvgRaw;
            if (normalizeToQ20 && physAvgRaw > 0)
            {
                effectivePhysAvg = physAvgRaw * q20Factor;
                item.Metrics.IsQualityNormalizedTo20 = true;
            }

            var q20Pdps = Math.Round(effectivePhysAvg * aps, 2);
            item.Metrics.RawPhysicalDps = Math.Round(rawPdps, 2);
            item.Metrics.RawTotalDps = Math.Round(rawPdps + edps + cdps, 2);
            item.Metrics.PhysicalDps = q20Pdps;
            item.Metrics.ElementalDps = edps;
            item.Metrics.ChaosDps = cdps;
            item.Metrics.TotalDps = Math.Round(q20Pdps + edps + cdps, 2);
        }
    }

    private static (double MinSum, double MaxSum) SumDamageRangeBounds(string val)
    {
        double minSum = 0, maxSum = 0;
        foreach (var part in val.Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (Match m in AnyDamageRangeRegex().Matches(part))
            {
                var loDigits = StripNonDigits(m.Groups[1].Value);
                var hiDigits = StripNonDigits(m.Groups[2].Value);
                if (double.TryParse(loDigits, NumberStyles.None, CultureInfo.InvariantCulture, out var lo) &&
                    double.TryParse(hiDigits, NumberStyles.None, CultureInfo.InvariantCulture, out var hi))
                {
                    minSum += lo;
                    maxSum += hi;
                }
            }
        }
        return (minSum, maxSum);
    }

    private static double SumRangeAverages(string val)
    {
        var (lo, hi) = SumDamageRangeBounds(val);
        return (lo + hi) * 0.5;
    }

    private static string StripNonDigits(string s)
    {
        Span<char> buf = stackalloc char[s.Length];
        var n = 0;
        foreach (var ch in s)
        {
            if (char.IsAsciiDigit(ch))
                buf[n++] = ch;
        }
        return new string(buf[..n]);
    }

    private static bool TryAfterColon(string line, out string value, params string[] prefixes)
    {
        foreach (var p in prefixes)
        {
            if (line.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            {
                value = line[p.Length..].Trim();
                return true;
            }
        }
        value = string.Empty;
        return false;
    }

    private static int ParseIntLeading(string val)
    {
        var clean = val.Trim().TrimStart('+');
        var m = LeadingFormattedIntRegex().Match(clean);
        if (!m.Success)
            return 0;

        var digits = StripNonDigits(m.Value);
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static double ParseDoubleLeading(string val)
    {
        var clean = val.Trim().TrimStart('+')
            .Replace(" ", string.Empty)
            .Replace("\u00A0", string.Empty)
            .Replace("\u202F", string.Empty)
            .Replace(",", ".");
        var m = LeadingNumberRegex().Match(clean);
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d
            : 0.0;
    }

    private static bool TryParseSingleIntLine(string[] lines, string enPrefix, string ruPrefix, out int value)
    {
        value = 0;
        if (lines.Length != 1)
            return false;

        if (TryAfterColon(lines[0], out var val, enPrefix, ruPrefix))
        {
            value = ParseIntLeading(val);
            return value > 0;
        }
        return false;
    }

    private static int CountSockets(string line)
    {
        var idx = line.IndexOf(':');
        if (idx < 0)
            return 0;

        var right = line[(idx + 1)..].Trim();
        if (string.IsNullOrEmpty(right))
            return 0;

        var tokens = right.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        return tokens.Length;
    }

    private static bool IsFlagLine(string line, ParsedPoe2Item item)
    {
        switch (line.Trim().ToLowerInvariant())
        {
            case "corrupted" or "осквернено" or "twice corrupted" or "double corrupted" or "дважды осквернено":
                item.Corrupted = true;
                return true;
            case "mirrored" or "отражено":
                item.Mirrored = true;
                return true;
            case "sanctified" or "освящено":
                item.Sanctified = true;
                return true;
            case "unidentified" or "не опознано" or "неопознано":
                item.Identified = false;
                return true;
            case "fractured item" or "расколотый предмет":
                item.Fractured = true;
                return true;
            case "desecrated" or "очернённое":
                item.Desecrated = true;
                return true;
            case "unmodifiable" or "неизменяемый":
                item.Unmodifiable = true;
                return true;
            case "foil unique" or "особый уникальный предмет":
                item.IsFoil = true;
                return true;
            default:
                return false;
        }
    }

    private static bool IsImplicitBlockHint(string[] lines)
    {
        foreach (var l in lines)
        {
            if (l.Contains("(implicit)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(enchant)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(enhancement)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(rune)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(added rune)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(собственное)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(улучшение)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(руна)", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("(добавленная руна)", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private readonly record struct AdvancedHeaderInfo(
        bool HasDomain,
        ModDomain Domain,
        string GenerationTag,
        string AffixName,
        string TierTag);

    private static AdvancedHeaderInfo ParseAdvancedHeader(string pendingAdvancedHeader)
    {
        if (string.IsNullOrWhiteSpace(pendingAdvancedHeader) || !IsAdvancedHeaderLine(pendingAdvancedHeader))
            return new AdvancedHeaderInfo(false, ModDomain.Explicit, string.Empty, string.Empty, string.Empty);

        var inner = pendingAdvancedHeader.Trim()[1..^1].Trim();
        var dashIdx = inner.IndexOf('\u2014');
        var modText = dashIdx >= 0 ? inner[..dashIdx].Trim() : inner;

        var affixName = string.Empty;
        var qMatch = QuotedAffixNameRegex().Match(modText);
        if (qMatch.Success)
        {
            affixName = qMatch.Groups[1].Value;
            modText = QuotedAffixNameRegex().Replace(modText, " ");
        }

        var tierTag = ExtractTierTag(modText);
        var genTag = string.Empty;
        var hasDomain = false;
        var domain = ModDomain.Explicit;

        // Check prefixes first (Fractured / Desecrated / Crafted can combine with Prefix/Suffix)
        if (modText.Contains("Fractured", StringComparison.OrdinalIgnoreCase) ||
            modText.Contains("Расколот", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            domain = ModDomain.Fractured;
        }
        else if (modText.Contains("Desecrated", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Очернён", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Очернен", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            domain = ModDomain.Desecrated;
        }
        else if (modText.Contains("Crafted", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Ремесл", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            domain = ModDomain.Crafted;
        }

        // Corruption Enhancement / Corrupted Modifier / Улучшение от осквернения -> Enchant (never Desecrated!)
        if (modText.Contains("Corruption Enhancement", StringComparison.OrdinalIgnoreCase) ||
            modText.Contains("Corrupted Enhancement", StringComparison.OrdinalIgnoreCase) ||
            modText.Contains("Corrupted Modifier", StringComparison.OrdinalIgnoreCase) ||
            modText.Contains("Corrupted Implicit", StringComparison.OrdinalIgnoreCase) ||
            modText.Contains("Улучшение от осквернения", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            domain = ModDomain.Enchant;
            genTag = "Corrupted";
        }
        else if (modText.Contains("Implicit", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Собствен", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            domain = ModDomain.Implicit;
        }
        else if (modText.Contains("Enhancement", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Enchant", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Улучшение", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Зачарован", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            domain = ModDomain.Enchant;
        }
        else if (modText.Contains("Rune", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Augment", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Рун", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Усилен", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            domain = ModDomain.Rune;
        }
        else if (modText.Contains("Unique Modifier", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Vaal Unique Modifier", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Уникальное свойство", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            if (domain == ModDomain.Explicit)
                domain = ModDomain.Explicit;
            genTag = "Unique";
        }
        else if (modText.Contains("Prefix", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Префикс", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            genTag = "Prefix";
        }
        else if (modText.Contains("Suffix", StringComparison.OrdinalIgnoreCase) ||
                 modText.Contains("Суффикс", StringComparison.OrdinalIgnoreCase))
        {
            hasDomain = true;
            genTag = "Suffix";
        }

        return new AdvancedHeaderInfo(hasDomain, domain, genTag, affixName, tierTag);
    }

    private static ModDomain GetSearchDomain(ModDomain originalDomain, string? tradeCategory)
    {
        if (originalDomain is ModDomain.Explicit or ModDomain.Fractured or ModDomain.Desecrated or ModDomain.Crafted)
        {
            return tradeCategory == "sanctum.relic" ? ModDomain.Sanctum : ModDomain.Explicit;
        }
        return originalDomain;
    }

    private static string? BuildItemHint(ParsedPoe2Item item)
    {
        var name = item.EffectiveSearchName;
        var baseType = item.EffectiveSearchBaseType;
        if (string.IsNullOrWhiteSpace(name))
            return string.IsNullOrWhiteSpace(baseType) ? null : baseType;
        if (string.IsNullOrWhiteSpace(baseType) || string.Equals(name, baseType, StringComparison.OrdinalIgnoreCase))
            return name;
        return $"{name} {baseType}";
    }

    private static IReadOnlyList<StatDefinition> TryMatchModCandidatesStrict(
        TradeMetadataService? metadata,
        string skeleton,
        ModDomain searchDomain,
        ModDomain originalDomain,
        string generationTag,
        string? tradeCategory,
        string? itemHint,
        out bool isNegated)
    {
        isNegated = false;
        if (metadata == null)
            return Array.Empty<StatDefinition>();

        var matched = metadata.MatchModCandidatesWithNegation(skeleton, searchDomain, out isNegated, tradeCategory, itemHint);
        if (matched.Count > 0)
            return matched;

        // Strict Explicit family fallback only: NEVER fall back to Implicit, Enchant, Rune, or Skill!
        if (searchDomain == ModDomain.Explicit)
        {
            if (originalDomain is ModDomain.Fractured or ModDomain.Desecrated or ModDomain.Crafted)
                return metadata.MatchModCandidatesWithNegation(skeleton, originalDomain, out isNegated, tradeCategory, itemHint);

            if (string.IsNullOrEmpty(generationTag))
            {
                foreach (var altExplicitFamily in new[] { ModDomain.Desecrated, ModDomain.Fractured, ModDomain.Crafted })
                {
                    matched = metadata.MatchModCandidatesWithNegation(skeleton, altExplicitFamily, out isNegated, tradeCategory, itemHint);
                    if (matched.Count > 0)
                        return matched;
                }
            }
        }

        return Array.Empty<StatDefinition>();
    }

    private static ModDomain ParseGroupToDomain(string group, ModDomain fallback) => group.ToLowerInvariant() switch
    {
        "implicit" => ModDomain.Implicit,
        "fractured" => ModDomain.Fractured,
        "enchant" => ModDomain.Enchant,
        "rune" or "augment" => ModDomain.Rune,
        "crafted" => ModDomain.Crafted,
        "desecrated" => ModDomain.Desecrated,
        "sanctum" => ModDomain.Sanctum,
        "skill" => ModDomain.Skill,
        "pseudo" => ModDomain.Pseudo,
        "explicit" => ModDomain.Explicit,
        _ => fallback
    };

    private static bool IsIgnoredDescriptiveLine(string line, ParsedPoe2Item item)
    {
        if (string.IsNullOrWhiteSpace(line))
            return true;

        var lower = line.Trim().ToLowerInvariant();
        if (lower.StartsWith("place into an allocated jewel socket", StringComparison.Ordinal) ||
            lower.StartsWith("place into an empty", StringComparison.Ordinal) ||
            lower.StartsWith("right click to", StringComparison.Ordinal) ||
            lower.StartsWith("shift click to unstack", StringComparison.Ordinal) ||
            lower.StartsWith("can be instilled", StringComparison.Ordinal) ||
            lower.StartsWith("can be placed in", StringComparison.Ordinal) ||
            lower.StartsWith("can only be equipped", StringComparison.Ordinal) ||
            lower.StartsWith("only one can be equipped", StringComparison.Ordinal) ||
            lower.StartsWith("can be used in a personal map device", StringComparison.Ordinal) ||
            lower.StartsWith("travel to the", StringComparison.Ordinal) ||
            lower.StartsWith("hold ctrl", StringComparison.Ordinal) ||
            lower.StartsWith("you cannot use this item", StringComparison.Ordinal) ||
            lower.StartsWith("вы не можете использовать этот предмет", StringComparison.Ordinal) ||
            lower.StartsWith("щёлкните правой", StringComparison.Ordinal) ||
            lower.StartsWith("щелкните правой", StringComparison.Ordinal) ||
            lower.StartsWith("поместите в гнездо", StringComparison.Ordinal) ||
            lower.StartsWith("поместите в пустое", StringComparison.Ordinal) ||
            lower.StartsWith("можно использовать в личной машине", StringComparison.Ordinal) ||
            lower.StartsWith("можно использовать в машине картоходца", StringComparison.Ordinal) ||
            lower.StartsWith("зажмите ctrl", StringComparison.Ordinal))
        {
            return true;
        }

        return item.Rarity == Poe2ItemRarity.Currency && lower.Contains("stack") && lower.Contains("shift");
    }

    private static bool LooksLikeUniqueFlavourLine(string rawLine, TradeMetadataService? metadata, string? tradeCategory)
    {
        // Flavour lines almost never contain digits, '%', '+', or ':' and won't match any stat template
        if (rawLine.Any(char.IsDigit) || rawLine.Contains('%') || rawLine.Contains('+'))
            return false;

        var clean = StatTextNormalizer.StripClipboardSuffixes(rawLine, out _, out _, out _);
        var skel = StatTextNormalizer.ToCanonicalSkeleton(clean, out _);
        if (metadata != null && metadata.MatchModAnyDomain(skel, tradeCategory) != null)
            return false;

        return true;
    }

    private static string ExtractTierTag(string advancedHeader)
    {
        if (string.IsNullOrWhiteSpace(advancedHeader))
            return string.Empty;
        var m = TierOrLevelRegex().Match(advancedHeader);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var num) && num > 0)
            return $"T{num}";
        return string.Empty;
    }

    public static bool IsDiscreteSmallMod(ParsedItemMod mod, string? tradeCategory, double val)
    {
        var isUsesRemaining = tradeCategory == "map.tablet" &&
                              (mod.Skeleton.Contains("uses remaining", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("use remaining", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("осталось применен", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("осталось заряд", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("использован", StringComparison.Ordinal));
        if (isUsesRemaining)
            return true;

        if (Math.Abs(val - Math.Round(val)) >= 0.001 || Math.Abs(val) < 1 || Math.Abs(val) > 5)
            return false;

        if (mod.Skeleton.Contains('%'))
            return false;

        // On Tablets / Waystones / Logbooks, every non-percentage integer roll 1..5
        // (e.g. "2 additional times", "2 additional Shrines", "3 additional Clasped Hands", "2 Remnants") is discrete!
        if (tradeCategory is "map.tablet" or "map.waystone" or "map.logbook")
            return true;

        var sk = mod.Skeleton;
        return mod.CleanText.Contains("Level", StringComparison.OrdinalIgnoreCase) ||
               mod.CleanText.Contains("уровн", StringComparison.OrdinalIgnoreCase) ||
               sk.Contains("additional ", StringComparison.Ordinal) ||
               sk.Contains("дополнительн", StringComparison.Ordinal) ||
               sk.Contains("projectile", StringComparison.Ordinal) ||
               sk.Contains("стрел", StringComparison.Ordinal) ||
               sk.Contains("снаряд", StringComparison.Ordinal) ||
               sk.Contains("charm slot", StringComparison.Ordinal) ||
               sk.Contains("ячейки оберег", StringComparison.Ordinal) ||
               sk.Contains("ячеек оберег", StringComparison.Ordinal) ||
               sk.Contains("remnant", StringComparison.Ordinal) ||
               sk.Contains("реликт", StringComparison.Ordinal) ||
               sk.Contains("socket", StringComparison.Ordinal) ||
               sk.Contains("гнезд", StringComparison.Ordinal) ||
               sk.Contains("curse", StringComparison.Ordinal) ||
               sk.Contains("проклят", StringComparison.Ordinal) ||
               sk.Contains("cooldown use", StringComparison.Ordinal) ||
               mod.CleanText.Contains("Maximum", StringComparison.OrdinalIgnoreCase);
    }

    private static void AssignDefaultFilterAndCheckState(ParsedItemMod mod, ParsedPoe2Item item, double minRollRatio)
    {
        var isUsesRemaining = item.TradeCategory == "map.tablet" &&
                              (mod.Skeleton.Contains("uses remaining", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("use remaining", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("осталось применен", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("осталось заряд", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("использован", StringComparison.Ordinal));

        if (mod.Values.Count > 0)
        {
            var isRangePair = mod.Values.Count == 2 &&
                              (mod.Skeleton.Contains("# to #", StringComparison.Ordinal) ||
                               mod.Skeleton.Contains("от # до #", StringComparison.Ordinal));
            var val = isRangePair
                ? (mod.Values[0] + mod.Values[1]) * 0.5
                : mod.Values[0];
            var isDiscreteSmall = IsDiscreteSmallMod(mod, item.TradeCategory, val);

            var tol = Math.Max(0.0, 1.0 - minRollRatio);
            if (mod.BetterDirection == StatBetterDirection.NegativeRoll)
            {
                mod.FilterMax = isDiscreteSmall || tol <= 0.0001
                    ? val
                    : Math.Ceiling(val + Math.Abs(val) * tol);
            }
            else
            {
                if (isDiscreteSmall)
                    mod.FilterMin = val;
                else if (val > 0)
                    mod.FilterMin = tol <= 0.0001 ? val : Math.Floor(val * minRollRatio);
                else
                    mod.FilterMin = val;
            }
        }

        // Smart initial checkbox selection:
        // - Uniques: auto-check Enchants (Corruption Enhancements / Distilled Anoints), variant-defining '|' stats
        //   (e.g. Pale Sovereign's Demand Affinities, Megalomaniac Notables, Prism of Belief), and '# uses remaining' on Unique Tablets;
        //   never hide Enchants under const-roll hiding; hide non-variable Unique explicit/implicit stats per EE2 rules.
        if (item.Rarity == Poe2ItemRarity.Unique)
        {
            var isVariantPipe = mod.MatchedStat != null && mod.MatchedStat.Id.Contains('|', StringComparison.Ordinal);
            var isUniqueEnchant = mod.Domain == ModDomain.Enchant && mod.MatchedStat != null &&
                                  mod.BetterDirection != StatBetterDirection.NegativeRoll;
            var autoCheck = isVariantPipe || isUsesRemaining || isUniqueEnchant;

            if (!isUsesRemaining &&
                mod.Domain != ModDomain.Enchant &&
                ((mod.HasRollBounds && mod.RollBoundMin == mod.RollBoundMax) ||
                 (mod.Values.Count == 0 && !isVariantPipe)))
            {
                mod.IsHiddenByDefault = true;
                mod.HiddenReason = "filters.hide_const_roll";
                mod.IsChecked = false;
                mod.IsSmartPriority = false;
                return;
            }

            mod.IsSmartPriority = autoCheck;
            mod.IsChecked = autoCheck;
            return;
        }

        var sk = mod.Skeleton;
        var isNonPlayerTarget = sk.Contains("minion") || sk.Contains("shade") || sk.Contains("totem") ||
                                sk.Contains("monster") || sk.Contains("ally") || sk.Contains("allies") ||
                                sk.Contains("приспешн") || sk.Contains("тени") || sk.Contains("тотем");
        // On Precursor Tablets (max 2 prefixes + 2 suffixes), every beneficial explicit mod defines the Tablet's value
        // (Ritual rerolls/Tribute/Omens, Breach density/Hands/Splinters, Delirium fog/Mirrors, Expedition Remnants/Runic,
        //  Abyss/Overseer/Irradiated/Quantity/Rarity/Pack Size/Experience), while downside mods (NegativeRoll) stay unchecked!
        var isBeneficialTabletExplicit =
            item.TradeCategory == "map.tablet" &&
            mod.MatchedStat != null &&
            mod.Domain is ModDomain.Explicit or ModDomain.Fractured or ModDomain.Desecrated or ModDomain.Crafted or ModDomain.Enchant &&
            mod.BetterDirection != StatBetterDirection.NegativeRoll;
        var isEndgameExpeditionOrMapRoll =
            isBeneficialTabletExplicit ||
            ((item.TradeCategory is "map.logbook" or "map.waystone") &&
             (sk.Contains("expedition") || sk.Contains("remnant") || sk.Contains("runic monster") ||
              sk.Contains("logbook") || sk.Contains("verisium") ||
              sk.Contains("экспедиц") || sk.Contains("реликт") || sk.Contains("руническ") ||
              sk.Contains("журнал") || sk.Contains("веризи")));

        var isHighTierSpellDmg =
            (sk == "#% increased spell damage" || sk == "#% увеличение урона от чар") &&
            (mod.TierTag is "T1" or "T2" || (mod.Values.Count > 0 && mod.Values[0] >= 70));
        var isHighTierMana =
            !isNonPlayerTarget &&
            (((sk == "# to maximum mana" || sk == "# к максимуму маны") &&
              (mod.TierTag is "T1" or "T2" || (mod.Values.Count > 0 && mod.Values[0] >= 135))) ||
             sk.Contains("increased maximum mana") ||
             sk.Contains("увеличение максимума маны"));
        var isExtraDamageRoll =
            (sk.Contains("gain #% of") && sk.Contains("as extra")) ||
            sk.Contains("урона в виде дополнительного");
        var isAdditionalProjectileRoll =
            sk.Contains("additional arrow") ||
            sk.Contains("additional projectile") ||
            (sk.Contains("дополнительн") && (sk.Contains("стрел") || sk.Contains("снаряд")));
        var isBeltMultiCharm =
            item.TradeCategory == "accessory.belt" &&
            (sk.Contains("charm slot") || sk.Contains("ячейки оберег") || sk.Contains("ячеек оберег")) &&
            mod.Values.Count > 0 && mod.Values[0] >= 2;

        var isCorruptedOrAddedEnchant =
            mod.Domain == ModDomain.Enchant &&
            mod.MatchedStat != null &&
            mod.BetterDirection != StatBetterDirection.NegativeRoll &&
            (mod.GenerationTag == "Corrupted" || item.Corrupted || item.TradeCategory == "accessory.amulet");

        var isCoreRoll =
            isCorruptedOrAddedEnchant ||
            (!isNonPlayerTarget && (sk.Contains("maximum life") || sk.Contains("максимуму здоровья"))) ||
            (!isNonPlayerTarget && (sk.Contains("energy shield") || sk.Contains("энергетического щита"))) ||
            sk.Contains("to spirit") || sk.Contains("к духу") ||
            sk.Contains("movement speed") || sk.Contains("скорости передвижения") ||
            sk.Contains("level of all") || sk.Contains("уровню всех") ||
            sk.Contains("more spell") || sk.Contains("больше урона от чар") ||
            (sk.Contains("больше урона") && sk.Contains("от чар")) ||
            isHighTierSpellDmg ||
            isHighTierMana ||
            isExtraDamageRoll ||
            isAdditionalProjectileRoll ||
            isBeltMultiCharm ||
            sk.Contains("critical") || sk.Contains("критического") ||
            sk.Contains("attack speed") || sk.Contains("cast speed") ||
            sk.Contains("скорости атаки") || sk.Contains("скорости сотворения") ||
            sk.Contains("rarity of items") || sk.Contains("редкости найденных") ||
            sk.Contains("all elemental resistances") || sk.Contains("сопротивлению всем стихиям") ||
            sk.Contains("chaos resistance") || sk.Contains("сопротивлению хаосу") ||
            (mod.Domain == ModDomain.Explicit && isEndgameExpeditionOrMapRoll) ||
            (item.TradeCategory == "map.tablet" && mod.Domain == ModDomain.Implicit &&
             (sk.Contains("uses remaining") || sk.Contains("use remaining") ||
              sk.Contains("осталось применен") || sk.Contains("осталось заряд") || sk.Contains("использован")));

        // If weapon has DPS, don't check individual local flat/phys%/attack-speed/crit-chance mods by default —
        // they are already factored into weapon DPS / pDPS / eDPS & header properties (Exiled Exchange 2 WEAPON_STATS parity),
        // while keeping global mods like Critical Damage Bonus, +Level of Skills, Elemental Damage with Attacks, etc. checked!
        var isLocalCritChance = sk.Contains("critical hit chance") || sk.Contains("critical strike chance") ||
                                sk.Contains("шансу критического") || sk.Contains("шанса критического") ||
                                sk.Contains("шансу крит.") || sk.Contains("шанса крит.");
        var isLocalAddedDmg = (sk.Contains("adds # to #") || sk.Contains("добавляет от # до #")) &&
                              !sk.Contains("to spells") && !sk.Contains("к чарам");
        var isLocalWeaponRoll = item.Metrics.HasWeaponDps &&
                                mod.Domain is ModDomain.Explicit or ModDomain.Fractured or ModDomain.Desecrated or ModDomain.Crafted or ModDomain.Implicit or ModDomain.Enchant &&
                                (sk.Contains("physical damage") || sk.Contains("физического урона") ||
                                 isLocalAddedDmg ||
                                 sk.Contains("attack speed") || sk.Contains("скорости атаки") ||
                                 isLocalCritChance);

        // Exiled Exchange 2 ARMOUR_STATS parity:
        // On armour/shield/focus pieces with header defences (AR/EV/ES/Block), local flat & % increased defence mods
        // are already baked into the @20% Q defence chips (EsChip/ArmourChip/EvasionChip), so don't double-filter them!
        var isLocalArmourDefenceRoll = IsLocalArmourDefenceMod(mod, item);

        var effectiveSmart = isCoreRoll && !isLocalWeaponRoll && !isLocalArmourDefenceRoll && mod.Domain != ModDomain.Rune;
        mod.IsSmartPriority = effectiveSmart;
        mod.IsChecked = effectiveSmart;
    }

    private static bool IsLocalArmourDefenceMod(ParsedItemMod mod, ParsedPoe2Item item)
    {
        if (!item.Metrics.HasDefences)
            return false;

        var cat = item.TradeCategory;
        if (string.IsNullOrWhiteSpace(cat) ||
            !cat.StartsWith("armour.", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("armour.quiver", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (mod.Domain is ModDomain.Pseudo or ModDomain.Skill or ModDomain.Sanctum)
            return false;

        var id = mod.MatchedStat?.Id ?? string.Empty;
        if (!string.IsNullOrEmpty(id))
        {
            foreach (var localHash in LocalArmourStatHashes)
            {
                if (id.EndsWith(localHash, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return LocalArmourDefenceSkeletons.Contains(mod.Skeleton);
    }

    private static readonly string[] LocalArmourStatHashes =
    [
        "stat_4052037485", // # to maximum Energy Shield (Local)
        "stat_4015621042", // #% increased Energy Shield (Local)
        "stat_3484657501", // # to Armour (Local)
        "stat_1062208444", // #% increased Armour (Local)
        "stat_53045048",   // # to Evasion Rating (Local)
        "stat_124859000",  // #% increased Evasion Rating (Local)
        "stat_774059442",  // # to maximum Runic Ward (Local)
        "stat_2481353198", // #% increased Block chance (Local)
        "stat_3523867985", // #% increased Armour, Evasion and Energy Shield (Local)
        "stat_3321629045", // #% increased Armour and Energy Shield (Local)
        "stat_2451402625", // #% increased Armour and Evasion (Local)
        "stat_1999113864"  // #% increased Evasion and Energy Shield (Local)
    ];

    private static readonly HashSet<string> LocalArmourDefenceSkeletons = new(StringComparer.Ordinal)
    {
        "# to maximum energy shield",
        "# к максимуму энергетического щита",
        "#% increased energy shield",
        "#% увеличение энергетического щита",
        "# to armour",
        "# к броне",
        "#% increased armour",
        "#% увеличение брони",
        "# to evasion rating",
        "# к уклонению",
        "#% increased evasion rating",
        "#% увеличение уклонения",
        "#% increased block chance",
        "#% увеличение шанса блока",
        "#% increased armour, evasion and energy shield",
        "#% увеличение брони, уклонения и энергетического щита",
        "#% increased armour and energy shield",
        "#% увеличение брони и энергетического щита",
        "#% increased armour and evasion",
        "#% увеличение брони и уклонения",
        "#% increased evasion and energy shield",
        "#% увеличение уклонения и энергетического щита"
    };

    private static void SynthesizePseudoMods(ParsedPoe2Item item, TradeMetadataService? metadata, double minRollRatio)
    {
        if (item.Rarity is not (Poe2ItemRarity.Rare or Poe2ItemRarity.Magic))
            return;

        double fire = 0, cold = 0, light = 0, chaos = 0;
        double str = 0, dex = 0, intel = 0;
        var eleTypesCount = 0;
        var attrTypesCount = 0;

        foreach (var m in item.Mods)
        {
            if (m.Domain is ModDomain.Rune or ModDomain.Pseudo || m.Values.Count == 0)
                continue;

            var id = m.MatchedStat?.Id ?? string.Empty;
            var sk = m.Skeleton;
            var val = m.Values[0];

            if (sk.Contains("minion") || sk.Contains("monster") || sk.Contains("while ") ||
                sk.Contains("приспешн") || sk.Contains("монстр") || sk.Contains("пока "))
            {
                continue;
            }

            if (id.EndsWith("stat_3372524247", StringComparison.Ordinal) || sk == "#% to fire resistance" || sk == "#% к сопротивлению огню")
            {
                fire += val;
                eleTypesCount++;
            }
            else if (id.EndsWith("stat_4220027924", StringComparison.Ordinal) || sk == "#% to cold resistance" || sk == "#% к сопротивлению холоду")
            {
                cold += val;
                eleTypesCount++;
            }
            else if (id.EndsWith("stat_1671376347", StringComparison.Ordinal) || sk == "#% to lightning resistance" || sk == "#% к сопротивлению молнии")
            {
                light += val;
                eleTypesCount++;
            }
            else if (id.EndsWith("stat_2901986750", StringComparison.Ordinal) || sk == "#% to all elemental resistances" || sk == "#% к сопротивлению всем стихиям")
            {
                fire += val;
                cold += val;
                light += val;
                eleTypesCount += 3;
            }
            else if (id.EndsWith("stat_2923486259", StringComparison.Ordinal) || sk == "#% to chaos resistance" || sk == "#% к сопротивлению хаосу")
            {
                chaos += val;
            }
            else if (id.EndsWith("stat_4080418644", StringComparison.Ordinal) || sk == "# to strength" || sk == "# к силе")
            {
                str += val;
                attrTypesCount++;
            }
            else if (id.EndsWith("stat_3261801346", StringComparison.Ordinal) || sk == "# to dexterity" || sk == "# к ловкости")
            {
                dex += val;
                attrTypesCount++;
            }
            else if (id.EndsWith("stat_328541901", StringComparison.Ordinal) || sk == "# to intelligence" || sk == "# к интеллекту")
            {
                intel += val;
                attrTypesCount++;
            }
            else if (id.EndsWith("stat_1379411836", StringComparison.Ordinal) ||
                     id.EndsWith("stat_2897413282", StringComparison.Ordinal) ||
                     sk == "# to all attributes" || sk == "# ко всем характеристикам")
            {
                str += val;
                dex += val;
                intel += val;
                attrTypesCount += 3;
            }
        }

        var totalEle = fire + cold + light;
        if (eleTypesCount >= 2 && totalEle >= 25)
        {
            var pseudoDef = metadata?.GetStatById("pseudo.pseudo_total_elemental_resistance")
                            ?? new StatDefinition("pseudo.pseudo_total_elemental_resistance", "+#% total Elemental Resistance", "pseudo", "+#% total elemental resistance", false);
            item.Mods.Insert(0, new ParsedItemMod
            {
                RawText = $"+{totalEle:0}% total Elemental Resistance",
                CleanText = $"+{totalEle:0}% total Elemental Resistance (сумма стихийных резистов)",
                Skeleton = pseudoDef.Skeleton,
                Domain = ModDomain.Pseudo,
                Values = [totalEle],
                MatchedStat = pseudoDef,
                FilterMin = Math.Floor(totalEle * minRollRatio),
                IsChecked = true,
                IsSmartPriority = true,
                IsSynthesizedPseudo = true
            });

            // Uncheck individual ele res lines when pseudo sum is enabled so search finds equivalent tri/dual-res gear!
            foreach (var m in item.Mods)
            {
                if (!m.IsSynthesizedPseudo &&
                    (m.Skeleton.Contains("fire resistance") ||
                     m.Skeleton.Contains("cold resistance") ||
                     m.Skeleton.Contains("lightning resistance") ||
                     m.Skeleton.Contains("сопротивлению огню") ||
                     m.Skeleton.Contains("сопротивлению холоду") ||
                     m.Skeleton.Contains("сопротивлению молнии")))
                {
                    m.IsChecked = false;
                    m.IsSmartPriority = false;
                }
            }
        }

        var totalAttr = str + dex + intel;
        if (attrTypesCount >= 2 && totalAttr >= 30)
        {
            var pseudoAttr = metadata?.GetStatById("pseudo.pseudo_total_attributes")
                             ?? new StatDefinition("pseudo.pseudo_total_attributes", "+# total to Attributes", "pseudo", "+# total to attributes", false);
            item.Mods.Insert(totalEle >= 25 && eleTypesCount >= 2 ? 1 : 0, new ParsedItemMod
            {
                RawText = $"+{totalAttr:0} total to Attributes",
                CleanText = $"+{totalAttr:0} total to Attributes (сумма характеристик)",
                Skeleton = pseudoAttr.Skeleton,
                Domain = ModDomain.Pseudo,
                Values = [totalAttr],
                MatchedStat = pseudoAttr,
                FilterMin = Math.Floor(totalAttr * minRollRatio),
                IsChecked = false,
                IsSmartPriority = true,
                IsSynthesizedPseudo = true
            });
        }

        _ = chaos;
    }
}
