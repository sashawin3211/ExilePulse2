using System.Text.Json;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;
using Xunit;

namespace ExilePulse2.Tests;

public sealed class Poe2PriceCheckerTests : IDisposable
{
    private readonly List<string> _tempDirs = new();

    private string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "exilepulse2_test_" + Guid.NewGuid().ToString("N"));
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

    private static TradeMetadataService CreateSeededOfflineMetadata(string cacheDir)
    {
        File.WriteAllText(Path.Combine(cacheDir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");

        File.WriteAllText(Path.Combine(cacheDir, "static_en.json"),
            """{"result":[{"id":"Currency","label":"Currency","entries":[{"id":"exalted","text":"Exalted Orb","image":"/gen/image/ex.png"},{"id":"divine","text":"Divine Orb","image":"/gen/image/div.png"}]}]}""");

        File.WriteAllText(Path.Combine(cacheDir, "items_en.json"),
            """
            {"result":[
              {"id":"accessory","label":"Accessories","entries":[
                {"type":"Stellar Amulet","text":"Astramentis Stellar Amulet","name":"Astramentis"},
                {"type":"Amber Amulet"},
                {"type":"Heavy Belt"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(cacheDir, "items_ru.json"),
            """
            {"result":[
              {"id":"accessory","label":"Аксессуары","entries":[
                {"type":"Амулет со звёздами","text":"Астраментис Амулет со звёздами","name":"Астраментис"},
                {"type":"Амулет с янтарём"},
                {"type":"Тяжёлый пояс"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(cacheDir, "stats_en.json"),
            """
            {"result":[
              {"id":"pseudo","label":"Pseudo","entries":[
                {"id":"pseudo.pseudo_total_elemental_resistance","text":"+#% total Elemental Resistance","type":"pseudo"},
                {"id":"pseudo.pseudo_total_attributes","text":"+# total to Attributes","type":"pseudo"}
              ]},
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_3299347043","text":"# to maximum Life","type":"explicit"},
                {"id":"explicit.stat_4220027924","text":"#% to Cold Resistance","type":"explicit"},
                {"id":"explicit.stat_3372524247","text":"#% to Fire Resistance","type":"explicit"},
                {"id":"explicit.stat_1671376347","text":"#% to Lightning Resistance","type":"explicit"},
                {"id":"explicit.stat_1379411836","text":"# to all Attributes","type":"explicit"},
                {"id":"explicit.stat_2897413282","text":"# to all Attributes","type":"explicit"},
                {"id":"explicit.stat_3984865854","text":"# to Spirit","type":"explicit"},
                {"id":"explicit.stat_2482852589","text":"# to Level of all Projectile Skills","type":"explicit"},
                {"id":"explicit.stat_1509134228","text":"#% increased Physical Damage","type":"explicit"},
                {"id":"explicit.stat_1589917703","text":"Minions deal #% increased Damage","type":"explicit"},
                {"id":"explicit.stat_101878827","text":"#% increased Presence Area of Effect","type":"explicit"},
                {"id":"explicit.stat_3725547027","text":"Shades have #% increased maximum Life","type":"explicit"},
                {"id":"explicit.stat_1829102168","text":"#% increased Duration of Damaging Ailments on Enemies","type":"explicit"},
                {"id":"explicit.stat_1604736568","text":"Recover #% of maximum Mana on Kill (Jewel)","type":"explicit"},
                {"id":"explicit.stat_2541588185","text":"#% increased Duration (Charm)","type":"explicit"},
                {"id":"explicit.stat_1256719186","text":"#% increased Duration (Flask)","type":"explicit"},
                {"id":"explicit.stat_4052037485","text":"# to maximum Energy Shield (Local)","type":"explicit"},
                {"id":"explicit.stat_3489782002","text":"# to maximum Energy Shield","type":"explicit"},
                {"id":"explicit.stat_124859000","text":"#% increased Evasion Rating (Local)","type":"explicit"},
                {"id":"explicit.stat_2106365538","text":"#% increased Evasion Rating","type":"explicit"},
                {"id":"explicit.stat_210067635","text":"#% increased Attack Speed (Local)","type":"explicit"},
                {"id":"explicit.stat_681332047","text":"#% increased Attack Speed","type":"explicit"},
                {"id":"explicit.stat_691932474","text":"# to Accuracy Rating (Local)","type":"explicit"},
                {"id":"explicit.stat_803737631","text":"# to Accuracy Rating","type":"explicit"},
                {"id":"explicit.stat_587431675","text":"#% increased Critical Hit Chance","type":"explicit"},
                {"id":"explicit.stat_2375316951","text":"#% increased Critical Hit Chance","type":"explicit"},
                {"id":"explicit.stat_3831171903|9","text":"Eldritch Battery","type":"explicit"},
                {"id":"explicit.stat_2262736444","text":"Eldritch Battery","type":"explicit"},
                {"id":"explicit.stat_1867001943|7","text":"Grants Lesser Vitae Affinity","type":"explicit"},
                {"id":"explicit.stat_3850797892|41","text":"Grants Moderate Enhancement Affinity","type":"explicit"},
                {"id":"explicit.stat_3753446846","text":"Expeditions in Map have # Remnant","type":"explicit"},
                {"id":"explicit.stat_3078574625","text":"#% increased Effect of Expedition Remnants in Map","type":"explicit"}
              ]},
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_1379411836","text":"# to all Attributes","type":"implicit"},
                {"id":"implicit.stat_4080418644","text":"# to Strength","type":"implicit"},
                {"id":"implicit.stat_1589917703","text":"Minions deal #% increased Damage","type":"implicit"},
                {"id":"implicit.stat_3299347043","text":"# to maximum Life","type":"implicit"},
                {"id":"implicit.stat_1714888636","text":"Adds a Kalguuran Expedition to a Map\n# use remaining","type":"implicit"},
                {"id":"implicit.stat_3879011313","text":"Adds a Mirror of Delirium to a Map\n# use remaining","type":"implicit"}
              ]},
              {"id":"fractured","label":"Fractured","entries":[
                {"id":"fractured.stat_3299347043","text":"# to maximum Life","type":"fractured"},
                {"id":"fractured.stat_3372524247","text":"#% to Fire Resistance","type":"fractured"}
              ]},
              {"id":"desecrated","label":"Desecrated","entries":[
                {"id":"desecrated.stat_4220027924","text":"#% to Cold Resistance","type":"desecrated"}
              ]},
              {"id":"crafted","label":"Crafted","entries":[
                {"id":"crafted.stat_1671376347","text":"#% to Lightning Resistance","type":"crafted"}
              ]},
              {"id":"rune","label":"Augment","entries":[
                {"id":"rune.stat_3556824919","text":"#% to Critical Damage Bonus","type":"augment"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(cacheDir, "stats_ru.json"),
            """
            {"result":[
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_3299347043","text":"# к максимуму здоровья","type":"explicit"},
                {"id":"explicit.stat_4220027924","text":"#% к сопротивлению холоду","type":"explicit"},
                {"id":"explicit.stat_3372524247","text":"#% к сопротивлению огню","type":"explicit"},
                {"id":"explicit.stat_3984865854","text":"# к духу","type":"explicit"},
                {"id":"explicit.stat_4052037485","text":"# к максимуму энергетического щита (На предмете)","type":"explicit"},
                {"id":"explicit.stat_3489782002","text":"# к максимуму энергетического щита","type":"explicit"}
              ]},
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_4080418644","text":"# к силе","type":"implicit"}
              ]}
            ]}
            """);

        var svc = new TradeMetadataService(cacheDir);
        svc.InitializeAsync().GetAwaiter().GetResult();
        return svc;
    }

    [Fact]
    public void Normalizer_HandlesPoe2MarkupBracketsAndAdvancedRolls()
    {
        var strip = StatTextNormalizer.StripPoe2Markup("26% increased [StunThreshold|Stun Threshold]");
        Assert.Equal("26% increased Stun Threshold", strip);

        var adv = StatTextNormalizer.StripClipboardSuffixes("+92(80-99) to maximum Life (implicit)", out var dom, out var tagged);
        Assert.True(tagged);
        Assert.Equal(ModDomain.Implicit, dom);
        Assert.Equal("+92 to maximum Life", adv);

        var skel = StatTextNormalizer.ToCanonicalSkeleton(adv, out var vals);
        Assert.Equal("# to maximum life", skel);
        Assert.Single(vals);
        Assert.Equal(92, vals[0]);

        var tmplSkel = StatTextNormalizer.ToTemplateSkeleton("+#% total to Cold Resistance");
        Assert.Equal("#% total to cold resistance", tmplSkel);
    }

    [Fact]
    public void Parser_ParsesRareQuarterstaffWithDpsAndCtrlAltCBlocks()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());
        const string text =
            """
            Item Class: Quarterstaves
            Rarity: Rare
            Storm Pillar
            Gothic Quarterstaff
            --------
            Quality: +20% (augmented)
            Physical Damage: 200-400 (augmented)
            Elemental Damage: 50-150 (augmented)
            Attacks per Second: 1.50 (augmented)
            Critical Hit Chance: 11.50% (augmented)
            --------
            Sockets: S S
            --------
            Item Level: 82
            --------
            +15% to Critical Damage Bonus (rune)
            --------
            { Prefix Modifier "Tyrannical" (Tier: 1) — Damage, Physical }
            155(150-169)% increased Physical Damage
            """;

        var item = Poe2ClipboardParser.Parse(text, meta, minRollRatio: 0.85);
        Assert.True(item.IsValid);
        Assert.Equal("weapon.warstaff", item.TradeCategory);
        Assert.Equal(2, item.Metrics.AugmentSockets);
        Assert.Equal(450.0, item.Metrics.PhysicalDps);
        Assert.Equal(150.0, item.Metrics.ElementalDps);
        Assert.Equal(600.0, item.Metrics.TotalDps);

        var runeMod = item.Mods.FirstOrDefault(m => m.Domain == ModDomain.Rune);
        Assert.NotNull(runeMod);
        Assert.Equal("rune.stat_3556824919", runeMod!.MatchedStat?.Id);

        var physMod = item.Mods.FirstOrDefault(m => m.Domain == ModDomain.Explicit);
        Assert.NotNull(physMod);
        Assert.Equal("explicit.stat_1509134228", physMod!.MatchedStat?.Id);
        Assert.Equal("T1", physMod.TierTag);
        Assert.Equal(155, physMod.Values[0]);
    }

    [Fact]
    public void Parser_ParsesRareArmourResistsPseudoAndExactSmallLevels()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());
        const string text =
            """
            Item Class: Amulets
            Rarity: Rare
            Sol Idol
            Amber Amulet
            --------
            Item Level: 84
            --------
            +98 to maximum Life
            +40% to Fire Resistance
            +40% to Cold Resistance
            +2 to Level of all Projectile Skills
            """;

        var item = Poe2ClipboardParser.Parse(text, meta, minRollRatio: 0.85);
        Assert.True(item.IsValid);
        Assert.Equal("accessory.amulet", item.TradeCategory);

        var pseudoEle = item.Mods.FirstOrDefault(m => m.IsSynthesizedPseudo && m.MatchedStat?.Id == "pseudo.pseudo_total_elemental_resistance");
        Assert.NotNull(pseudoEle);
        Assert.True(pseudoEle!.IsChecked);
        Assert.Equal(68.0, pseudoEle.FilterMin); // floor(80 * 0.85) = 68

        // Individual Fire/Cold resists should auto-uncheck when Pseudo Ele Res is generated
        Assert.False(item.Mods.First(m => m.MatchedStat?.Id == "explicit.stat_3372524247").IsChecked);
        Assert.False(item.Mods.First(m => m.MatchedStat?.Id == "explicit.stat_4220027924").IsChecked);

        // +2 to Level of all Projectile Skills must keep exact FilterMin = 2 (never rounded down to 1!)
        var lvlMod = item.Mods.First(m => m.MatchedStat?.Id == "explicit.stat_2482852589");
        Assert.Equal(2.0, lvlMod.FilterMin);
    }

    [Fact]
    public void Parser_ParsesUniqueWaystoneCurrencyAndRussianItems()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());

        const string uniqueTxt =
            """
            Item Class: Amulets
            Rarity: Unique
            Astramentis
            Stellar Amulet
            --------
            Item Level: 75
            --------
            +7 to all Attributes (implicit)
            --------
            +92 to all Attributes
            """;
        var u = Poe2ClipboardParser.Parse(uniqueTxt, meta);
        Assert.Equal(Poe2ItemRarity.Unique, u.Rarity);
        Assert.Equal("Astramentis", u.EffectiveSearchName);
        Assert.Equal("Stellar Amulet", u.EffectiveSearchBaseType);

        const string waystoneTxt =
            """
            Item Class: Waystones
            Rarity: Rare
            Lost Path
            Waystone (Tier 15)
            --------
            Waystone Tier: 15
            --------
            Item Level: 80
            --------
            Corrupted
            """;
        var w = Poe2ClipboardParser.Parse(waystoneTxt, meta);
        Assert.Equal("map.waystone", w.TradeCategory);
        Assert.Equal(15, w.WaystoneTier);
        Assert.True(w.Corrupted);

        const string currTxt =
            """
            Item Class: Stackable Currency
            Rarity: Currency
            Exalted Orb
            --------
            Stack Size: 15/20
            """;
        var c = Poe2ClipboardParser.Parse(currTxt, meta);
        Assert.True(c.IsCurrencyOrExchange);
        Assert.Equal(15, c.StackSize);
        Assert.Equal(20, c.StackMax);

        const string ruTxt =
            """
            Класс предмета: Амулеты
            Редкость: Редкий
            Сияние Предков
            Амулет с янтарём
            --------
            Уровень предмета: 80
            --------
            +28 к силе (собственное)
            --------
            +42 к духу
            +85 к максимуму здоровья
            +34% к сопротивлению холоду
            """;
        var ru = Poe2ClipboardParser.Parse(ruTxt, meta);
        Assert.Equal(ItemLanguage.Russian, ru.Language);
        Assert.Equal("Amber Amulet", ru.EffectiveSearchBaseType);
        Assert.Equal("explicit.stat_3984865854", ru.Mods.First(m => m.CleanText.Contains("духу")).MatchedStat?.Id);
        Assert.Equal("explicit.stat_3299347043", ru.Mods.First(m => m.CleanText.Contains("здоровья")).MatchedStat?.Id);
        Assert.Equal("implicit.stat_4080418644", ru.Mods.First(m => m.Domain == ModDomain.Implicit).MatchedStat?.Id);
    }

    [Fact]
    public void TradeApiClient_ParsesPoe2ObjectModsAndInstantBuyoutFeeAndOutliers()
    {
        var dir = NewTempDir();
        var meta = CreateSeededOfflineMetadata(dir);
        var ninja = new PoeNinjaExchangeService(dir);
        var client = new Poe2TradeApiClient(meta, ninja);

        const string fetchJson =
            """
            {
              "result": [
                {
                  "id": "id1",
                  "listing": {
                    "method": "psapi",
                    "fee": 833,
                    "indexed": "2026-12-18T15:52:20Z",
                    "price": { "amount": 1, "currency": "exalted" },
                    "account": { "name": "Fixer#1" }
                  },
                  "item": {
                    "ilvl": 80,
                    "corrupted": false,
                    "implicitMods": [
                      { "description": "26% increased [StunThreshold|Stun Threshold]" }
                    ],
                    "explicitMods": [
                      { "description": "+90 to maximum Life" }
                    ]
                  }
                },
                {
                  "id": "id2",
                  "listing": {
                    "method": "whisper",
                    "indexed": "2026-12-18T15:50:00Z",
                    "price": { "amount": 50, "currency": "exalted" },
                    "account": { "name": "RealSeller#2" }
                  },
                  "item": { "ilvl": 81, "explicitMods": [ { "description": "+95 to maximum Life" } ] }
                }
              ]
            }
            """;

        var rows = client.ParseFetchListingsJson(fetchJson);
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].IsInstantBuyout);
        Assert.Equal(833, rows[0].GoldFee);
        Assert.Contains("26% increased Stun Threshold", rows[0].ModLines);
        Assert.Contains("+90 to maximum Life", rows[0].ModLines);
        Assert.False(rows[1].IsInstantBuyout);
        Assert.Equal(50.0, rows[1].PriceAmount);
    }

    [Fact]
    public void Parser_HandlesPoe2RequiresLineAndUniqueModifierHeaders()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());
        const string hiltlessTxt =
            """
            Item Class: Two Hand Swords
            Rarity: Unique
            Hiltless
            Arced Blade
            --------
            Physical Damage: 64-118 (augmented)
            Critical Hit Chance: 5.00%
            Attacks per Second: 1.40 (augmented)
            --------
            Requires: Level 27, 50 (augmented) Str, 36 (augmented) Dex
            --------
            Item Level: 67
            --------
            { Unique Modifier — Damage, Physical, Attack }
            114(90-130)% increased Physical Damage
            """;

        var item = Poe2ClipboardParser.Parse(hiltlessTxt, meta);
        Assert.True(item.IsValid);
        Assert.Equal("Hiltless", item.EffectiveSearchName);
        Assert.Equal("Arced Blade", item.EffectiveSearchBaseType);
        Assert.Equal("weapon.twosword", item.TradeCategory);
        Assert.Single(item.Mods);
        Assert.Equal("explicit.stat_1509134228", item.Mods[0].MatchedStat?.Id);
        Assert.Equal(114.0, item.Mods[0].Values[0]);
    }

    [Fact]
    public void RateLimitGovernor_ParsesHeadersAndTriggersSafetyPacing()
    {
        var rules = RateLimitGovernor.ParseHeaderRules(
            "trade-search-request-limit",
            "5:10:60,15:60:300",
            "4:10:0,4:60:0");

        Assert.Equal(2, rules.Count);
        Assert.Equal(4, rules[0].CurrentHits);
        Assert.Equal(5, rules[0].MaxHits);

        var gov = new RateLimitGovernor();
        using var resp = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        resp.Headers.Add("X-Rate-Limit-Policy", "trade-search-request-limit");
        resp.Headers.Add("X-Rate-Limit-Rules", "Ip");
        resp.Headers.Add("X-Rate-Limit-Ip", "5:10:60,15:60:300");
        resp.Headers.Add("X-Rate-Limit-Ip-State", "5:10:0,5:60:0");
        gov.RecordResponse(resp);

        var status = gov.EvaluateDelay("trade-search-request-limit");
        Assert.True(status.IsBlocked);
        Assert.True(status.SuggestedWait.TotalSeconds >= 4.0);
    }

    [Fact]
    public async Task NinjaService_ParsesUniqueStashOverviewAndMatchesUncutGems()
    {
        var dir = NewTempDir();
        const string uniqueJson =
            """
            {
              "core": { "rates": { "exalted": 300.0, "chaos": 20.0 } },
              "lines": [
                {
                  "id": 232,
                  "name": "Temporalis",
                  "baseType": "Silk Robe",
                  "detailsId": "temporalis-silk-robe",
                  "icon": "https://web.poecdn.com/temp.png",
                  "primaryValue": 999.0,
                  "listingCount": 5,
                  "corrupted": true,
                  "sparkLine": { "totalChange": 10.0, "data": [0, 10] }
                },
                {
                  "id": 233,
                  "name": "Temporalis",
                  "baseType": "Silk Robe",
                  "detailsId": "temporalis-silk-robe-clean",
                  "icon": "https://web.poecdn.com/temp.png",
                  "primaryValue": 1490.0,
                  "listingCount": 21,
                  "corrupted": false,
                  "sparkLine": { "totalChange": 67.0, "data": [0, 67] }
                }
              ]
            }
            """;

        var dict = new System.Collections.Concurrent.ConcurrentDictionary<string, (NinjaItemQuote Quote, bool Corrupted, int ListingCount)>(StringComparer.OrdinalIgnoreCase);
        double exRate = 250.0, chRate = 18.0;
        var sync = new object();
        PoeNinjaExchangeService.ParseUniqueStashOverviewInto(uniqueJson, "UniqueArmours", dict, ref exRate, ref chRate, sync);

        Assert.Single(dict);
        var entry = dict.Values.First();
        Assert.False(entry.Corrupted);
        Assert.Equal(1490.0, entry.Quote.DivineValue);
        Assert.Equal(1490.0 * 300.0, entry.Quote.ExaltedValue);
        Assert.Equal(67.0, entry.Quote.Change7dPct);

        // Verify TryGetInstantQuote resolves Uncut Skill Gem by ItemLevel -> "(Level 20)"
        var snapFile = Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json");
        var snap = new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 20.0,
            AllQuotes =
            [
                entry.Quote,
                new NinjaItemQuote
                {
                    Id = "uncut-skill-gem-20",
                    Name = "Uncut Skill Gem (Level 20)",
                    Category = "UncutGems",
                    DivineValue = 1.5,
                    ExaltedValue = 450.0,
                    ChaosValue = 30.0
                }
            ]
        };
        File.WriteAllText(snapFile, JsonSerializer.Serialize(snap));

        var svc = new PoeNinjaExchangeService(dir);
        await svc.RefreshAsync("Conquerors of Wraeclast");

        var parsedUniq = Poe2ClipboardParser.Parse(
            """
            Item Class: Body Armours
            Rarity: Unique
            Temporalis
            Silk Robe
            --------
            Item Level: 80
            """);
        Assert.True(svc.TryGetInstantQuote(parsedUniq, out var qUniq));
        Assert.Equal(1490.0, qUniq.DivineValue);

        var parsedGem = Poe2ClipboardParser.Parse(
            """
            Item Class: Skill Gems
            Rarity: Currency
            Uncut Skill Gem
            --------
            Item Level: 20
            """);
        Assert.True(svc.TryGetInstantQuote(parsedGem, out var qGem));
        Assert.Equal(1.5, qGem.DivineValue);
    }

    [Fact]
    public async Task LiveApi_Integration_MetadataNinjaAndTrade2Search_Succeeds()
    {
        var dir = NewTempDir();
        var meta = new TradeMetadataService(dir);
        var ninja = new PoeNinjaExchangeService(dir);

        await Task.WhenAll(
            meta.InitializeAsync(forceRefresh: true),
            ninja.RefreshAsync("Conquerors of Wraeclast", forceRefresh: true));

        Assert.True(meta.IsLoaded);
        Assert.True(meta.StatCount > 4000, $"Expected >4000 stats, got {meta.StatCount}");
        Assert.NotEmpty(meta.Leagues);

        Assert.True(ninja.Snapshot.AllQuotes.Count > 800, $"Expected >800 poe.ninja quotes (including Uniques/SoulCores/UncutGems), got {ninja.Snapshot.AllQuotes.Count}");
        Assert.True(ninja.Snapshot.ExaltedPerDivine > 10);

        const string sampleUnique =
            """
            Item Class: Amulets
            Rarity: Unique
            Astramentis
            Stellar Amulet
            --------
            Item Level: 75
            --------
            +7 to all Attributes (implicit)
            --------
            +92 to all Attributes
            """;

        var parsed = Poe2ClipboardParser.Parse(sampleUnique, meta);
        Assert.True(parsed.IsValid);
        Assert.Contains(parsed.Mods, m => m.MatchedStat != null);
        Assert.True(ninja.TryGetInstantQuote(parsed, out var astramentisNinjaQuote));
        Assert.True(astramentisNinjaQuote.ExaltedValue > 0);

        var client = new Poe2TradeApiClient(meta, ninja);
        var result = await client.SearchAsync(parsed, new TradeSearchOptions
        {
            League = "Conquerors of Wraeclast",
            StatusOption = "available"
        });

        Assert.Null(result.ErrorMessage);
        Assert.False(result.IsRateLimited);
        Assert.False(string.IsNullOrEmpty(result.SearchId));
        Assert.True(result.TotalMatches > 0);
        Assert.NotEmpty(result.Listings);
        Assert.All(result.Listings, r => Assert.True(r.PriceAmount > 0));
    }

    [Fact]
    public void Parser_JewelWithTrailingInstructionAndUniqueWithFlavour_NeverMisclassifiesExplicitAsImplicit()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());

        // Exact Sapphire Jewel from user report (Ctrl+C AND Ctrl+Alt+C variants)
        const string jewelCtrlC =
            """
            Item Class: Jewels
            Rarity: Rare
            Rapture Bliss
            Sapphire
            --------
            Item Level: 81
            --------
            Minions deal 11% increased Damage
            18% increased Presence Area of Effect
            Shades have 15% increased maximum Life
            7% increased Duration of Damaging Ailments on Enemies
            --------
            Place into an allocated Jewel Socket on the Passive Skill Tree. Right click to remove from the Socket.
            """;

        var j1 = Poe2ClipboardParser.Parse(jewelCtrlC, meta);
        Assert.Equal("jewel", j1.TradeCategory);
        Assert.Equal(4, j1.Mods.Count);
        Assert.All(j1.Mods, m => Assert.Equal(ModDomain.Explicit, m.Domain));
        Assert.Equal("explicit.stat_1589917703", j1.Mods[0].MatchedStat?.Id);
        Assert.False(j1.Mods[2].IsChecked); // "Shades have 15% increased maximum Life" is NOT player Life!

        const string jewelCtrlAltC =
            """
            Item Class: Jewels
            Rarity: Rare
            Rapture Bliss
            Sapphire
            --------
            Item Level: 81
            --------
            { Prefix Modifier "Commander's" (Tier: 1) }
            Minions deal 11(8-12)% increased Damage
            18(16-24)% increased Presence Area of Effect
            { Suffix Modifier "of Shadows" (Tier: 1) }
            Shades have 15(10-15)% increased maximum Life
            Recover 2(1-3)% of maximum Mana on Kill
            --------
            Place into an allocated Jewel Socket on the Passive Skill Tree. Right click to remove from the Socket.
            """;

        var j2 = Poe2ClipboardParser.Parse(jewelCtrlAltC, meta);
        Assert.Equal(4, j2.Mods.Count);
        Assert.All(j2.Mods, m => Assert.Equal(ModDomain.Explicit, m.Domain));
        Assert.Equal("explicit.stat_1589917703", j2.Mods[0].MatchedStat?.Id);
        Assert.Equal("explicit.stat_1604736568", j2.Mods[3].MatchedStat?.Id);

        // Unique with flavour text section should keep "+100 to maximum Life" as EXPLICIT, never IMPLICIT!
        const string uniqueWithFlavour =
            """
            Item Class: Body Armours
            Rarity: Unique
            Astramentis
            Amber Amulet
            --------
            Item Level: 75
            --------
            +100 to maximum Life
            --------
            A faint glow illuminates the cold stone.
            """;

        var u = Poe2ClipboardParser.Parse(uniqueWithFlavour, meta);
        var lifeMod = Assert.Single(u.Mods);
        Assert.Equal(ModDomain.Explicit, lifeMod.Domain);
        Assert.Equal("explicit.stat_3299347043", lifeMod.MatchedStat?.Id);
    }

    [Fact]
    public void Matcher_DisambiguatesLocalWeaponLocalArmourGlobalAndCategoryTaggedStats()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());

        // 1. Attack Weapon -> Attack Speed (Local), Accuracy (Local), Crit Chance (Weapon explicit.stat_2375316951)
        const string weaponTxt =
            """
            Item Class: Quarterstaves
            Rarity: Rare
            Tempest Spire
            Gothic Quarterstaff
            --------
            Attacks per Second: 1.75 (augmented)
            Critical Hit Chance: 13.00% (augmented)
            --------
            Item Level: 82
            --------
            22% increased Attack Speed
            +250 to Accuracy Rating
            30% increased Critical Hit Chance
            """;
        var w = Poe2ClipboardParser.Parse(weaponTxt, meta);
        Assert.Equal("explicit.stat_210067635", w.Mods.First(m => m.Skeleton.Contains("attack speed")).MatchedStat?.Id);
        Assert.Equal("explicit.stat_691932474", w.Mods.First(m => m.Skeleton.Contains("accuracy")).MatchedStat?.Id);
        Assert.Equal("explicit.stat_2375316951", w.Mods.First(m => m.Skeleton.Contains("critical hit chance")).MatchedStat?.Id);

        // 2. Gloves (Armour piece) -> Global Attack Speed, Global Accuracy, Local ES!
        const string glovesTxt =
            """
            Item Class: Gloves
            Rarity: Rare
            Dread Grip
            Intricate Gloves
            --------
            Energy Shield: 180 (augmented)
            --------
            Item Level: 82
            --------
            12% increased Attack Speed
            +150 to Accuracy Rating
            +80 to maximum Energy Shield
            25% increased Critical Hit Chance
            """;
        var g = Poe2ClipboardParser.Parse(glovesTxt, meta);
        Assert.Equal("explicit.stat_681332047", g.Mods.First(m => m.Skeleton.Contains("attack speed")).MatchedStat?.Id);
        Assert.Equal("explicit.stat_803737631", g.Mods.First(m => m.Skeleton.Contains("accuracy")).MatchedStat?.Id);
        Assert.Equal("explicit.stat_4052037485", g.Mods.First(m => m.Skeleton.Contains("energy shield")).MatchedStat?.Id);
        Assert.Equal("explicit.stat_587431675", g.Mods.First(m => m.Skeleton.Contains("critical hit chance")).MatchedStat?.Id);

        // 3. Amulet -> Global Energy Shield, Global Attributes (first non-composite primary ID)
        const string amuletTxt =
            """
            Item Class: Amulets
            Rarity: Rare
            Woe Torc
            Amber Amulet
            --------
            Item Level: 80
            --------
            +45 to maximum Energy Shield
            +22 to all Attributes
            """;
        var a = Poe2ClipboardParser.Parse(amuletTxt, meta);
        Assert.Equal("explicit.stat_3489782002", a.Mods.First(m => m.Skeleton.Contains("energy shield")).MatchedStat?.Id);
        Assert.Equal("explicit.stat_1379411836", a.Mods.First(m => m.Skeleton.Contains("all attributes")).MatchedStat?.Id);

        // 4. Russian Helmet -> Local Armour Energy Shield "(На предмете)"
        const string ruHelmTxt =
            """
            Класс предмета: Шлемы
            Редкость: Редкий
            Тёмный венец
            Диадема
            --------
            Энергетический щит: 310 (улучшено)
            --------
            Уровень предмета: 82
            --------
            +112 к максимуму энергетического щита
            """;
        var ruH = Poe2ClipboardParser.Parse(ruHelmTxt, meta);
        Assert.Equal("explicit.stat_4052037485", ruH.Mods.Single().MatchedStat?.Id);

        // 5. Charm vs Flask Duration + Keystone primary non-pipe ID
        const string charmTxt =
            """
            Item Class: Charms
            Rarity: Magic
            Thawing Charm
            --------
            20% increased Duration
            """;
        var ch = Poe2ClipboardParser.Parse(charmTxt, meta);
        Assert.Equal("explicit.stat_2541588185", ch.Mods.Single().MatchedStat?.Id);

        const string flaskTxt =
            """
            Item Class: Life Flasks
            Rarity: Magic
            Ultimate Life Flask
            --------
            20% increased Duration
            """;
        var fl = Poe2ClipboardParser.Parse(flaskTxt, meta);
        Assert.Equal("explicit.stat_1256719186", fl.Mods.Single().MatchedStat?.Id);
    }

    [Fact]
    public async Task Expedition_RemnantTabletAndThaumaturgicFlux_ParseAndMatchCorrectly()
    {
        var dir = NewTempDir();
        var meta = CreateSeededOfflineMetadata(dir);

        const string tabletTxt =
            """
            Item Class: Tablets
            Rarity: Rare
            Lost Excavation
            Expedition Tablet
            --------
            Adds a Kalguuran Expedition to a Map
            8 uses remaining (implicit)
            --------
            Expeditions in Map have 2 Remnants
            25% increased Effect of Expedition Remnants in Map
            """;

        var tablet = Poe2ClipboardParser.Parse(tabletTxt, meta);
        Assert.Equal("map.tablet", tablet.TradeCategory);
        Assert.Equal("implicit.stat_1714888636", tablet.Mods.First(m => m.Domain == ModDomain.Implicit).MatchedStat?.Id);

        var remCount = tablet.Mods.First(m => m.MatchedStat?.Id == "explicit.stat_3753446846");
        var remEffect = tablet.Mods.First(m => m.MatchedStat?.Id == "explicit.stat_3078574625");
        Assert.True(remCount.IsChecked);
        Assert.True(remEffect.IsChecked);

        // Verify Thaumaturgic Flux (Level X) + Verisium quote matching from snapshot
        var snapFile = Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json");
        var snap = new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 20.0,
            AllQuotes =
            [
                new NinjaItemQuote
                {
                    Id = "thaumaturgic-flux-18",
                    Name = "Thaumaturgic Flux (Level 18)",
                    Category = "Expedition",
                    DivineValue = 0.05,
                    ExaltedValue = 15.0,
                    ChaosValue = 1.0
                },
                new NinjaItemQuote
                {
                    Id = "medveds-crest-of-the-circle",
                    Name = "Medved's Crest of the Circle",
                    Category = "Verisium",
                    DivineValue = 2.0,
                    ExaltedValue = 600.0,
                    ChaosValue = 40.0
                }
            ]
        };
        File.WriteAllText(snapFile, JsonSerializer.Serialize(snap));

        var ninja = new PoeNinjaExchangeService(dir);
        await ninja.RefreshAsync("Conquerors of Wraeclast");

        var fluxItem = Poe2ClipboardParser.Parse(
            """
            Item Class: Stackable Currency
            Rarity: Currency
            Thaumaturgic Flux
            --------
            Item Level: 18
            """);
        Assert.True(ninja.TryGetInstantQuote(fluxItem, out var fluxQuote));
        Assert.Equal(15.0, fluxQuote.ExaltedValue);

        var crestItem = Poe2ClipboardParser.Parse(
            """
            Item Class: Stackable Currency
            Rarity: Currency
            Medved's Crest of the Circle
            --------
            Stack Size: 1/10
            """);
        Assert.True(ninja.TryGetInstantQuote(crestItem, out var crestQuote));
        Assert.Equal(2.0, crestQuote.DivineValue);
    }

    [Fact]
    public void RuneshapeOcrParser_PricesRowsWithGlyphNoiseAndPicksBestReward()
    {
        var snap = PoeNinjaExchangeService.RebuildLookupDictionaries(new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 20.0,
            AllQuotes =
            [
                new NinjaItemQuote { Id = "prismatic-alloy", Name = "Prismatic Alloy", Category = "Verisium", DivineValue = 0.4, ExaltedValue = 120.0 },
                new NinjaItemQuote { Id = "greater-transmute", Name = "Greater Orb of Transmutation", Category = "Currency", DivineValue = 0.001, ExaltedValue = 0.3 },
                new NinjaItemQuote { Id = "greater-aug", Name = "Greater Orb of Augmentation", Category = "Currency", DivineValue = 0.0005, ExaltedValue = 0.15 }
            ]
        });

        var ocrLines = new[]
        {
            "Runeshape Combinations",
            "Ea 4 1x Prismatie Alloy",
            "A | Rare Unique Item",
            "3x Greater Orb of Transmutation",
            "3x Greater Orb of Augmentation",
            "GAME PAUSED",
            "Monster Level: 79"
        };

        var res = RuneshapeOcrParser.ParseOcrLines(ocrLines, snap);
        Assert.True(res.IsRuneshapeScreen);
        Assert.Equal(4, res.Rows.Count);

        Assert.Equal("Prismatic Alloy", res.Rows[0].ItemName);
        Assert.Equal(1, res.Rows[0].Quantity);
        Assert.Equal(120.0, res.Rows[0].TotalExalted);
        Assert.True(res.Rows[0].IsTopPick);

        Assert.True(res.Rows[1].IsSpecialNonCurrency);
        Assert.Equal("Rare Unique Item", res.Rows[1].ItemName);
        Assert.False(res.Rows[1].IsTopPick);

        Assert.Equal("Greater Orb of Transmutation", res.Rows[2].ItemName);
        Assert.Equal(3, res.Rows[2].Quantity);
        Assert.Equal(0.9, res.Rows[2].TotalExalted, 3);
        Assert.False(res.Rows[2].IsTopPick);

        Assert.Equal("Greater Orb of Augmentation", res.Rows[3].ItemName);
        Assert.Equal(3, res.Rows[3].Quantity);
        Assert.Equal(0.45, res.Rows[3].TotalExalted, 3);
        Assert.False(res.Rows[3].IsTopPick);

        // Skill Level 20 Runic Gems (including tooltip-occluded names!)
        var knownGems = new[] { "Rain of Blades", "Wardbound Minions", "Voltaic Barrier", "Hollow Shell", "Explosive Transmutation", "Animus Splinters" };
        var gemLines = new[]
        {
            "Runeshape Combinations",
            "Skill Level 20: Rain of Blades",
            "Skill Level 20: Wardbound Minions",
            "Skill Level 20: Voltaic Barr",
            "Skill Level 20: Hollow Sh",
            "Skill Level 20: Explosive Transmutat",
            "Skill Level 20: Animus Splinters",
            "1x Prismatic Alloy"
        };
        var gemRes = RuneshapeOcrParser.ParseOcrLines(gemLines, snap, knownGemNames: knownGems);
        Assert.Equal(7, gemRes.Rows.Count);
        Assert.Equal("Rain of Blades", gemRes.Rows[0].GemName);
        Assert.Equal(20, gemRes.Rows[0].GemLevel);
        Assert.Equal("Voltaic Barrier", gemRes.Rows[2].GemName);
        Assert.Equal("Hollow Shell", gemRes.Rows[3].GemName);
        Assert.Equal("Explosive Transmutation", gemRes.Rows[4].GemName);
    }

    [Fact]
    public void WaystoneEvaluator_FlagsDangerAndJuiceModsLikeExiledExchange2()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());
        const string waystoneTxt =
            """
            Item Class: Waystones
            Rarity: Rare
            Sorrow Trail
            Waystone (Tier 15)
            --------
            Waystone Tier: 15
            --------
            Item Level: 81
            --------
            Players have 60% less Recovery Rate of Life and Energy Shield
            -12% to all maximum Resistances
            45% increased Quantity of Waystones found in Map
            30% increased Monster Pack Size
            """;

        var item = Poe2ClipboardParser.Parse(waystoneTxt, meta);
        var eval = WaystoneEvaluator.Evaluate(item);
        Assert.True(eval.HasFindings);
        Assert.Equal("💀 Опасно!", eval.RiskLabel);
        Assert.Contains(eval.Tags, t => t.IsWarning && t.Label == "-Макс рез");
        Assert.Contains(eval.Tags, t => t.IsWarning && t.Label == "-Реген/Лич");
        Assert.Contains(eval.Tags, t => !t.IsWarning && t.Label == "+Путевые камни");
        Assert.Contains(eval.Tags, t => !t.IsWarning && t.Label == "+Pack Size");
    }

    [Fact]
    public void Parser_TreatsFracturedDesecratedCraftedAsExplicitByDefault_WithFracturedToggle()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());
        const string txt =
            """
            Item Class: Helmets
            Rarity: Rare
            Glyph Crown
            Soldier Greathelm
            --------
            Item Level: 82
            --------
            +120 to maximum Life (fractured)
            +38% to Cold Resistance (desecrated)
            +32% to Lightning Resistance (crafted)
            +35% to Fire Resistance
            """;

        var item = Poe2ClipboardParser.Parse(txt, meta);

        var lifeMod = item.Mods.First(m => m.CleanText.Contains("maximum Life"));
        var coldMod = item.Mods.First(m => m.CleanText.Contains("Cold Resistance"));
        var lightMod = item.Mods.First(m => m.CleanText.Contains("Lightning Resistance"));
        var fireMod = item.Mods.First(m => m.CleanText.Contains("Fire Resistance"));

        // Default domain & MatchedStat must be EXPLICIT across Fractured, Desecrated, Crafted
        Assert.Equal(ModDomain.Explicit, lifeMod.Domain);
        Assert.Equal("explicit.stat_3299347043", lifeMod.MatchedStat?.Id);
        Assert.True(lifeMod.IsOriginallyFractured);
        Assert.True(lifeMod.CanToggleFractured);

        Assert.Equal(ModDomain.Explicit, coldMod.Domain);
        Assert.Equal("explicit.stat_4220027924", coldMod.MatchedStat?.Id);

        Assert.Equal(ModDomain.Explicit, lightMod.Domain);
        Assert.Equal("explicit.stat_1671376347", lightMod.MatchedStat?.Id);

        // User can toggle a specific mod to FRACTURED and back
        Assert.True(lifeMod.ToggleFractured(true));
        Assert.Equal(ModDomain.Fractured, lifeMod.Domain);
        Assert.Equal("fractured.stat_3299347043", lifeMod.MatchedStat?.Id);

        Assert.True(fireMod.CanToggleFractured);
        Assert.True(fireMod.ToggleFractured(true));
        Assert.Equal("fractured.stat_3372524247", fireMod.MatchedStat?.Id);

        Assert.True(lifeMod.ToggleFractured(false));
        Assert.Equal(ModDomain.Explicit, lifeMod.Domain);
        Assert.Equal("explicit.stat_3299347043", lifeMod.MatchedStat?.Id);
    }

    [Fact]
    public void Parser_UniqueJewelWithUnscalableAffinitiesAndFlavourText_MatchesVariantModsAndSkipsFlavour()
    {
        var meta = CreateSeededOfflineMetadata(NewTempDir());
        const string paleSovereignTxt =
            """
            Item Class: Jewels
            Rarity: Unique
            Pale Sovereign's Demand
            Diamond
            --------
            Limited to: 1
            --------
            Item Level: 82
            --------
            Grants Lesser Vitae Affinity(...) — Unscalable Value
            Grants Moderate Enhancement Affinity(...) — Unscalable Value
            --------
            Her endeavours to halt the Waking Decay demanded blood,
            and the nations fell over themselves to answer her call.
            Each offering was a new thread to unravel the Flaw of Flesh,
            though treading new ground does result in some failures...
            --------
            Place into an allocated Jewel Socket on the Passive Skill Tree. Right click to remove from the Socket.
            """;

        var item = Poe2ClipboardParser.Parse(paleSovereignTxt, meta);
        Assert.Equal(2, item.Mods.Count);
        Assert.Equal("explicit.stat_1867001943|7", item.Mods[0].MatchedStat?.Id);
        Assert.Equal("explicit.stat_3850797892|41", item.Mods[1].MatchedStat?.Id);
        Assert.True(item.Mods[0].IsChecked);
        Assert.True(item.Mods[1].IsChecked);
    }

    [Fact]
    public void NormalDeliriumTablet_SkipsMapDeviceDescription_AndFiltersNormalRarityWithMinIlvl()
    {
        var dir = NewTempDir();
        var meta = CreateSeededOfflineMetadata(dir);
        const string deliriumTabletTxt =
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

        var item = Poe2ClipboardParser.Parse(deliriumTabletTxt, meta);
        Assert.Equal("map.tablet", item.TradeCategory);
        Assert.Equal(Poe2ItemRarity.Normal, item.Rarity);
        Assert.Equal(80, item.ItemLevel);
        Assert.Single(item.Mods);
        Assert.Equal("implicit.stat_3879011313", item.Mods[0].MatchedStat?.Id);
        Assert.True(item.Mods[0].IsChecked);

        var ninja = new PoeNinjaExchangeService(dir);
        var client = new Poe2TradeApiClient(meta, ninja);
        var json = client.BuildSearchRequestJson(item, new TradeSearchOptions
        {
            FilterItemLevel = true,
            MinItemLevel = 80
        });

        using var doc = JsonDocument.Parse(json);
        var typeFilters = doc.RootElement
            .GetProperty("query")
            .GetProperty("filters")
            .GetProperty("type_filters")
            .GetProperty("filters");

        Assert.Equal("normal", typeFilters.GetProperty("rarity").GetProperty("option").GetString());
        Assert.Equal(80, typeFilters.GetProperty("ilvl").GetProperty("min").GetInt32());
    }
}
