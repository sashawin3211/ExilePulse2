using System.Text.RegularExpressions;
using ExilePulse2.Core.Models;

namespace ExilePulse2.Core.Parsing;

public sealed record RuneshapeRewardRow(
    int RowNumber,
    int Quantity,
    string ItemName,
    string RawOcrLine,
    NinjaItemQuote? Quote,
    double UnitExalted,
    double TotalExalted,
    double TotalDivine,
    bool IsTopPick,
    bool IsSpecialNonCurrency,
    string StatusNote,
    string? GemName = null,
    int GemLevel = 0);

public sealed record RuneshapeScanResult(
    bool IsRuneshapeScreen,
    IReadOnlyList<RuneshapeRewardRow> Rows,
    double BestTotalExalted,
    string SummaryLine);

public static partial class RuneshapeOcrParser
{
    [GeneratedRegex(@"(?:^|\s)(?:(\d+)|[lIt])\s*[xх×]\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex QuantityItemRegex();

    [GeneratedRegex(@"(?:Skil{1,2}\s*Leve[l1]|(?:Уровень|Ур\.?)\s*(?:умения|камня)?)\s*(\d{1,2})\s*[:;\-]?\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SkillLevelGemRegex();

    [GeneratedRegex(@"^[^A-Za-zА-Яа-я0-9']+|[^A-Za-zА-Яа-я0-9')]+$", RegexOptions.Compiled)]
    private static partial Regex TrimNoiseRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRegex();

    private sealed record MutableRow(
        int Quantity,
        string ItemName,
        string RawOcrLine,
        NinjaItemQuote? Quote,
        double UnitExalted,
        double TotalExalted,
        double TotalDivine,
        bool IsSpecialNonCurrency,
        string StatusNote,
        string? GemName = null,
        int GemLevel = 0);

    public static RuneshapeScanResult ParseOcrLines(
        IReadOnlyList<string> rawLines,
        NinjaExchangeSnapshot snapshot,
        Func<string, string?>? ruToEnTranslator = null,
        IReadOnlyList<string>? knownGemNames = null)
    {
        if (rawLines == null || rawLines.Count == 0)
            return new RuneshapeScanResult(false, Array.Empty<RuneshapeRewardRow>(), 0, string.Empty);

        var isRuneshapeHeader = false;
        var sortedQuotes = snapshot.AllQuotes
            .Where(q => q.Name.Length >= 5 && q.ExaltedValue > 0 &&
                        !q.Category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(q => q.Name.Length)
            .ToList();

        var uniqueQuotes = snapshot.AllQuotes
            .Where(q => q.Name.Length >= 6 && q.ExaltedValue > 0 &&
                        q.Category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(q => q.Name.Length)
            .ToList();

        var parsed = new List<MutableRow>();
        var seenSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawLines)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var line = MultiSpaceRegex().Replace(raw.Trim(), " ");
            var lower = line.ToLowerInvariant();

            if (lower.Contains("runeshape") || lower.Contains("combinations") ||
                lower.Contains("комбинац") || lower.Contains("сочетан"))
            {
                isRuneshapeHeader = true;
                continue;
            }

            if (IsIgnoredUiLine(lower))
                continue;

            // Check "Skill Level 20: <Gem Name>" (Runic Skill Gems in Runeshape Combinations)
            var gemMatch = SkillLevelGemRegex().Match(line);
            if (gemMatch.Success &&
                int.TryParse(gemMatch.Groups[1].Value, out var gemLevel) &&
                gemLevel is >= 1 and <= 21)
            {
                var rawGem = CleanCandidate(gemMatch.Groups[2].Value);
                if (rawGem.Length >= 4)
                {
                    var resolvedGem = ResolveGemName(rawGem, ruToEnTranslator, knownGemNames);
                    var gemSig = $"gem|{gemLevel}|{resolvedGem}";
                    if (seenSignatures.Add(gemSig))
                    {
                        parsed.Add(new MutableRow(
                            1,
                            $"{resolvedGem} (Lvl {gemLevel})",
                            line,
                            null,
                            0,
                            0,
                            0,
                            false,
                            "⏳ Trade2...",
                            resolvedGem,
                            gemLevel));
                    }
                    continue;
                }
            }

            var m = QuantityItemRegex().Match(line);
            if (m.Success)
            {
                var qty = 1;
                if (m.Groups[1].Success && int.TryParse(m.Groups[1].Value, out var q) && q > 0 && q <= 9999)
                    qty = q;

                var candidate = CleanCandidate(m.Groups[2].Value);
                if (candidate.Length < 3)
                    continue;

                if (TryResolveQuote(candidate, snapshot, sortedQuotes, uniqueQuotes, ruToEnTranslator, allowFuzzy: true, out var quote))
                {
                    var unitEx = quote.ExaltedValue;
                    var totalEx = unitEx * qty;
                    var totalDiv = quote.DivineValue * qty;
                    var sig = $"{qty}|{quote.Name}";
                    if (seenSignatures.Add(sig))
                    {
                        parsed.Add(new MutableRow(
                            qty,
                            quote.Name,
                            line,
                            quote,
                            unitEx,
                            totalEx,
                            totalDiv,
                            false,
                            FormatPriceNote(qty, unitEx, totalEx, totalDiv)));
                    }
                    continue;
                }

                if (LooksLikeSpecialReward(candidate))
                {
                    var sig = $"{qty}|{candidate}";
                    if (seenSignatures.Add(sig))
                    {
                        parsed.Add(new MutableRow(
                            qty,
                            candidate,
                            line,
                            null,
                            0,
                            0,
                            0,
                            true,
                            "🎲 Уник / дроп"));
                    }
                    continue;
                }

                // Keep unrecognized Nx row so user sees OCR still read the row cleanly
                var fallbackSig = $"{qty}|{candidate}";
                if (candidate.Length >= 6 && seenSignatures.Add(fallbackSig))
                {
                    parsed.Add(new MutableRow(
                        qty,
                        candidate,
                        line,
                        null,
                        0,
                        0,
                        0,
                        false,
                        "Нет цены на poe.ninja"));
                }
                continue;
            }

            // Lines without "Nx " prefix: e.g. "Rare Unique Item" or direct currency/alloy/crest name
            var cleanedNoQty = CleanCandidate(line);
            if (LooksLikeSpecialReward(cleanedNoQty))
            {
                if (seenSignatures.Add($"1|{cleanedNoQty}"))
                {
                    parsed.Add(new MutableRow(
                        1,
                        cleanedNoQty,
                        line,
                        null,
                        0,
                        0,
                        0,
                        true,
                        "🎲 Уник / ролл"));
                }
                continue;
            }

            if (TryResolveQuote(cleanedNoQty, snapshot, sortedQuotes, uniqueQuotes, ruToEnTranslator, allowFuzzy: cleanedNoQty.Length >= 14, out var directQuote))
            {
                if (seenSignatures.Add($"1|{directQuote.Name}"))
                {
                    parsed.Add(new MutableRow(
                        1,
                        directQuote.Name,
                        line,
                        directQuote,
                        directQuote.ExaltedValue,
                        directQuote.ExaltedValue,
                        directQuote.DivineValue,
                        false,
                        FormatPriceNote(1, directQuote.ExaltedValue, directQuote.ExaltedValue, directQuote.DivineValue)));
                }
            }
        }

        var bestTotal = parsed.Count > 0 ? parsed.Max(r => r.TotalExalted) : 0.0;
        var markedBest = false;
        var finalRows = new List<RuneshapeRewardRow>(parsed.Count);

        for (var i = 0; i < parsed.Count; i++)
        {
            var r = parsed[i];
            var isTop = !markedBest && bestTotal > 0 && Math.Abs(r.TotalExalted - bestTotal) < 0.0001;
            if (isTop)
                markedBest = true;

            finalRows.Add(new RuneshapeRewardRow(
                i + 1,
                r.Quantity,
                r.ItemName,
                r.RawOcrLine,
                r.Quote,
                r.UnitExalted,
                r.TotalExalted,
                r.TotalDivine,
                isTop,
                r.IsSpecialNonCurrency,
                r.StatusNote,
                r.GemName,
                r.GemLevel));
        }

        var summary = BuildSummaryLine(finalRows);
        return new RuneshapeScanResult(isRuneshapeHeader || finalRows.Count > 0, finalRows, bestTotal, summary);
    }

    public static IReadOnlyList<RuneshapeRewardRow> RecomputeTopPick(IReadOnlyList<RuneshapeRewardRow> rows)
    {
        if (rows.Count == 0)
            return rows;

        var bestTotal = rows.Max(r => r.TotalExalted);
        var marked = false;
        var updated = new List<RuneshapeRewardRow>(rows.Count);
        foreach (var r in rows)
        {
            var isTop = !marked && bestTotal > 0 && Math.Abs(r.TotalExalted - bestTotal) < 0.0001;
            if (isTop)
                marked = true;
            updated.Add(r with { IsTopPick = isTop });
        }
        return updated;
    }

    public static string BuildSummaryLine(IReadOnlyList<RuneshapeRewardRow> rows)
    {
        var bestRow = rows.FirstOrDefault(r => r.IsTopPick);
        return bestRow != null
            ? $"Лучшее: #{bestRow.RowNumber} {(bestRow.Quantity > 1 ? $"{bestRow.Quantity}x " : "")}{bestRow.ItemName} ≈ {bestRow.StatusNote}"
            : (rows.Count > 0 ? $"Найдено вариантов: {rows.Count}" : string.Empty);
    }

    private static string ResolveGemName(
        string candidate,
        Func<string, string?>? ruToEnTranslator,
        IReadOnlyList<string>? knownGemNames)
    {
        var translated = ruToEnTranslator?.Invoke(candidate);
        var search = !string.IsNullOrWhiteSpace(translated) ? translated : candidate;

        if (knownGemNames == null || knownGemNames.Count == 0)
            return search;

        var exact = knownGemNames.FirstOrDefault(g => g.Equals(search, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
            return exact;

        // Handle partially tooltip-occluded names like "Hollow Sh..." -> "Hollow Shell", "Voltaic Barr..." -> "Voltaic Barrier"
        if (search.Length >= 6)
        {
            var prefixMatches = knownGemNames
                .Where(g => g.StartsWith(search, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (prefixMatches.Count == 1)
                return prefixMatches[0];

            // Try stripping last 1-2 clipped chars if OCR appended edge noise from overlapping tooltip border
            if (prefixMatches.Count == 0 && search.Length >= 8)
            {
                var trimmed = search[..^1].TrimEnd();
                prefixMatches = knownGemNames
                    .Where(g => g.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (prefixMatches.Count == 1)
                    return prefixMatches[0];
            }
        }

        // Fuzzy Levenshtein match for minor OCR typos
        if (search.Length >= 6)
        {
            var maxDist = search.Length >= 12 ? 2 : 1;
            string? best = null;
            var bestDist = int.MaxValue;
            foreach (var g in knownGemNames)
            {
                if (Math.Abs(g.Length - search.Length) > maxDist)
                    continue;
                var d = LevenshteinDistance(search, g, maxDist);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = g;
                    if (d == 1)
                        break;
                }
            }

            if (best != null && bestDist <= maxDist)
                return best;
        }

        return search;
    }

    private static bool TryResolveQuote(
        string candidate,
        NinjaExchangeSnapshot snapshot,
        IReadOnlyList<NinjaItemQuote> sortedExchangeQuotes,
        IReadOnlyList<NinjaItemQuote> sortedUniqueQuotes,
        Func<string, string?>? ruToEnTranslator,
        bool allowFuzzy,
        out NinjaItemQuote quote)
    {
        if (snapshot.QuotesByName.TryGetValue(candidate, out quote!))
            return true;

        var translated = ruToEnTranslator?.Invoke(candidate);
        if (!string.IsNullOrWhiteSpace(translated) && snapshot.QuotesByName.TryGetValue(translated, out quote!))
            return true;

        // Check if OCR prepended rune-glyph noise (e.g. "Ea Rare ... " or "II Prismatic Alloy")
        foreach (var q in sortedExchangeQuotes)
        {
            if (ContainsWholePhrase(candidate, q.Name))
            {
                quote = q;
                return true;
            }
        }

        foreach (var q in sortedUniqueQuotes)
        {
            if (ContainsWholePhrase(candidate, q.Name))
            {
                quote = q;
                return true;
            }
        }

        if (allowFuzzy && candidate.Length >= 6)
        {
            var maxDist = candidate.Length >= 12 ? 2 : 1;
            NinjaItemQuote? bestFuzzy = null;
            var bestDist = int.MaxValue;

            foreach (var q in sortedExchangeQuotes)
            {
                if (Math.Abs(q.Name.Length - candidate.Length) > maxDist)
                    continue;
                var d = LevenshteinDistance(candidate, q.Name, maxDist);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestFuzzy = q;
                    if (d == 1)
                        break;
                }
            }

            if (bestFuzzy != null && bestDist <= maxDist)
            {
                quote = bestFuzzy;
                return true;
            }
        }

        quote = null!;
        return false;
    }

    private static bool ContainsWholePhrase(string haystack, string needle)
    {
        var idx = haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return false;

        var leftOk = idx == 0 || !char.IsLetterOrDigit(haystack[idx - 1]);
        var rightIdx = idx + needle.Length;
        var rightOk = rightIdx == haystack.Length || !char.IsLetterOrDigit(haystack[rightIdx]);
        return leftOk && rightOk;
    }

    private static string CleanCandidate(string raw)
    {
        var s = TrimNoiseRegex().Replace(raw.Trim(), string.Empty);
        s = Regex.Replace(s, @"\bOrbof\b", "Orb of", RegexOptions.IgnoreCase);
        // Strip leading 1-2 char OCR rune-glyph artifacts + any newly exposed punctuation
        for (var pass = 0; pass < 2; pass++)
        {
            var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && parts[0].Length <= 2 && parts[0].All(c => !char.IsDigit(c)))
                s = TrimNoiseRegex().Replace(string.Join(' ', parts.Skip(1)), string.Empty);
            else
                break;
        }
        return s.Trim();
    }

    private static bool LooksLikeSpecialReward(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        var lower = candidate.ToLowerInvariant().Trim();
        if (lower.Length < 4)
            return false;
        if (lower == "rare item" || (lower.StartsWith("rare ", StringComparison.Ordinal) && lower.Contains("item")) ||
            lower.Contains("unique item") || lower.Contains("umque") || lower.Contains("foil unique") ||
            lower.Contains("unique weapon") || lower.Contains("unique armour") ||
            lower.Contains("unique accessory") || lower.Contains("unique jewel") ||
            lower.Contains("уникальн"))
        {
            return true;
        }

        // Generic Expedition Runeshape reward categories (EN & RU)
        if (lower is "runes" or "currency" or "forgemarks" or "forgemark" or "jewellery" or "jewelry" or
            "weapons" or "armour" or "armours" or "uniques" or "essences" or "gems" or "skill gems" or
            "support gems" or "soul cores" or "idols" or "socketables" or "waystones" or "tablets" or
            "logbooks" or "fragments" or "руны" or "валюта" or "клейма" or "клейма кузни" or
            "бижутерия" or "украшения" or "оружие" or "доспехи" or "самоцветы" or "камни умений")
        {
            return true;
        }

        if (lower.StartsWith("unique ", StringComparison.Ordinal) ||
            lower.StartsWith("rare ", StringComparison.Ordinal) ||
            lower.StartsWith("редк", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static bool IsIgnoredUiLine(string lower) =>
        lower.Contains("game paused") ||
        lower.Contains("monster level") ||
        lower.Contains("more than") ||
        lower.Contains("travel to the") ||
        lower.Contains("reach the") ||
        lower.Contains("defeat the") ||
        lower.Contains("complete the") ||
        lower == "chest" ||
        lower == "shield";

    private static string FormatPriceNote(int qty, double unitEx, double totalEx, double totalDiv)
    {
        var totalStr = totalDiv >= 0.75
            ? $"{totalDiv:0.##} div ({totalEx:0.#} ex)"
            : (totalEx >= 10 ? $"{totalEx:0.#} ex" : $"{totalEx:0.##} ex");
        return qty > 1
            ? $"{totalStr}  ({unitEx:0.##}/шт)"
            : totalStr;
    }

    private static int LevenshteinDistance(string a, string b, int cutoff)
    {
        var n = a.Length;
        var m = b.Length;
        if (Math.Abs(n - m) > cutoff)
            return cutoff + 1;

        var prev = new int[m + 1];
        var curr = new int[m + 1];
        for (var j = 0; j <= m; j++)
            prev[j] = j;

        for (var i = 1; i <= n; i++)
        {
            curr[0] = i;
            var rowMin = curr[0];
            var ca = char.ToLowerInvariant(a[i - 1]);

            for (var j = 1; j <= m; j++)
            {
                var cost = ca == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                var val = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                curr[j] = val;
                if (val < rowMin)
                    rowMin = val;
            }

            if (rowMin > cutoff)
                return cutoff + 1;

            (prev, curr) = (curr, prev);
        }

        return prev[m];
    }
}
