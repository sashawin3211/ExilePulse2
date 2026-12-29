using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;
using Xunit;

namespace ExilePulse2.Tests;

public sealed class M1CoreRegressionTests : IDisposable
{
    private readonly List<string> _tempDirs = new();

    private string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "exilepulse2_m1test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch { }
        }
    }

    private static TradeMetadataService CreateSeededMetadata(string cacheDir)
    {
        File.WriteAllText(Path.Combine(cacheDir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");

        File.WriteAllText(Path.Combine(cacheDir, "static_en.json"),
            """
            {"result":[
              {"id":"Currency","label":"Currency","entries":[
                {"id":"exalted","text":"Exalted Orb","image":"/gen/image/ex.png"},
                {"id":"chaos","text":"Chaos Orb","image":"/gen/image/ch.png"},
                {"id":"divine","text":"Divine Orb","image":"/gen/image/div.png"},
                {"id":"greater-iron-rune","text":"Greater Iron Rune","image":"/gen/image/gir.png"},
                {"id":"soul-core-of-azcapa","text":"Soul Core of Azcapa","image":"/gen/image/sca.png"},
                {"id":"rabbit-idol","text":"Rabbit Idol","image":"/gen/image/ri.png"},
                {"id":"uncut-skill-gem-20","text":"Uncut Skill Gem (Level 20)","image":"/gen/image/usg20.png"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(cacheDir, "items_en.json"),
            """
            {"result":[
              {"id":"accessory","label":"Accessories","entries":[
                {"type":"Stellar Amulet","text":"Astramentis Stellar Amulet","name":"Astramentis"},
                {"type":"Amber Amulet"},
                {"type":"Diamond","text":"Pale Sovereign's Demand Diamond","name":"Pale Sovereign's Demand"}
              ]},
              {"id":"gem","label":"Skill Gems","entries":[
                {"type":"Rain of Blades"},
                {"type":"Voltaic Barrier"},
                {"type":"Hollow Shell"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(cacheDir, "items_ru.json"),
            """
            {"result":[
              {"id":"accessory","label":"Аксессуары","entries":[
                {"type":"Амулет со звёздами","text":"Астраментис Амулет со звёздами","name":"Астраментис"},
                {"type":"Амулет с янтарём"},
                {"type":"Алмаз","text":"Требование Бледного Владыки Алмаз","name":"Требование Бледного Владыки"}
              ]},
              {"id":"gem","label":"Камни умений","entries":[
                {"type":"Дождь клинков"},
                {"type":"Грозовой барьер"},
                {"type":"Полая оболочка"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(cacheDir, "stats_en.json"),
            """
            {"result":[
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_3299347043","text":"# to maximum Life","type":"explicit"},
                {"id":"explicit.stat_3372524247","text":"#% to Fire Resistance","type":"explicit"},
                {"id":"explicit.stat_4220027924","text":"#% to Cold Resistance","type":"explicit"},
                {"id":"explicit.stat_1671376347","text":"#% to Lightning Resistance","type":"explicit"},
                {"id":"explicit.stat_1379411836","text":"# to all Attributes","type":"explicit"},
                {"id":"explicit.stat_999111","text":"#% increased Stun Duration on Enemies","type":"explicit"},
                {"id":"explicit.stat_1867001943|7","text":"Grants Lesser Vitae Affinity","type":"explicit"},
                {"id":"explicit.stat_3850797892|41","text":"Grants Moderate Enhancement Affinity","type":"explicit"},
                {"id":"explicit.stat_2262736444","text":"Eldritch Battery","type":"explicit"},
                {"id":"explicit.stat_111111","text":"#% increased Effect of Socketed Items","type":"explicit"},
                {"id":"explicit.stat_222222","text":"Line One of Mod\nLine Two of Mod #","type":"explicit"},
                {"id":"explicit.stat_333333","text":"#% increased Attribute Requirements","type":"explicit"},
                {"id":"explicit.stat_444444","text":"Delirium Fog dissipates #% faster","type":"explicit"}
              ]},
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_4080418644","text":"# to Strength","type":"implicit"},
                {"id":"implicit.stat_1263695895","text":"#% increased Light Radius","type":"implicit"},
                {"id":"implicit.stat_3879011313","text":"Adds a Mirror of Delirium to a Map\n# use remaining","type":"implicit"}
              ]},
              {"id":"fractured","label":"Fractured","entries":[
                {"id":"fractured.stat_3299347043","text":"# to maximum Life","type":"fractured"},
                {"id":"fractured.stat_999111","text":"#% increased Stun Duration on Enemies","type":"fractured"}
              ]},
              {"id":"desecrated","label":"Desecrated","entries":[
                {"id":"desecrated.stat_4220027924","text":"#% to Cold Resistance","type":"desecrated"}
              ]},
              {"id":"crafted","label":"Crafted","entries":[
                {"id":"crafted.stat_1671376347","text":"#% to Lightning Resistance","type":"crafted"}
              ]},
              {"id":"enchant","label":"Enchant","entries":[
                {"id":"enchant.stat_555555","text":"#% increased Critical Hit Chance (Enchant)","type":"enchant"},
                {"id":"enchant.stat_666666","text":"Corrupted Blood cannot be inflicted on you","type":"enchant"}
              ]},
              {"id":"rune","label":"Augment","entries":[
                {"id":"rune.stat_777777","text":"#% increased Fire Damage","type":"augment"}
              ]},
              {"id":"skill","label":"Skill","entries":[
                {"id":"skill.stat_888888","text":"Grants Skill: Level # Raise Zombie","type":"skill"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(cacheDir, "stats_ru.json"),
            """
            {"result":[
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_3299347043","text":"# к максимуму здоровья","type":"explicit"},
                {"id":"explicit.stat_1867001943|7","text":"Дарует малую близость к жизни","type":"explicit"},
                {"id":"explicit.stat_3850797892|41","text":"Дарует умеренную близость к усилению","type":"explicit"}
              ]},
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_3879011313","text":"Добавляет зеркало Делириума на карту\nОсталось применений: #","type":"implicit"}
              ]}
            ]}
            """);

        var svc = new TradeMetadataService(cacheDir);
        svc.InitializeAsync().GetAwaiter().GetResult();
        return svc;
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        public List<Uri?> RequestedUris { get; } = new();
        public List<string?> RequestBodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestedUris.Add(request.RequestUri);
            RequestBodies.Add(request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null);
            return _handler(request);
        }
    }

    // =========================================================================
    // 1. Prefix vs Implicit strict separation & RU modifier/quality headers
    // =========================================================================

    [Fact]
    public void StrictDomainSeparation_PrefixSuffixExplicitNeverFallBackToImplicitEnchantRuneOrSkill()
    {
        var meta = CreateSeededMetadata(NewTempDir());

        // Direct metadata contract: MatchMod(..., ModDomain.Explicit) must NEVER cross into implicit/enchant/rune/skill
        Assert.Null(meta.MatchMod("#% increased light radius", ModDomain.Explicit));
        Assert.Null(meta.MatchMod("# to strength", ModDomain.Explicit));
        Assert.Null(meta.MatchMod("#% increased fire damage", ModDomain.Explicit));
        Assert.Null(meta.MatchMod("grants skill: level # raise zombie", ModDomain.Explicit));

        const string rareWithImplicitOnlyStatsInPrefixSuffix =
            """
            Item Class: Rings
            Rarity: Rare
            Beast Loop
            Gold Ring
            --------
            Item Level: 80
            --------
            +20 to Strength (implicit)
            --------
            { Prefix Modifier "Gleaming" (Tier: 2) }
            15(11-20)% increased Light Radius
            { Suffix Modifier "of the Bear" (Tier: 1) }
            30(25-35)% increased Fire Damage
            { Prefix Modifier "Life-Giving" (Tier: 1) }
            +80(70-89) to maximum Life
            """;

        var item = Poe2ClipboardParser.Parse(rareWithImplicitOnlyStatsInPrefixSuffix, meta);
        Assert.Equal(4, item.Mods.Count);

        // First mod is genuinely (implicit)
        Assert.Equal(ModDomain.Implicit, item.Mods[0].Domain);
        Assert.Equal("implicit.stat_4080418644", item.Mods[0].MatchedStat?.Id);

        // Prefix mod whose text exists ONLY in implicit.stat_1263695895 MUST remain Explicit & unmatched (never Implicit!)
        var lightRadiusMod = item.Mods[1];
        Assert.Equal("Prefix", lightRadiusMod.GenerationTag);
        Assert.Equal("T2", lightRadiusMod.TierTag);
        Assert.Equal(ModDomain.Explicit, lightRadiusMod.Domain);
        Assert.Null(lightRadiusMod.MatchedStat);

        // Suffix mod whose text exists ONLY in rune.stat_777777 MUST remain Explicit & unmatched (never Rune!)
        var fireDmgMod = item.Mods[2];
        Assert.Equal("Suffix", fireDmgMod.GenerationTag);
        Assert.Equal("T1", fireDmgMod.TierTag);
        Assert.Equal(ModDomain.Explicit, fireDmgMod.Domain);
        Assert.Null(fireDmgMod.MatchedStat);

        // Prefix mod in explicit must match explicit.stat_3299347043
        Assert.Equal(ModDomain.Explicit, item.Mods[3].Domain);
        Assert.Equal("explicit.stat_3299347043", item.Mods[3].MatchedStat?.Id);
    }

    [Fact]
    public void RussianModifierHeaders_CorruptedIsEnchant_DesecratedIsOcherneennoe_AndBasePrefixesStripped()
    {
        var meta = CreateSeededMetadata(NewTempDir());

        const string ruCorruptedDesecrated =
            """
            Класс предмета: Амулеты
            Редкость: Редкий
            Тёмный дар
            Образцовый Амулет с янтарём высокого качества
            --------
            Уровень предмета: 82
            --------
            { Улучшение от осквернения }
            Corrupted Blood cannot be inflicted on you
            --------
            { Очернённый Префикс "Осквернённый" (Уровень: 2) }
            +95(80-99) к максимуму здоровья
            """;

        var item = Poe2ClipboardParser.Parse(ruCorruptedDesecrated, meta);
        Assert.True(item.IsExceptional);
        Assert.Equal("Amber Amulet", item.EffectiveSearchBaseType);
        Assert.Equal(2, item.Mods.Count);

        // { Улучшение от осквернения } -> Enchant (NEVER Desecrated!)
        var corruptedEnchant = item.Mods[0];
        Assert.Equal(ModDomain.Enchant, corruptedEnchant.Domain);
        Assert.Equal("Corrupted", corruptedEnchant.GenerationTag);
        Assert.Equal("enchant.stat_666666", corruptedEnchant.MatchedStat?.Id);

        // { Очернённый Префикс ... (Уровень: 2) } -> OriginalDomain Desecrated, tracked as Explicit by default, Tier T2
        var desecratedPrefix = item.Mods[1];
        Assert.Equal(ModDomain.Desecrated, desecratedPrefix.OriginalDomain);
        Assert.Equal(ModDomain.Explicit, desecratedPrefix.Domain);
        Assert.Equal("T2", desecratedPrefix.TierTag);
        Assert.Equal("explicit.stat_3299347043", desecratedPrefix.MatchedStat?.Id);

        // Also test EN "Exceptional <BaseType>" and "Superior <BaseType>"
        const string enExceptional =
            """
            Item Class: Amulets
            Rarity: Normal
            Exceptional Amber Amulet
            --------
            Item Level: 82
            """;
        var exItem = Poe2ClipboardParser.Parse(enExceptional, meta);
        Assert.True(exItem.IsExceptional);
        Assert.Equal("Amber Amulet", exItem.EffectiveSearchBaseType);
    }

    // =========================================================================
    // 2. Fractured & Crafted tracked as Explicit by default + [F] Toggle
    // =========================================================================

    [Fact]
    public void FracturedAndCraftedMods_DefaultToExplicitWithoutDuplicates_AndToggleFracturedCleanly()
    {
        var meta = CreateSeededMetadata(NewTempDir());

        // Direct ID swap test: explicit.stat_999111 <-> fractured.stat_999111
        var exStun = meta.GetStatById("explicit.stat_999111");
        Assert.NotNull(exStun);
        var swappedFrac = meta.GetFracturedCounterpart(exStun, "non-matching-fallback-skeleton");
        Assert.NotNull(swappedFrac);
        Assert.Equal("fractured.stat_999111", swappedFrac!.Id);

        const string itemTxt =
            """
            Item Class: Amulets
            Rarity: Rare
            Vortex Choker
            Amber Amulet
            --------
            Item Level: 82
            --------
            +110 to maximum Life (fractured)
            +30% to Lightning Resistance (crafted)
            +35% to Cold Resistance (desecrated)
            20% increased Stun Duration on Enemies
            """;

        var item = Poe2ClipboardParser.Parse(itemTxt, meta);

        // 4 non-pseudo mod rows (no duplicate fractured or crafted rows!) + 1 synthesized pseudo Ele Res
        var nonPseudo = item.Mods.Where(m => !m.IsSynthesizedPseudo).ToList();
        Assert.Equal(4, nonPseudo.Count);
        Assert.All(nonPseudo, m => Assert.Equal(ModDomain.Explicit, m.Domain));

        var life = nonPseudo[0];
        Assert.True(life.IsOriginallyFractured);
        Assert.Equal("explicit.stat_3299347043", life.MatchedStat?.Id);
        Assert.True(life.CanToggleFractured);
        Assert.True(life.ToggleFractured());
        Assert.Equal(ModDomain.Fractured, life.Domain);
        Assert.Equal("fractured.stat_3299347043", life.MatchedStat?.Id);
        Assert.True(life.ToggleFractured());
        Assert.Equal(ModDomain.Explicit, life.Domain);
        Assert.Equal("explicit.stat_3299347043", life.MatchedStat?.Id);

        var crafted = nonPseudo[1];
        Assert.Equal(ModDomain.Crafted, crafted.OriginalDomain);
        Assert.Equal(ModDomain.Explicit, crafted.Domain);
        Assert.Equal("explicit.stat_1671376347", crafted.MatchedStat?.Id);
        Assert.False(crafted.CanToggleFractured); // no fractured.stat_1671376347 in metadata

        var stun = nonPseudo[3];
        Assert.True(stun.CanToggleFractured);
        Assert.True(stun.ToggleFractured(true));
        Assert.Equal("fractured.stat_999111", stun.MatchedStat?.Id);
    }

    // =========================================================================
    // 3. Pale Sovereign's Demand, Unscalable, IsHiddenByDefault & Unid Unique
    // =========================================================================

    [Fact]
    public void Unique_PaleSovereignsDemand_EnAndRuUnscalable_MultiLine_Flavour_AndHiddenRules()
    {
        var meta = CreateSeededMetadata(NewTempDir());

        // EN Ctrl+Alt+C + Standard Ctrl+C numeric + fixed (min-min) + Unscalable + non-numeric non-unscalable + multi-line + flavour
        const string uniqueMixed =
            """
            Item Class: Jewels
            Rarity: Unique
            Pale Sovereign's Demand
            Diamond
            --------
            Item Level: 82
            --------
            Grants Lesser Vitae Affinity(...) — Unscalable Value
            Grants Moderate Enhancement Affinity(...) — Unscalable Value
            +24 to all Attributes
            10(10-10)% increased Effect of Socketed Items
            Eldritch Battery
            Line One of Mod
            Line Two of Mod 5
            --------
            Her endeavours to halt the Waking Decay demanded blood,
            though treading new ground does result in some failures...
            --------
            (Right-click to examine)
            Place into an allocated Jewel Socket on the Passive Skill Tree. Right click to remove from the Socket.
            """;

        var item = Poe2ClipboardParser.Parse(uniqueMixed, meta);
        Assert.Equal(6, item.Mods.Count);

        // 1 & 2: Unscalable variant '|' mods -> visible & auto-checked
        Assert.True(item.Mods[0].IsUnscalable);
        Assert.False(item.Mods[0].IsHiddenByDefault);
        Assert.True(item.Mods[0].IsChecked);
        Assert.Equal("explicit.stat_1867001943|7", item.Mods[0].MatchedStat?.Id);

        Assert.True(item.Mods[1].IsUnscalable);
        Assert.False(item.Mods[1].IsHiddenByDefault);
        Assert.True(item.Mods[1].IsChecked);
        Assert.Equal("explicit.stat_3850797892|41", item.Mods[1].MatchedStat?.Id);

        // 3: Standard Ctrl+C numeric roll without (min-max) bounds -> MUST stay visible (IsHiddenByDefault == false)
        var attrs = item.Mods[2];
        Assert.False(attrs.HasRollBounds);
        Assert.False(attrs.IsHiddenByDefault);
        Assert.False(attrs.IsChecked);

        // 4: Fixed (10-10) bound -> hidden by default ("filters.hide_const_roll")
        var fixedMod = item.Mods[3];
        Assert.True(fixedMod.HasRollBounds);
        Assert.Equal(10.0, fixedMod.RollBoundMin);
        Assert.Equal(10.0, fixedMod.RollBoundMax);
        Assert.True(fixedMod.IsHiddenByDefault);
        Assert.Equal("filters.hide_const_roll", fixedMod.HiddenReason);

        // 5: Non-numeric, non-unscalable, non-variant -> hidden by default
        var nonVar = item.Mods[4];
        Assert.Empty(nonVar.Values);
        Assert.False(nonVar.IsUnscalable);
        Assert.True(nonVar.IsHiddenByDefault);

        // 6: Multi-line mod joined properly
        var multi = item.Mods[5];
        Assert.Equal("explicit.stat_222222", multi.MatchedStat?.Id);
        Assert.False(multi.IsHiddenByDefault);

        // Also test RU "— Неизменяемое значение"
        const string ruPale =
            """
            Класс предмета: Самоцветы
            Редкость: Уникальный
            Требование Бледного Владыки
            Алмаз
            --------
            Уровень предмета: 82
            --------
            Дарует малую близость к жизни(...) — Неизменяемое значение
            Дарует умеренную близость к усилению(...) — Неизменяемое значение
            --------
            Поместите в гнездо самоцвета на дереве пассивных умений.
            """;

        var ruItem = Poe2ClipboardParser.Parse(ruPale, meta);
        Assert.Equal(2, ruItem.Mods.Count);
        Assert.All(ruItem.Mods, m =>
        {
            Assert.True(m.IsUnscalable);
            Assert.True(m.IsChecked);
            Assert.False(m.IsHiddenByDefault);
        });
        Assert.Equal("explicit.stat_1867001943|7", ruItem.Mods[0].MatchedStat?.Id);
        Assert.Equal("explicit.stat_3850797892|41", ruItem.Mods[1].MatchedStat?.Id);
    }

    [Fact]
    public void UnidentifiedUnique_UsesTypeOnlyAndIdentifiedFalseFilter()
    {
        var dir = NewTempDir();
        var meta = CreateSeededMetadata(dir);
        var client = new Poe2TradeApiClient(meta, new PoeNinjaExchangeService(dir));

        const string unidUnique =
            """
            Item Class: Amulets
            Rarity: Unique
            Stellar Amulet
            --------
            Item Level: 75
            --------
            Unidentified
            """;

        var item = Poe2ClipboardParser.Parse(unidUnique, meta);
        Assert.Equal(Poe2ItemRarity.Unique, item.Rarity);
        Assert.False(item.Identified);
        Assert.Equal(string.Empty, item.EffectiveSearchName);
        Assert.Equal("Stellar Amulet", item.EffectiveSearchBaseType);

        var json = client.BuildSearchRequestJson(item, new TradeSearchOptions
        {
            FilterIdentified = false
        });

        using var doc = JsonDocument.Parse(json);
        var query = doc.RootElement.GetProperty("query");
        Assert.False(query.TryGetProperty("name", out _));
        Assert.Equal("Stellar Amulet", query.GetProperty("type").GetString());

        var filters = query.GetProperty("filters");
        Assert.False(filters.GetProperty("type_filters").GetProperty("filters").TryGetProperty("category", out _));
        Assert.Equal("unique", filters.GetProperty("type_filters").GetProperty("filters").GetProperty("rarity").GetProperty("option").GetString());
        Assert.Equal("false", filters.GetProperty("misc_filters").GetProperty("filters").GetProperty("identified").GetProperty("option").GetString());
    }

    // =========================================================================
    // 4. Normal Delirium Tablet iLvl 80
    // =========================================================================

    [Fact]
    public void NormalDeliriumTablet_Ilvl80_ExactUsesRemainingAndNormalRarityIlvlFilters()
    {
        var dir = NewTempDir();
        var meta = CreateSeededMetadata(dir);
        var client = new Poe2TradeApiClient(meta, new PoeNinjaExchangeService(dir));

        const string enTablet =
            """
            Item Class: Tablets
            Rarity: Normal
            Delirium Tablet
            --------
            Item Level: 80
            --------
            Adds a Mirror of Delirium to a Map
            10 uses remaining (implicit)
            --------
            Can be used in a personal Map Device to add modifiers to a Map.
            """;

        var item = Poe2ClipboardParser.Parse(enTablet, meta, minRollRatio: 0.85);
        Assert.Equal("map.tablet", item.TradeCategory);
        Assert.Equal(Poe2ItemRarity.Normal, item.Rarity);
        Assert.Equal(80, item.ItemLevel);

        var mod = Assert.Single(item.Mods);
        Assert.Equal("implicit.stat_3879011313", mod.MatchedStat?.Id);
        Assert.True(mod.IsChecked);
        Assert.Equal(10.0, mod.FilterMin); // Exact min = 10, never floor(10 * 0.85) = 8

        var reqJson = client.BuildSearchRequestJson(item, new TradeSearchOptions
        {
            RarityFilter = RarityFilterOption.Auto,
            FilterItemLevel = true,
            MinItemLevel = 80
        });

        using var doc = JsonDocument.Parse(reqJson);
        var query = doc.RootElement.GetProperty("query");
        Assert.Equal("Delirium Tablet", query.GetProperty("type").GetString());

        var statFilter = query.GetProperty("stats")[0].GetProperty("filters")[0];
        Assert.Equal("implicit.stat_3879011313", statFilter.GetProperty("id").GetString());
        Assert.Equal(10, statFilter.GetProperty("value").GetProperty("min").GetInt32());

        var typeFilters = query.GetProperty("filters").GetProperty("type_filters").GetProperty("filters");
        Assert.Equal("normal", typeFilters.GetProperty("rarity").GetProperty("option").GetString());
        Assert.Equal(80, typeFilters.GetProperty("ilvl").GetProperty("min").GetInt32());
        Assert.False(typeFilters.TryGetProperty("category", out _));
    }

    // =========================================================================
    // 5. Negative-roll polarity (StatBetterDirection.NegativeRoll -> FilterMax)
    // =========================================================================

    [Fact]
    public void NegativeRollPolarity_SetsFilterMaxInsteadOfFilterMin_AndEmitsMaxInSearchJson()
    {
        var dir = NewTempDir();
        var meta = CreateSeededMetadata(dir);
        var client = new Poe2TradeApiClient(meta, new PoeNinjaExchangeService(dir));

        Assert.Equal(StatBetterDirection.NegativeRoll, TradeMetadataService.DetectStatBetterDirection("item.reload_time", "Reload Time"));
        Assert.Equal(StatBetterDirection.NegativeRoll, TradeMetadataService.DetectStatBetterDirection("explicit.stat_333333", "#% increased Attribute Requirements"));

        const string itemTxt =
            """
            Item Class: Tablets
            Rarity: Rare
            Lost Tablet
            Delirium Tablet
            --------
            Item Level: 80
            --------
            20% increased Attribute Requirements
            Delirium Fog dissipates 10% faster
            """;

        var item = Poe2ClipboardParser.Parse(itemTxt, meta, minRollRatio: 0.85);
        Assert.Equal(2, item.Mods.Count);

        var attrReq = item.Mods[0];
        Assert.Equal(StatBetterDirection.NegativeRoll, attrReq.BetterDirection);
        Assert.Null(attrReq.FilterMin);
        Assert.Equal(23.0, attrReq.FilterMax); // Ceiling(20 + 20 * 0.15) = 23

        var fogMod = item.Mods[1];
        Assert.Equal(StatBetterDirection.NegativeRoll, fogMod.BetterDirection);
        Assert.Null(fogMod.FilterMin);
        Assert.Equal(12.0, fogMod.FilterMax); // Ceiling(10 + 10 * 0.15) = 12

        attrReq.IsChecked = true;
        var json = client.BuildSearchRequestJson(item, new TradeSearchOptions());
        using var doc = JsonDocument.Parse(json);
        var valObj = doc.RootElement.GetProperty("query").GetProperty("stats")[0].GetProperty("filters")[0].GetProperty("value");
        Assert.Equal(23, valObj.GetProperty("max").GetInt32());
        Assert.False(valObj.TryGetProperty("min", out _));
    }

    // =========================================================================
    // 6. Runes, Soul Cores, Talismans, StaticTradeTag, Ninja, Trade2 & Exchange
    // =========================================================================

    [Theory]
    [InlineData("Socketable", "Greater Iron Rune", Poe2ItemRarity.Currency, "currency.rune")]
    [InlineData("Socketable", "Soul Core of Azcapa", Poe2ItemRarity.Currency, "currency.soulcore")]
    [InlineData("Socketable", "Rabbit Idol", Poe2ItemRarity.Currency, "currency.idol")]
    [InlineData("Socketable", "Carved Bear Talisman", Poe2ItemRarity.Currency, "currency.idol")]
    [InlineData("Talismans", "Rabbit Talisman", Poe2ItemRarity.Currency, "currency.idol")]
    [InlineData("Talismans", "Primal Talisman", Poe2ItemRarity.Rare, "weapon.talisman")]
    [InlineData("Размещаемое", "Greater Iron Rune", Poe2ItemRarity.Currency, "currency.rune")]
    [InlineData("Талисманы", "Талисман зайца", Poe2ItemRarity.Currency, "currency.idol")]
    [InlineData("Талисманы", "Боевой талисман", Poe2ItemRarity.Rare, "weapon.talisman")]
    public void ItemCategoryMapper_ClassifiesRunesSoulCoresIdolsAndDisambiguatesTalismans(
        string itemClass, string baseName, Poe2ItemRarity rarity, string expectedCategory)
    {
        var actual = ItemCategoryMapper.MapClassToCategory(itemClass, baseName, rarity);
        Assert.Equal(expectedCategory, actual);
    }

    [Fact]
    public async Task SocketablesAndStaticTradeTags_ParseAugmentEffects_BlockInvalidCategories_AndPriceViaNinjaAndExchange()
    {
        var dir = NewTempDir();
        var meta = CreateSeededMetadata(dir);

        const string runeTxt =
            """
            Item Class: Socketable
            Rarity: Currency
            Greater Iron Rune
            --------
            Stack Size: 4/20
            --------
            Martial Weapon: 25% increased Physical Damage
            Armour: 25% increased Armour, Evasion and Energy Shield
            --------
            Place into an empty Rune Socket on a Martial Weapon or Armour to apply its effect.
            """;

        var rune = Poe2ClipboardParser.Parse(runeTxt, meta);
        Assert.True(rune.IsValid);
        Assert.True(rune.IsSocketable);
        Assert.True(rune.IsCurrencyOrExchange);
        Assert.Equal("currency.rune", rune.TradeCategory);
        Assert.Equal("greater-iron-rune", rune.StaticTradeTag);
        Assert.Equal(4, rune.StackSize);
        Assert.Empty(rune.Mods); // Currency/Socketables skip explicit mod matching!
        Assert.Equal(2, rune.AugmentEffects.Count);
        Assert.Equal(new AugmentEffectLine("Martial Weapon", "25% increased Physical Damage"), rune.AugmentEffects[0]);
        Assert.Equal(new AugmentEffectLine("Armour", "25% increased Armour, Evasion and Energy Shield"), rune.AugmentEffects[1]);

        // Uncut Skill Gem Level 20 static trade tag
        const string gemTxt =
            """
            Item Class: Skill Gems
            Rarity: Currency
            Uncut Skill Gem
            --------
            Item Level: 20
            """;
        var gem = Poe2ClipboardParser.Parse(gemTxt, meta);
        Assert.Equal("uncut-skill-gem-20", gem.StaticTradeTag);
        Assert.True(gem.IsCurrencyOrExchange);

        // Hawk Idol not in static_en.json -> StaticTradeTag null, BuildSearchRequestJson omits category when type is set
        const string hawkIdolTxt =
            """
            Item Class: Socketable
            Rarity: Currency
            Hawk Idol
            --------
            Stack Size: 1/10
            """;
        var hawk = Poe2ClipboardParser.Parse(hawkIdolTxt, meta);
        Assert.Equal("currency.idol", hawk.TradeCategory);
        Assert.Null(hawk.StaticTradeTag);

        // Seed Ninja snapshot & verify TryGetInstantQuote
        var snapFile = Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json");
        var snap = new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 20.0,
            AllQuotes =
            [
                new NinjaItemQuote { Id = "greater-iron-rune", Name = "Greater Iron Rune", Category = "Runes", DivineValue = 0.05, ExaltedValue = 15.0, ChaosValue = 1.0 },
                new NinjaItemQuote { Id = "uncut-skill-gem-20", Name = "Uncut Skill Gem (Level 20)", Category = "UncutGems", DivineValue = 1.5, ExaltedValue = 450.0, ChaosValue = 30.0 },
                new NinjaItemQuote { Id = "hawk-idol", Name = "Hawk Idol", Category = "Idols", DivineValue = 0.1, ExaltedValue = 30.0, ChaosValue = 2.0 }
            ]
        };
        await File.WriteAllTextAsync(snapFile, JsonSerializer.Serialize(snap));

        var ninja = new PoeNinjaExchangeService(dir);
        await ninja.RefreshAsync("Conquerors of Wraeclast");

        Assert.True(ninja.TryGetInstantQuote(rune, out var runeQuote));
        Assert.Equal(15.0, runeQuote.ExaltedValue);
        Assert.True(ninja.TryGetInstantQuote(gem, out var gemQuote));
        Assert.Equal(1.5, gemQuote.DivineValue);
        Assert.True(ninja.TryGetInstantQuote(hawk, out var hawkQuote));
        Assert.Equal(30.0, hawkQuote.ExaltedValue);

        // Verify Trade2 Search JSON category omission rules
        var client = new Poe2TradeApiClient(meta, ninja);
        var hawkSearchJson = client.BuildSearchRequestJson(hawk, new TradeSearchOptions { UseCategoryFilter = true });
        using (var doc = JsonDocument.Parse(hawkSearchJson))
        {
            var q = doc.RootElement.GetProperty("query");
            Assert.Equal("Hawk Idol", q.GetProperty("type").GetString());
            if (q.TryGetProperty("filters", out var flt) && flt.TryGetProperty("type_filters", out var tf))
                Assert.False(tf.GetProperty("filters").TryGetProperty("category", out _));
        }

        // Even if type were missing on a currency.idol item, blocked sub-categories must NEVER be emitted
        var noTypeIdol = new ParsedPoe2Item { Rarity = Poe2ItemRarity.Rare, TradeCategory = "currency.idol", BaseType = "" };
        var noTypeJson = client.BuildSearchRequestJson(noTypeIdol, new TradeSearchOptions
        {
            UseCategoryFilter = true,
            LockBaseType = false,
            FilterItemLevel = true,
            MinItemLevel = 80
        });
        using (var doc = JsonDocument.Parse(noTypeJson))
        {
            var tf = doc.RootElement.GetProperty("query").GetProperty("filters").GetProperty("type_filters").GetProperty("filters");
            Assert.False(tf.TryGetProperty("category", out _));
            Assert.Equal(80, tf.GetProperty("ilvl").GetProperty("min").GetInt32());
        }
    }

    [Fact]
    public async Task TradeExchangeClient_BuildsCorrectJson_ParsesObjectMapOffers_AndHandlesMockedHttp()
    {
        var dir = NewTempDir();
        var meta = CreateSeededMetadata(dir);
        var ninja = new PoeNinjaExchangeService(dir);

        const string exchangeResponseJson =
            """
            {
              "id": "exch123",
              "total": 24,
              "result": {
                "offerB": {
                  "id": "offerB",
                  "listing": {
                    "indexed": "2026-12-23T08:00:00Z",
                    "account": { "name": "SellerB#222", "lastCharacterName": "CharB", "online": { "status": "afk" } },
                    "offers": [
                      {
                        "exchange": { "currency": "exalted", "amount": 20 },
                        "item": { "currency": "greater-iron-rune", "amount": 1, "stock": 5 }
                      }
                    ]
                  }
                },
                "offerA": {
                  "id": "offerA",
                  "listing": {
                    "indexed": "2026-12-23T08:10:00Z",
                    "account": { "name": "SellerA#111", "lastCharacterName": "CharA", "online": {} },
                    "offers": [
                      {
                        "exchange": { "currency": "exalted", "amount": 30 },
                        "item": { "currency": "greater-iron-rune", "amount": 2, "stock": 1 }
                      }
                    ]
                  }
                },
                "offerChaos": {
                  "id": "offerChaos",
                  "listing": {
                    "indexed": "2026-12-23T08:05:00Z",
                    "account": { "name": "SellerC#333", "lastCharacterName": "CharC" },
                    "offers": [
                      {
                        "exchange": { "currency": "chaos", "amount": 2 },
                        "item": { "currency": "greater-iron-rune", "amount": 2, "stock": 10 }
                      }
                    ]
                  }
                }
              }
            }
            """;

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(exchangeResponseJson, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);

        // Verify BuildExchangeRequestJson excludes wantTag from have and matches exact schema
        var divineReqJson = client.BuildExchangeRequestJson("divine", new[] { "exalted", "chaos", "divine" }, "available", minimumStock: 4);
        using (var doc = JsonDocument.Parse(divineReqJson))
        {
            Assert.Equal("new", doc.RootElement.GetProperty("engine").GetString());
            Assert.Equal("asc", doc.RootElement.GetProperty("sort").GetProperty("have").GetString());
            var q = doc.RootElement.GetProperty("query");
            Assert.Equal("online", q.GetProperty("status").GetProperty("option").GetString());
            Assert.Equal(4, q.GetProperty("minimum").GetInt32());
            var haveArr = q.GetProperty("have").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert.Equal(new[] { "exalted", "chaos" }, haveArr);
            Assert.Equal(new[] { "divine" }, q.GetProperty("want").EnumerateArray().Select(e => e.GetString()).ToList());
        }

        // Verify SearchExchangeAsync + ParseExchangeResponseJson
        var res = await client.SearchExchangeAsync("greater-iron-rune", "Conquerors of Wraeclast", "available", minimumStock: 1);
        Assert.Null(res.ErrorMessage);
        Assert.Equal("exch123", res.SearchId);
        Assert.NotNull(res.ExaltedBucket);
        Assert.Equal(2, res.ExaltedBucket!.Offers.Count);

        // Sorted ascending by UnitPrice (offerA: 30/2 = 15 ex/unit before offerB: 20/1 = 20 ex/unit)
        var first = res.ExaltedBucket.Offers[0];
        Assert.Equal("offerA", first.ListingId);
        Assert.Equal(15.0, first.UnitPrice);
        Assert.Equal(0, first.FulfillableCount); // floor(1 / 2) = 0
        Assert.True(first.IsStockLow);           // stock (1) < itemAmount (2)
        Assert.Equal("online", first.AccountStatus);
        Assert.Equal("CharA", first.SellerIgn);

        var second = res.ExaltedBucket.Offers[1];
        Assert.Equal("offerB", second.ListingId);
        Assert.Equal(20.0, second.UnitPrice);
        Assert.Equal(5, second.FulfillableCount);
        Assert.False(second.IsStockLow);
        Assert.Equal("afk", second.AccountStatus);

        Assert.NotNull(res.ChaosBucket);
        var chaosOffer = Assert.Single(res.ChaosBucket!.Offers);
        Assert.Equal(1.0, chaosOffer.UnitPrice);
        Assert.Equal("offline", chaosOffer.AccountStatus);

        // Second identical call hits 90s LRU cache without additional HTTP request
        var cachedRes = await client.SearchExchangeAsync("greater-iron-rune", "Conquerors of Wraeclast", "available", minimumStock: 1);
        Assert.True(cachedRes.FromCache);
        Assert.Single(handler.RequestedUris);
    }

    // =========================================================================
    // 7. Expedition RuneshapeOcrParser (EN & RU Skill Level 20 + generic rows)
    // =========================================================================

    [Fact]
    public void RuneshapeOcrParser_HandlesRussianSkillLevelGems_Verisium_Forgemarks_Runes_Currency()
    {
        var snap = PoeNinjaExchangeService.RebuildLookupDictionaries(new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 20.0,
            AllQuotes =
            [
                new NinjaItemQuote { Id = "liquid-verisium", Name = "Liquid Verisium", Category = "Verisium", DivineValue = 0.5, ExaltedValue = 150.0 },
                new NinjaItemQuote { Id = "greater-iron-rune", Name = "Greater Iron Rune", Category = "Runes", DivineValue = 0.05, ExaltedValue = 15.0 },
                new NinjaItemQuote { Id = "exalted", Name = "Exalted Orb", Category = "Currency", DivineValue = 1.0 / 300.0, ExaltedValue = 1.0 }
            ]
        });

        var ruToEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Дождь клинков"] = "Rain of Blades",
            ["Жидкий веризий"] = "Liquid Verisium"
        };
        var knownGems = new[] { "Rain of Blades", "Voltaic Barrier", "Hollow Shell" };

        var ocrLines = new[]
        {
            "Комбинации рун",
            "Уровень умения 20: Дождь клинков",
            "Skill Level 20: Voltaic Barr",
            "1x Жидкий веризий",
            "2x Greater Iron Rune",
            "3x Exalted Orb",
            "Forgemarks",
            "Runes",
            "Currency",
            "Руны",
            "Клейма кузни"
        };

        var result = RuneshapeOcrParser.ParseOcrLines(
            ocrLines,
            snap,
            ruToEnTranslator: s => ruToEn.TryGetValue(s, out var en) ? en : null,
            knownGemNames: knownGems);

        Assert.True(result.IsRuneshapeScreen);

        // Gems (EN + RU)
        Assert.Contains(result.Rows, r => r.GemName == "Rain of Blades" && r.GemLevel == 20);
        Assert.Contains(result.Rows, r => r.GemName == "Voltaic Barrier" && r.GemLevel == 20);

        // Quoted items (Verisium, Runes, Currency)
        var verisium = result.Rows.First(r => r.ItemName == "Liquid Verisium");
        Assert.Equal(150.0, verisium.TotalExalted);
        Assert.True(verisium.IsTopPick);

        var runeRow = result.Rows.First(r => r.ItemName == "Greater Iron Rune");
        Assert.Equal(2, runeRow.Quantity);
        Assert.Equal(30.0, runeRow.TotalExalted);

        var exRow = result.Rows.First(r => r.ItemName == "Exalted Orb");
        Assert.Equal(3, exRow.Quantity);
        Assert.Equal(3.0, exRow.TotalExalted);

        // Generic reward categories (Forgemarks, Runes, Currency)
        Assert.Contains(result.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Forgemarks");
        Assert.Contains(result.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Runes");
        Assert.Contains(result.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Currency");
        Assert.Contains(result.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Руны");
        Assert.Contains(result.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Клейма кузни");

        // RecomputeTopPick updates IsTopPick when gem receives live price exceeding Verisium
        var updated = result.Rows.Select(r =>
            r.GemName == "Rain of Blades"
                ? r with { UnitExalted = 600.0, TotalExalted = 600.0, TotalDivine = 2.0, StatusNote = "2 div (600 ex)" }
                : r).ToList();
        var recomputed = RuneshapeOcrParser.RecomputeTopPick(updated);
        Assert.True(recomputed.First(r => r.GemName == "Rain of Blades").IsTopPick);
        Assert.False(recomputed.First(r => r.ItemName == "Liquid Verisium").IsTopPick);
    }

    // =========================================================================
    // 8. AppConfig defaults/invariants & HotkeyCopySafety
    // =========================================================================

    [Fact]
    public void AppConfig_EnforcesUiScale2Default_CoercesAutoHoverFalse_AndNormalizesOnlineLeague()
    {
        var defaults = new AppConfig();
        Assert.Equal(2.0, defaults.UiScale);
        Assert.False(defaults.AutoHoverPriceBadge);
        Assert.Equal(0.85, defaults.DefaultMinRollRatio);
        Assert.Equal(15, defaults.DerivedTolerancePct);
        Assert.Equal("securable", defaults.ListingStatus);

        var dir = NewTempDir();
        var cfgPath = Path.Combine(dir, "config.json");

        // Legacy JSON trying to enable AutoHoverPriceBadge, using "onlineleague", and out-of-range UiScale
        File.WriteAllText(cfgPath,
            """
            {
              "AutoHoverPriceBadge": true,
              "ListingStatus": "onlineleague",
              "UiScale": 0,
              "DefaultMinRollRatio": 0.9
            }
            """);

        var loaded = AppConfig.Load(cfgPath);
        Assert.False(loaded.AutoHoverPriceBadge); // Safety invariant coerced to false!
        Assert.Equal("securable", loaded.ListingStatus);
        Assert.Equal(2.0, loaded.UiScale);
        Assert.Equal(0.9, loaded.DefaultMinRollRatio);
        Assert.Equal(10, loaded.DerivedTolerancePct);

        // Pre-v2 config with old "available" default migrates once to "securable", while explicit v2 "available" persists
        File.WriteAllText(cfgPath, """{"ListingStatus": "available"}""");
        var migrated = AppConfig.Load(cfgPath);
        Assert.Equal("securable", migrated.ListingStatus);
        Assert.Equal(2, migrated.ConfigSchemaVersion);

        migrated.ListingStatus = "available";
        migrated.Save(cfgPath);
        var explicitAvailable = AppConfig.Load(cfgPath);
        Assert.Equal("available", explicitAvailable.ListingStatus);

        // Clamp upper & lower UiScale bounds
        File.WriteAllText(cfgPath, """{"UiScale": 9.9, "DefaultMinRollRatio": 0.1}""");
        var clamped = AppConfig.Load(cfgPath);
        Assert.Equal(2.5, clamped.UiScale);
        Assert.Equal(0.5, clamped.DefaultMinRollRatio);

        // Corrupt JSON falls back safely
        File.WriteAllText(cfgPath, "{ broken json");
        var fallback = AppConfig.Load(cfgPath);
        Assert.Equal(2.0, fallback.UiScale);
        Assert.False(fallback.AutoHoverPriceBadge);
    }

    [Fact]
    public void HotkeyCopySafety_PreventsAutoRepeat_RespectsStaleTimeoutAndReset_AndNeverInjectsCtrlWhenHeld()
    {
        var guard = new HotkeyRepeatGuard(TimeSpan.FromMilliseconds(2000));
        var t0 = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
        const int vkD = 0x44;

        // Initial key-down triggers
        Assert.True(guard.TryBeginPress(vkD, isKeyDown: true, utcNow: t0));
        // Auto-repeat key-downs before key-up are ignored
        Assert.False(guard.TryBeginPress(vkD, isKeyDown: true, utcNow: t0.AddMilliseconds(50)));
        Assert.False(guard.TryBeginPress(vkD, isKeyDown: true, utcNow: t0.AddMilliseconds(500)));

        // Key-up clears pressed state -> next key-down triggers immediately
        Assert.False(guard.TryBeginPress(vkD, isKeyDown: false, utcNow: t0.AddMilliseconds(600)));
        Assert.True(guard.TryBeginPress(vkD, isKeyDown: true, utcNow: t0.AddMilliseconds(650)));

        // Missed key-up recovers after stale timeout (> 2000ms)
        Assert.False(guard.TryBeginPress(vkD, isKeyDown: true, utcNow: t0.AddMilliseconds(2600)));
        Assert.True(guard.TryBeginPress(vkD, isKeyDown: true, utcNow: t0.AddMilliseconds(2700)));

        // Explicit Reset() clears pressed state (e.g. on focus loss)
        guard.Reset();
        Assert.True(guard.TryBeginPress(vkD, isKeyDown: true, utcNow: t0.AddMilliseconds(2750)));

        // ClipboardCopyPlan never injects Ctrl down/up when physical Ctrl is held
        var planCtrlHeld = ClipboardCopyPlan.Create(physicalCtrlHeld: true, physicalAltHeld: true, physicalShiftHeld: false);
        Assert.False(planCtrlHeld.InjectCtrlDown);
        Assert.False(planCtrlHeld.InjectCtrlUp);
        Assert.True(planCtrlHeld.ReleaseAlt);
        Assert.False(planCtrlHeld.ReleaseShift);

        var planCtrlReleased = ClipboardCopyPlan.Create(physicalCtrlHeld: false, physicalAltHeld: false, physicalShiftHeld: true);
        Assert.True(planCtrlReleased.InjectCtrlDown);
        Assert.True(planCtrlReleased.InjectCtrlUp);
        Assert.False(planCtrlReleased.ReleaseAlt);
        Assert.True(planCtrlReleased.ReleaseShift);
    }
}
