using System.Globalization;
using System.Text.RegularExpressions;
using ExilePulse2.Core.Models;

namespace ExilePulse2.Core.Parsing;

public static partial class StatTextNormalizer
{
    [GeneratedRegex(@"\[(?:[^\]|]+\|)?([^\]]+)\]", RegexOptions.Compiled)]
    private static partial Regex BracketLinkRegex();

    [GeneratedRegex(@"\s*\((implicit|fractured|enchant|enhancement|rune|added\s+rune|augment|crafted|desecrated|sanctum|skill|собственное|расколотый|улучшение|зачарование|руна|добавленная\s+руна|усиление|ремесло|очернённый|очернённое|осквернённый|осквернённое)\)\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DomainTagRegex();

    [GeneratedRegex(@"\s*\((augmented|unmet|улучшено)\)\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NonDomainTagRegex();

    [GeneratedRegex(@"([+-]?\d+(?:\.\d+)?)\s*\(\s*([+-]?\d+(?:\.\d+)?)(?:\s*-\s*([+-]?\d+(?:\.\d+)?))?\s*\)", RegexOptions.Compiled)]
    private static partial Regex AdvancedParensRollRegex();

    [GeneratedRegex(@"([+-]?\d+(?:\.\d+)?)\s*\[\s*([+-]?\d+(?:\.\d+)?)(?:\s*-\s*([+-]?\d+(?:\.\d+)?))?\s*\]", RegexOptions.Compiled)]
    private static partial Regex AdvancedBracketRollRegex();

    [GeneratedRegex(@"\(\s*T\d+\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TierSuffixRegex();

    [GeneratedRegex(@"\s*\(\.\.\.\)", RegexOptions.Compiled)]
    private static partial Regex EllipsisParensRegex();

    [GeneratedRegex(@"\s*\(\)", RegexOptions.Compiled)]
    private static partial Regex EmptyParensRegex();

    [GeneratedRegex(@"\s*(?:—|–|-)\s*(?:Unscalable(?:\s+Value)?|Неизменяемое(?:\s+значение)?|Немасштабируемое(?:\s+значение)?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex UnscalableSuffixRegex();

    [GeneratedRegex(@"\s*\(\s*(?:Unscalable(?:\s+Value)?|Неизменяемое(?:\s+значение)?|Немасштабируемое(?:\s+значение)?)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex UnscalableParensRegex();

    [GeneratedRegex(@"[+-]?\d+(?:\.\d+)?", RegexOptions.Compiled)]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"[+-]?#", RegexOptions.Compiled)]
    private static partial Regex SignedHashRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    public static string StripPoe2Markup(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var s = BracketLinkRegex().Replace(text, "$1");
        s = WhitespaceRegex().Replace(s, " ").Trim();
        return s;
    }

    public static string StripAdvancedRollRanges(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return string.Empty;

        // Advanced Ctrl+Alt+C tooltips can show "92(80-99)" or "92[80-99]" or "(T1)"
        var s = AdvancedParensRollRegex().Replace(line, "$1");
        s = AdvancedBracketRollRegex().Replace(s, "$1");
        s = TierSuffixRegex().Replace(s, string.Empty);
        return s.Trim();
    }

    public static bool ExtractAdvancedRollBounds(string line, out double? minBound, out double? maxBound)
    {
        minBound = null;
        maxBound = null;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var mins = new List<double>(2);
        var maxs = new List<double>(2);

        void Collect(MatchCollection matches)
        {
            foreach (Match m in matches)
            {
                if (!double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo))
                    continue;
                var hi = m.Groups[3].Success &&
                         double.TryParse(m.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedHi)
                    ? parsedHi
                    : lo;

                if (lo > hi)
                    (lo, hi) = (hi, lo);

                mins.Add(lo);
                maxs.Add(hi);
            }
        }

        Collect(AdvancedParensRollRegex().Matches(line));
        if (mins.Count == 0)
            Collect(AdvancedBracketRollRegex().Matches(line));

        if (mins.Count == 0)
            return false;

        minBound = mins.Count == 1 ? mins[0] : mins.Average();
        maxBound = maxs.Count == 1 ? maxs[0] : maxs.Average();
        return true;
    }

    public static string StripClipboardSuffixes(string line, out ModDomain detectedDomain, out bool hasExplicitDomainTag) =>
        StripClipboardSuffixes(line, out detectedDomain, out hasExplicitDomainTag, out _);

    public static string StripClipboardSuffixes(
        string line,
        out ModDomain detectedDomain,
        out bool hasExplicitDomainTag,
        out bool isUnscalable)
    {
        detectedDomain = ModDomain.Explicit;
        hasExplicitDomainTag = false;
        isUnscalable = false;
        if (string.IsNullOrWhiteSpace(line))
            return string.Empty;

        var s = StripPoe2Markup(line);

        foreach (Match m in DomainTagRegex().Matches(s))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            switch (tag)
            {
                case "implicit" or "собственное":
                    detectedDomain = ModDomain.Implicit;
                    hasExplicitDomainTag = true;
                    break;
                case "fractured" or "расколотый":
                    detectedDomain = ModDomain.Fractured;
                    hasExplicitDomainTag = true;
                    break;
                case "enchant" or "enhancement" or "улучшение" or "зачарование" or "осквернённый" or "осквернённое":
                    detectedDomain = ModDomain.Enchant;
                    hasExplicitDomainTag = true;
                    break;
                case "rune" or "added rune" or "augment" or "руна" or "добавленная руна" or "усиление":
                    detectedDomain = ModDomain.Rune;
                    hasExplicitDomainTag = true;
                    break;
                case "crafted" or "ремесло":
                    detectedDomain = ModDomain.Crafted;
                    hasExplicitDomainTag = true;
                    break;
                case "desecrated" or "очернённый" or "очернённое":
                    detectedDomain = ModDomain.Desecrated;
                    hasExplicitDomainTag = true;
                    break;
                case "sanctum":
                    detectedDomain = ModDomain.Sanctum;
                    hasExplicitDomainTag = true;
                    break;
                case "skill":
                    detectedDomain = ModDomain.Skill;
                    hasExplicitDomainTag = true;
                    break;
            }
        }

        s = DomainTagRegex().Replace(s, " ");
        s = NonDomainTagRegex().Replace(s, " ");

        if (UnscalableSuffixRegex().IsMatch(s) || UnscalableParensRegex().IsMatch(s))
        {
            isUnscalable = true;
            s = UnscalableSuffixRegex().Replace(s, string.Empty);
            s = UnscalableParensRegex().Replace(s, string.Empty);
        }

        s = EllipsisParensRegex().Replace(s, string.Empty);
        s = EmptyParensRegex().Replace(s, string.Empty);
        s = StripAdvancedRollRanges(s);
        s = WhitespaceRegex().Replace(s, " ").Trim();
        return s;
    }

    public static string ToCanonicalSkeleton(string text, out List<double> values)
    {
        values = new List<double>(4);
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var clean = StripPoe2Markup(text);
        var captured = values;
        var replaced = NumberRegex().Replace(clean, m =>
        {
            if (double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
                captured.Add(num);
            return "#";
        });

        replaced = SignedHashRegex().Replace(replaced, "#");
        replaced = WhitespaceRegex().Replace(replaced, " ").Trim().ToLowerInvariant();
        return replaced;
    }

    public static string ToTemplateSkeleton(string statTemplateText)
    {
        if (string.IsNullOrWhiteSpace(statTemplateText))
            return string.Empty;

        var clean = StripPoe2Markup(statTemplateText);
        // Handle templates like "+#% total to Cold Resistance" or "# to maximum Life"
        clean = NumberRegex().Replace(clean, "#");
        clean = SignedHashRegex().Replace(clean, "#");
        clean = WhitespaceRegex().Replace(clean, " ").Trim().ToLowerInvariant();
        return clean;
    }
}
