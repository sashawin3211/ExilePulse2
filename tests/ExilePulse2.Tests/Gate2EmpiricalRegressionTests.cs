using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;
using Xunit;

namespace ExilePulse2.Tests;

public sealed class Gate2EmpiricalRegressionTests : IDisposable
{
    private readonly List<string> _tempDirs = new();

    private string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "exilepulse2_gate2_" + Guid.NewGuid().ToString("N"));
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

    // =========================================================================
    // BUG 1: Real stats_ru.json uses "Осталось зарядов - #" on Delirium Tablets
    // =========================================================================
    [Fact]
    public async Task RussianDeliriumTablet_UsesRemaining_OstalosZaryadov_AutoCheckedWithExactMin()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "items_en.json"),
            """{"result":[{"id":"map","label":"Maps","entries":[{"type":"Delirium Tablet"}]}]}""");
        File.WriteAllText(Path.Combine(dir, "items_ru.json"),
            """{"result":[{"id":"map","label":"Карты","entries":[{"type":"Плитка Делириума"}]}]}""");
        File.WriteAllText(Path.Combine(dir, "stats_en.json"),
            """
            {"result":[
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_3879011313","text":"Adds a Mirror of Delirium to a Map \n# use remaining","type":"implicit"}
              ]}
            ]}
            """);
        File.WriteAllText(Path.Combine(dir, "stats_ru.json"),
            """
            {"result":[
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_3879011313","text":"Добавляет Зеркало Делириума на карту\nОсталось зарядов - #","type":"implicit"}
              ]}
            ]}
            """);

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();

        const string ruTablet =
            """
            Класс предмета: Плитки
            Редкость: Обычный
            Плитка Делириума
            --------
            Уровень предмета: 80
            --------
            Добавляет Зеркало Делириума на карту
            Осталось зарядов - 10 (собственное)
            --------
            Можно использовать в личной машине картоходца, чтобы добавить свойства на карту.
            """;

        var item = Poe2ClipboardParser.Parse(ruTablet, meta, minRollRatio: 0.85);
        Assert.Equal("map.tablet", item.TradeCategory);
        Assert.Equal("Delirium Tablet", item.EffectiveSearchBaseType);

        var mod = Assert.Single(item.Mods);
        Assert.Equal("implicit.stat_3879011313", mod.MatchedStat?.Id);
        Assert.True(mod.IsChecked);
        Assert.Equal(10.0, mod.FilterMin);

        var client = new Poe2TradeApiClient(meta, new PoeNinjaExchangeService(dir));
        var reqJson = client.BuildSearchRequestJson(item, new TradeSearchOptions
        {
            RarityFilter = RarityFilterOption.Normal,
            FilterItemLevel = true,
            MinItemLevel = 80
        });

        using var doc = JsonDocument.Parse(reqJson);
        var statFilters = doc.RootElement.GetProperty("query").GetProperty("stats")[0].GetProperty("filters");
        Assert.Equal(1, statFilters.GetArrayLength());
        Assert.Equal("implicit.stat_3879011313", statFilters[0].GetProperty("id").GetString());
        Assert.Equal(10, statFilters[0].GetProperty("value").GetProperty("min").GetInt32());
    }

    // =========================================================================
    // BUG 2: Real stats_en.json only has "#% increased Attribute Requirements"
    //        (reduced roll must negate onto explicit.stat_3639275092 like EE2)
    // =========================================================================
    [Fact]
    public async Task ReducedAttributeRequirements_MatchesPositiveStatWithNegatedRoll()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "items_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "stats_en.json"),
            """
            {"result":[
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_3639275092","text":"#% increased Attribute Requirements","type":"explicit"}
              ]}
            ]}
            """);

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();

        const string armourTxt =
            """
            Item Class: Body Armours
            Rarity: Rare
            Bramble Shell
            Expert Waxed Jacket
            --------
            Item Level: 82
            --------
            25% reduced Attribute Requirements
            """;

        var item = Poe2ClipboardParser.Parse(armourTxt, meta, minRollRatio: 0.85);
        var mod = Assert.Single(item.Mods);
        Assert.NotNull(mod.MatchedStat);
        Assert.Equal("explicit.stat_3639275092", mod.MatchedStat!.Id);
    }

    // =========================================================================
    // BUG 3: Real items_en.json vs items_ru.json differ in entry count, causing
    //        positional index pairing to corrupt RU->EN translations
    // =========================================================================
    [Fact]
    public async Task ItemsTranslation_DoesNotMisalignWhenEnAndRuCountsDiffer()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "stats_en.json"), """{"result":[]}""");

        // Mirrors real bin-app/data/cache/items_en.json vs items_ru.json divergence
        File.WriteAllText(Path.Combine(dir, "items_en.json"),
            """
            {"result":[
              {"id":"armour","label":"Armour","entries":[
                {"type":"Penetrating Quiver"},
                {"type":"Grand Cuisses","text":"Ab Aeterno Grand Cuisses","name":"Ab Aeterno","flags":{"unique":true}}
              ]},
              {"id":"gem","label":"Skill Gems","entries":[
                {"type":"Unbreakable"},
                {"type":"Uncut Support Gem"},
                {"type":"Uncut Support Gem (Level 4)"},
                {"type":"Uncut Support Gem (Level 5)"},
                {"type":"Xoph's Pyre"},
                {"type":"Zarokh's Refrain"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(dir, "items_ru.json"),
            """
            {"result":[
              {"id":"armour","label":"Доспехи","entries":[
                {"type":"Колчан жестоких стрел"},
                {"type":"Колчан пронзающих стрел"},
                {"type":"Великолепные набедренники","text":"Извечные Великолепные набедренники","name":"Извечные","flags":{"unique":true}}
              ]},
              {"id":"gem","label":"Камни умений","entries":[
                {"type":"Неогранённый камень поддержки"},
                {"type":"Неогранённый камень поддержки (уровень 4)"},
                {"type":"Неогранённый камень поддержки (уровень 5)"},
                {"type":"Рефрен Зарока"}
              ]}
            ]}
            """);

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();

        Assert.True(meta.TryTranslateToEnglishBase("Неогранённый камень поддержки (уровень 5)", out var enSup5));
        Assert.Equal("Uncut Support Gem (Level 5)", enSup5);

        if (meta.TryTranslateToEnglishBase("Колчан пронзающих стрел", out var enQuiver))
            Assert.NotEqual("Grand Cuisses", enQuiver);
    }

    // =========================================================================
    // Boundary & Concurrency Stress Checks (OCR + Guards + LRU + RateGovernor)
    // =========================================================================
    [Fact]
    public void RuneshapeOcrParser_NoisySpacingAndShortGenericRewards_PassCleanly()
    {
        var snap = PoeNinjaExchangeService.RebuildLookupDictionaries(new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            ExaltedPerDivine = 300.0,
            AllQuotes =
            [
                new NinjaItemQuote { Id = "verisium", Name = "Verisium", Category = "Verisium", ExaltedValue = 0.5 },
                new NinjaItemQuote { Id = "exalted", Name = "Exalted Orb", Category = "Currency", ExaltedValue = 1.0 },
                new NinjaItemQuote { Id = "chaos", Name = "Chaos Orb", Category = "Currency", ExaltedValue = 10.0 }
            ]
        });

        var lines = new[]
        {
            "Runeshape   Combinations",
            "Skill Leve1 20; Voltaic Barr",
            "I x   Exalted   Orb",
            "l x   Chaos   Orb",
            "2x   Runes",
            "3x   Forgemarks",
            "Gems",
            "Verisium"
        };

        var res = RuneshapeOcrParser.ParseOcrLines(lines, snap, knownGemNames: ["Voltaic Barrier"]);
        Assert.True(res.IsRuneshapeScreen);
        Assert.Contains(res.Rows, r => r.GemName == "Voltaic Barrier" && r.GemLevel == 20);
        Assert.Contains(res.Rows, r => r.ItemName == "Exalted Orb" && r.Quantity == 1);
        Assert.Contains(res.Rows, r => r.ItemName == "Chaos Orb" && r.Quantity == 1 && r.IsTopPick);
        Assert.Contains(res.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Runes" && r.Quantity == 2);
        Assert.Contains(res.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Forgemarks" && r.Quantity == 3);
        Assert.Contains(res.Rows, r => r.IsSpecialNonCurrency && r.ItemName == "Gems");
        Assert.Contains(res.Rows, r => r.ItemName == "Verisium" && r.Quantity == 1);
    }

    [Fact]
    public async Task ConcurrencyStress_HotkeyRepeatGuard_RateGovernor_AndTradeLruCache()
    {
        var guard = new HotkeyRepeatGuard(TimeSpan.FromMilliseconds(200));
        Parallel.For(0, 12, _ =>
        {
            var baseUtc = DateTime.UtcNow;
            for (var i = 0; i < 2000; i++)
            {
                var vk = 0x44 + (i % 3);
                var now = baseUtc.AddMilliseconds(i * 5);
                guard.TryBeginPress(vk, true, now);
                if (i % 2 == 0)
                    guard.TryBeginPress(vk, false, now.AddMilliseconds(1));
                if (i % 101 == 0)
                    guard.Reset();
            }
        });

        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "items_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "stats_en.json"), """{"result":[]}""");

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();
        var ninja = new PoeNinjaExchangeService(dir);

        using var http = new HttpClient(new ConcurrentOkHandler());
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var item = Poe2ClipboardParser.Parse(
            """
            Item Class: Amulets
            Rarity: Rare
            Test
            Amber Amulet
            --------
            Item Level: 80
            """, meta);

        var workers = Enumerable.Range(0, 16).Select(async t =>
        {
            for (var i = 0; i < 25; i++)
            {
                var res = await client.SearchAsync(item, new TradeSearchOptions
                {
                    League = "Conquerors of Wraeclast",
                    FilterItemLevel = true,
                    MinItemLevel = (t * 25 + i) % 150
                });
                Assert.True(string.IsNullOrEmpty(res.ErrorMessage));
            }
        });
        await Task.WhenAll(workers);
    }

    private sealed class ConcurrentOkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            var content = url.Contains("/search/", StringComparison.Ordinal)
                ? """{"id":"s1","total":1,"result":["r1"]}"""
                : """{"result":[{"id":"r1","listing":{"method":"psapi","indexed":"2026-12-23T08:00:00Z","price":{"amount":5,"currency":"exalted"},"account":{"name":"A#1"}},"item":{"ilvl":80}}]}""";
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            };
            resp.Headers.Add("X-Rate-Limit-Policy", "trade-search-request-limit");
            resp.Headers.Add("X-Rate-Limit-Rules", "Ip");
            resp.Headers.Add("X-Rate-Limit-Ip", "1000:10:60");
            resp.Headers.Add("X-Rate-Limit-Ip-State", "1:10:0");
            return Task.FromResult(resp);
        }
    }
}
