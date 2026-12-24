using ExilePulse2.Core.Models;

namespace ExilePulse2.Core.Parsing;

public sealed record MapCheckTag(string Label, bool IsWarning, int Severity);

public sealed record WaystoneEvaluation(
    bool HasFindings,
    string RiskLabel,
    string RiskColorHex,
    string SummaryText,
    IReadOnlyList<MapCheckTag> Tags);

public static class WaystoneEvaluator
{
    private sealed record ModRule(string[] Needles, string Label, bool IsWarning, int Severity);

    private static readonly ModRule[] Rules =
    [
        // Danger / brick mods
        new(["cannot regenerate", "no regeneration", "не восстанавливают", "без регенерации"], "Нет регена", true, 3),
        new(["less recovery rate", "reduced recovery", "меньше скорости восстановления"], "-Реген/Лич", true, 2),
        new(["maximum player resistances", "to all maximum resistances", "максимальному сопротивлению", "максимуму всех сопротивлений"], "-Макс рез", true, 3),
        new(["elemental weakness", "уязвимость к стихиям"], "Ele Weakness", true, 2),
        new(["temporal chains", "путы времени"], "Temp Chains", true, 2),
        new(["enfeeble", "слабость"], "Enfeeble", true, 1),
        new(["penetrates", "пробивает"], "Пенетрация", true, 3),
        new(["reflect", "отража"], "Рефлект!", true, 3),
        new(["critical hit chance", "critical damage bonus", "критического удара", "критический урон"], "Крит мобов", true, 2),
        new(["as extra chaos", "дополнительного урона хаосом"], "+Хаос урон", true, 2),
        new(["as extra fire", "as extra cold", "as extra lightning", "дополнительного урона огнём", "дополнительного урона холодом", "дополнительного урона молнией"], "+Стихийный урон", true, 1),
        new(["monster movement speed", "monster attack speed", "monster cast speed", "скорости атаки и сотворения", "скорости передвижения монстров"], "Турбо мобы", true, 1),
        new(["cannot be stunned", "ailment threshold", "порог оглушения", "порог стихийных состояний"], "Анти-контроль", true, 1),

        // Valuable / juice mods
        new(["quantity of waystones", "количества путевых камней"], "+Путевые камни", false, 2),
        new(["rarity of items", "редкости найденных предметов"], "+Rarity", false, 2),
        new(["quantity of items", "количества найденных предметов"], "+Quantity", false, 2),
        new(["pack size", "размера групп"], "+Pack Size", false, 2),
        new(["rare monsters", "редких монстров"], "+Редкие мобы", false, 2),
        new(["expedition remnant", "remnants", "веризиев", "реликтов экспедиции", "реликт"], "+Remnants", false, 2),
        new(["expedition logbook", "журналов экспедиции"], "+Logbooks", false, 2),
        new(["runic monster", "рунических монстров"], "+Runic Mobs", false, 2),
        new(["breach", "разлом"], "+Breach", false, 1),
        new(["delirium", "делириум"], "+Delirium", false, 1),
        new(["ritual", "ритуал"], "+Ritual", false, 1),
        new(["additional shrine", "additional essence", "алтар", "сущност"], "+Событие", false, 1)
    ];

    public static WaystoneEvaluation Evaluate(ParsedPoe2Item item)
    {
        if (item.TradeCategory is not ("map.waystone" or "map.tablet" or "map.logbook"))
            return new WaystoneEvaluation(false, string.Empty, "#FF8E96A8", string.Empty, Array.Empty<MapCheckTag>());

        var tags = new List<MapCheckTag>();
        var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var mod in item.Mods)
        {
            var sk = mod.Skeleton;
            if (string.IsNullOrWhiteSpace(sk))
                continue;

            foreach (var rule in Rules)
            {
                if (rule.Needles.Any(n => sk.Contains(n, StringComparison.OrdinalIgnoreCase)))
                {
                    if (seenLabels.Add(rule.Label))
                        tags.Add(new MapCheckTag(rule.Label, rule.IsWarning, rule.Severity));
                }
            }
        }

        if (tags.Count == 0)
            return new WaystoneEvaluation(false, string.Empty, "#FF8E96A8", string.Empty, Array.Empty<MapCheckTag>());

        var dangerScore = tags.Where(t => t.IsWarning).Sum(t => t.Severity);
        var juiceCount = tags.Count(t => !t.IsWarning);

        var (riskLabel, riskColor) = dangerScore switch
        {
            >= 5 => ("💀 Опасно!", "#FFEF4444"),
            >= 2 => ("⚠ Осторожно", "#FFF59E0B"),
            _ => ("✅ Безопасно", "#FF22C55E")
        };

        var warnCount = tags.Count(t => t.IsWarning);
        var summary = $"Map Check: опасностей {warnCount} · профит {juiceCount}";
        return new WaystoneEvaluation(true, riskLabel, riskColor, summary, tags.OrderByDescending(t => t.IsWarning).ThenByDescending(t => t.Severity).ToList());
    }
}
