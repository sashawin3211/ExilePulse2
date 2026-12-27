using ExilePulse2.Core.Models;

namespace ExilePulse2.Core.Parsing;

public static class ItemCategoryMapper
{
    private static readonly Dictionary<string, string> ClassToCategory = new(StringComparer.OrdinalIgnoreCase)
    {
        // Weapons (EN)
        ["Claws"] = "weapon.claw",
        ["Daggers"] = "weapon.dagger",
        ["One Hand Swords"] = "weapon.onesword",
        ["One Hand Axes"] = "weapon.oneaxe",
        ["One Hand Maces"] = "weapon.onemace",
        ["Spears"] = "weapon.spear",
        ["Flails"] = "weapon.flail",
        ["Two Hand Swords"] = "weapon.twosword",
        ["Two Hand Axes"] = "weapon.twoaxe",
        ["Two Hand Maces"] = "weapon.twomace",
        ["Quarterstaves"] = "weapon.warstaff",
        ["Warstaves"] = "weapon.warstaff",
        ["Talismans"] = "weapon.talisman",
        ["Bows"] = "weapon.bow",
        ["Crossbows"] = "weapon.crossbow",
        ["Wands"] = "weapon.wand",
        ["Sceptres"] = "weapon.sceptre",
        ["Staves"] = "weapon.staff",
        ["Fishing Rods"] = "weapon.rod",
        ["Traps"] = "weapon.trap",

        // Weapons (RU)
        ["Когти"] = "weapon.claw",
        ["Кинжалы"] = "weapon.dagger",
        ["Одноручные мечи"] = "weapon.onesword",
        ["Одноручные топоры"] = "weapon.oneaxe",
        ["Одноручные булавы"] = "weapon.onemace",
        ["Копья"] = "weapon.spear",
        ["Цепы"] = "weapon.flail",
        ["Двуручные мечи"] = "weapon.twosword",
        ["Двуручные топоры"] = "weapon.twoaxe",
        ["Двуручные булавы"] = "weapon.twomace",
        ["Боевые посохи"] = "weapon.warstaff",
        ["Талисманы"] = "weapon.talisman",
        ["Луки"] = "weapon.bow",
        ["Арбалеты"] = "weapon.crossbow",
        ["Жезлы"] = "weapon.wand",
        ["Скипетры"] = "weapon.sceptre",
        ["Посохи"] = "weapon.staff",

        // Armour (EN)
        ["Helmets"] = "armour.helmet",
        ["Body Armours"] = "armour.chest",
        ["Gloves"] = "armour.gloves",
        ["Boots"] = "armour.boots",
        ["Quivers"] = "armour.quiver",
        ["Shields"] = "armour.shield",
        ["Tower Shields"] = "armour.towershield",
        ["Targes"] = "armour.targe",
        ["Crest Shields"] = "armour.crestshield",
        ["Foci"] = "armour.focus",
        ["Focus"] = "armour.focus",
        ["Bucklers"] = "armour.buckler",

        // Armour (RU)
        ["Шлемы"] = "armour.helmet",
        ["Нательные доспехи"] = "armour.chest",
        ["Доспехи"] = "armour.chest",
        ["Перчатки"] = "armour.gloves",
        ["Сапоги"] = "armour.boots",
        ["Колчаны"] = "armour.quiver",
        ["Щиты"] = "armour.shield",
        ["Фокусы"] = "armour.focus",
        ["Баклеры"] = "armour.buckler",

        // Accessories (EN & RU)
        ["Amulets"] = "accessory.amulet",
        ["Rings"] = "accessory.ring",
        ["Belts"] = "accessory.belt",
        ["Амулеты"] = "accessory.amulet",
        ["Кольца"] = "accessory.ring",
        ["Пояса"] = "accessory.belt",

        // Gems (EN & RU)
        ["Skill Gems"] = "gem.activegem",
        ["Support Gems"] = "gem.supportgem",
        ["Meta Gems"] = "gem.metagem",
        ["Uncut Skill Gems"] = "gem.activegem",
        ["Uncut Support Gems"] = "gem.supportgem",
        ["Uncut Spirit Gems"] = "gem.metagem",
        ["Камни умений"] = "gem.activegem",
        ["Камни поддержки"] = "gem.supportgem",
        ["Мета-камни"] = "gem.metagem",

        // Jewels, Flasks & Charms
        ["Jewels"] = "jewel",
        ["Самоцветы"] = "jewel",
        ["Life Flasks"] = "flask.life",
        ["Mana Flasks"] = "flask.mana",
        ["Charms"] = "flask.charm",
        ["Флаконы жизни"] = "flask.life",
        ["Флаконы маны"] = "flask.mana",
        ["Обереги"] = "flask.charm",

        // Endgame & Maps
        ["Waystones"] = "map.waystone",
        ["Путевые камни"] = "map.waystone",
        ["Map Fragments"] = "map.fragment",
        ["Фрагменты карт"] = "map.fragment",
        ["Logbooks"] = "map.logbook",
        ["Expedition Logbooks"] = "map.logbook",
        ["Журналы экспедиции"] = "map.logbook",
        ["Breachstones"] = "map.breachstone",
        ["Камни Разлома"] = "map.breachstone",
        ["Djinn Barya"] = "map.barya",
        ["Inscribed Ultimatum"] = "map.ultimatum",
        ["Ultimatum"] = "map.ultimatum",
        ["Tablets"] = "map.tablet",
        ["Плитки"] = "map.tablet",
        ["Pinnacle Keys"] = "map.bosskey",
        ["Relics"] = "sanctum.relic",
        ["Реликвии"] = "sanctum.relic",

        // Currency / Augment / Omens / Div Cards
        ["Divination Cards"] = "card",
        ["Гадальные карты"] = "card",
        ["Stackable Currency"] = "currency",
        ["Валюта"] = "currency",
        ["Currency"] = "currency",
        ["Omens"] = "currency.omen",
        ["Предзнаменования"] = "currency.omen",
        ["Socketable"] = "currency.socketable",
        ["Размещаемое"] = "currency.socketable",
        ["Вставляемые"] = "currency.socketable",
        ["Runes"] = "currency.rune",
        ["Руны"] = "currency.rune",
        ["Soul Cores"] = "currency.soulcore",
        ["Ядра душ"] = "currency.soulcore",
        ["Idols"] = "currency.idol",
        ["Идолы"] = "currency.idol"
    };

    public static string? MapClassToCategory(string itemClassRaw, string? itemNameOrBase = null) =>
        MapClassToCategory(itemClassRaw, itemNameOrBase, Poe2ItemRarity.Unknown);

    public static string? MapClassToCategory(string itemClassRaw, string? itemNameOrBase, Poe2ItemRarity rarity)
    {
        if (string.IsNullOrWhiteSpace(itemClassRaw))
            return null;

        var trimmed = itemClassRaw.Trim();

        // Disambiguate PoE 2 "Talismans" / "Талисманы" (Martial Weapon vs Currency Idol/Talisman)
        if (trimmed.Equals("Talismans", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Талисманы", StringComparison.OrdinalIgnoreCase))
        {
            return rarity == Poe2ItemRarity.Currency ? "currency.idol" : "weapon.talisman";
        }

        if (ClassToCategory.TryGetValue(trimmed, out var exact))
        {
            if (exact == "currency.socketable")
                return ClassifySocketable(itemNameOrBase);

            return exact;
        }

        // Substring safety fallback
        var lower = trimmed.ToLowerInvariant();
        if (lower.Contains("waystone") || lower.Contains("путев")) return "map.waystone";
        if (lower.Contains("logbook") || lower.Contains("журнал")) return "map.logbook";
        if (lower.Contains("tablet") || lower.Contains("плитк")) return "map.tablet";
        if (lower.Contains("talisman") || lower.Contains("талисман"))
            return rarity == Poe2ItemRarity.Currency ? "currency.idol" : "weapon.talisman";
        if (lower.Contains("socketable") || lower.Contains("размещаем") || lower.Contains("вставляем"))
            return ClassifySocketable(itemNameOrBase);
        if (lower.Contains("soul core") || lower.Contains("ядр")) return "currency.soulcore";
        if (lower.Contains("idol") || lower.Contains("идол")) return "currency.idol";
        if (lower.Contains("rune") || lower.Contains("рун")) return "currency.rune";
        if (lower.Contains("omen") || lower.Contains("предзнамен")) return "currency.omen";
        if (lower.Contains("currency") || lower.Contains("валют")) return "currency";
        if (lower.Contains("jewel") || lower.Contains("самоцвет")) return "jewel";
        if (lower.Contains("amulet") || lower.Contains("амулет")) return "accessory.amulet";
        if (lower.Contains("ring") || lower.Contains("кольц")) return "accessory.ring";
        if (lower.Contains("belt") || lower.Contains("пояс")) return "accessory.belt";
        return null;
    }

    public static string ClassifySocketable(string? itemNameOrBase)
    {
        if (string.IsNullOrWhiteSpace(itemNameOrBase))
            return "currency.rune";

        if (itemNameOrBase.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Thesis", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Shard", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Ядр", StringComparison.OrdinalIgnoreCase))
        {
            return "currency.soulcore";
        }

        if (itemNameOrBase.Contains("Idol", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Talisman", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Carved ", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Идол", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Талисман", StringComparison.OrdinalIgnoreCase))
        {
            return "currency.idol";
        }

        if (itemNameOrBase.Contains("Rune", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Legacy", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Aldur", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Emergent", StringComparison.OrdinalIgnoreCase) ||
            itemNameOrBase.Contains("Рун", StringComparison.OrdinalIgnoreCase))
        {
            return "currency.rune";
        }

        return "currency.rune";
    }

    public static bool IsEquipmentCategory(string? cat)
    {
        if (string.IsNullOrEmpty(cat))
            return false;
        return cat.StartsWith("weapon", StringComparison.OrdinalIgnoreCase) ||
               cat.StartsWith("armour", StringComparison.OrdinalIgnoreCase) ||
               cat.StartsWith("accessory", StringComparison.OrdinalIgnoreCase) ||
               cat == "jewel" ||
               cat == "sanctum.relic";
    }

    /// <summary>
    /// Normal maximum Artificer's Orb / Augment sockets for an equipment piece in PoE 2 (before Vaal corruption or Exceptional over-socket drops).
    /// Items with more sockets than this (e.g. 2-3 sockets on 1-socket slots, 3+ sockets on 2-socket slots) are over-socketed bases.
    /// </summary>
    public static int GetNormalMaxAugmentSockets(string? tradeCategory, string? englishUniqueName = null)
    {
        if (!string.IsNullOrWhiteSpace(englishUniqueName))
        {
            switch (englishUniqueName.Trim())
            {
                case "Atziri's Splendour":
                    return 6;
                case "Runeseeker's Call":
                    return 5;
                case "Greymake":
                case "Morior Invictus":
                case "The Bringer of Rain":
                    return 4;
                case "Serle's Grit":
                    return 3;
                case "Darkness Enthroned":
                case "Mahuxotl's Machination":
                    return 2;
                case "Grasping Ring":
                case "Corona Amulet":
                case "Stalking Belt":
                    return 1;
            }
        }

        return tradeCategory?.ToLowerInvariant() switch
        {
            "armour.chest" or
            "weapon.bow" or
            "weapon.crossbow" or
            "weapon.warstaff" or
            "weapon.staff" or
            "weapon.twomace" or
            "weapon.twosword" or
            "weapon.twoaxe" or
            "weapon.talisman" or
            "weapon.trap" => 2,

            "armour.helmet" or
            "armour.gloves" or
            "armour.boots" or
            "armour.shield" or
            "armour.towershield" or
            "armour.targe" or
            "armour.crestshield" or
            "armour.focus" or
            "armour.buckler" or
            "weapon.wand" or
            "weapon.sceptre" or
            "weapon.onemace" or
            "weapon.onesword" or
            "weapon.oneaxe" or
            "weapon.spear" or
            "weapon.flail" or
            "weapon.dagger" or
            "weapon.claw" => 1,

            _ => 0
        };
    }
}
