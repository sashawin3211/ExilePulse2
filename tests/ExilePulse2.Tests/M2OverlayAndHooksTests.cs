using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using ExilePulse2.App;
using ExilePulse2.App.Interop;
using ExilePulse2.App.ViewModels;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;
using Xunit;

namespace ExilePulse2.Tests;

public sealed class M2OverlayAndHooksTests : IDisposable
{
    private readonly List<string> _tempDirs = new();

    private string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "exilepulse2_m2test_" + Guid.NewGuid().ToString("N"));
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

    private sealed class MockTradeHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public MockTradeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        public List<string> RequestUrls { get; } = new();
        public List<string> RequestBodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUrls.Add(request.RequestUri?.ToString() ?? string.Empty);
            RequestBodies.Add(request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : string.Empty);
            return _responder(request);
        }
    }

    private static (TradeMetadataService Meta, PoeNinjaExchangeService Ninja) CreateSeededServices(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");

        File.WriteAllText(Path.Combine(dir, "static_en.json"),
            """
            {"result":[
              {"id":"Currency","label":"Currency","entries":[
                {"id":"exalted","text":"Exalted Orb","image":"/gen/image/ex.png"},
                {"id":"chaos","text":"Chaos Orb","image":"/gen/image/ch.png"},
                {"id":"divine","text":"Divine Orb","image":"/gen/image/div.png"},
                {"id":"greater-iron-rune","text":"Greater Iron Rune","image":"/gen/image/gir.png"},
                {"id":"soul-core-of-azcapa","text":"Soul Core of Azcapa","image":"/gen/image/sca.png"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(dir, "items_en.json"),
            """
            {"result":[
              {"id":"accessory","label":"Accessories","entries":[
                {"type":"Diamond","text":"Pale Sovereign's Demand Diamond","name":"Pale Sovereign's Demand"},
                {"type":"Amber Amulet"}
              ]},
              {"id":"gem","label":"Skill Gems","entries":[
                {"type":"Rain of Blades"},
                {"type":"Voltaic Barrier"}
              ]}
            ]}
            """);

        File.WriteAllText(Path.Combine(dir, "stats_en.json"),
            """
            {"result":[
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_3299347043","text":"# to maximum Life","type":"explicit"},
                {"id":"explicit.stat_1867001943|7","text":"Grants Lesser Vitae Affinity","type":"explicit"},
                {"id":"explicit.stat_3850797892|41","text":"Grants Moderate Enhancement Affinity","type":"explicit"},
                {"id":"explicit.stat_111111","text":"#% increased Effect of Socketed Items","type":"explicit"},
                {"id":"explicit.stat_2262736444","text":"Eldritch Battery","type":"explicit"}
              ]},
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_3879011313","text":"Adds a Mirror of Delirium to a Map\n# use remaining","type":"implicit"}
              ]},
              {"id":"fractured","label":"Fractured","entries":[
                {"id":"fractured.stat_3299347043","text":"# to maximum Life","type":"fractured"}
              ]}
            ]}
            """);

        var meta = new TradeMetadataService(dir);
        meta.InitializeAsync().GetAwaiter().GetResult();

        var snap = new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 20.0,
            AllQuotes =
            [
                new NinjaItemQuote { Id = "greater-iron-rune", Name = "Greater Iron Rune", Category = "Runes", DivineValue = 0.05, ExaltedValue = 15.0, ChaosValue = 1.0, Sparkline = [12, 14, 15] },
                new NinjaItemQuote { Id = "soul-core-of-azcapa", Name = "Soul Core of Azcapa", Category = "SoulCores", DivineValue = 0.5, ExaltedValue = 150.0, ChaosValue = 10.0 },
                new NinjaItemQuote { Id = "hawk-idol", Name = "Hawk Idol", Category = "Idols", DivineValue = 0.1, ExaltedValue = 30.0, ChaosValue = 2.0 },
                new NinjaItemQuote { Id = "liquid-verisium", Name = "Liquid Verisium", Category = "Verisium", DivineValue = 0.5, ExaltedValue = 150.0, ChaosValue = 10.0 },
                new NinjaItemQuote { Id = "rain-of-blades", Name = "Rain of Blades", Category = "LineageSupportGems", DivineValue = 2.0, ExaltedValue = 600.0, ChaosValue = 40.0 }
            ]
        };
        File.WriteAllText(Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json"), JsonSerializer.Serialize(snap));

        var ninja = new PoeNinjaExchangeService(dir);
        ninja.RefreshAsync("Conquerors of Wraeclast").GetAwaiter().GetResult();

        return (meta, ninja);
    }

    private static string GetPoe2PriceCheckerRoot([CallerFilePath] string callerFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(callerFile)!, "..", ".."));

    // =========================================================================
    // 1. OverlayViewModel: Normal Delirium Tablet iLvl 80
    // =========================================================================

    [Fact]
    public async Task OverlayVm_NormalDeliriumTablet_Ilvl80_SetsRarityNormal_Ilvl80_ExactUsesAndSubmitsCorrectSearch()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        var handler = new MockTradeHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"tab_search_1","total":5,"result":["id1"]}""", Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "result": [
                        {
                          "id": "id1",
                          "listing": {
                            "method": "psapi",
                            "fee": 400,
                            "indexed": "2026-12-23T08:00:00Z",
                            "price": { "amount": 45, "currency": "exalted" },
                            "account": { "name": "TabletSeller#1" }
                          },
                          "item": { "ilvl": 80, "implicitMods": [ { "description": "Adds a Mirror of Delirium to a Map\n10 uses remaining" } ] }
                        }
                      ]
                    }
                    """, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig(), meta, ninja, client, _ => { }, () => { });

        const string tabletTxt =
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

        var item = Poe2ClipboardParser.Parse(tabletTxt, meta);
        await vm.LoadItemAsync(item, forcePinned: true);

        Assert.True(vm.ShowRarityPill);
        Assert.True(vm.IsRarityPillActive);
        Assert.Equal(RarityFilterOption.Normal, vm.RarityFilter);
        Assert.Equal("Rarity: Normal", vm.RarityPillText);

        Assert.True(vm.IlvlChip.IsVisible);
        Assert.True(vm.IlvlChip.IsActive);
        Assert.Equal(80, vm.IlvlChip.MinInt);

        var modRow = Assert.Single(vm.Mods);
        Assert.True(modRow.IsChecked);
        Assert.Equal("10", modRow.FilterMinText);

        // Verify exact Trade2 search payload sent by OverlayViewModel
        Assert.Contains(handler.RequestUrls, u => u.Contains("/api/trade2/search/poe2/"));
        var searchBody = handler.RequestBodies[0];
        using var doc = JsonDocument.Parse(searchBody);
        var q = doc.RootElement.GetProperty("query");
        Assert.Equal("Delirium Tablet", q.GetProperty("type").GetString());
        Assert.Equal(10, q.GetProperty("stats")[0].GetProperty("filters")[0].GetProperty("value").GetProperty("min").GetInt32());
        var tf = q.GetProperty("filters").GetProperty("type_filters").GetProperty("filters");
        Assert.Equal("normal", tf.GetProperty("rarity").GetProperty("option").GetString());
        Assert.Equal(80, tf.GetProperty("ilvl").GetProperty("min").GetInt32());

        Assert.Equal(5, vm.MatchedTotal);
        Assert.Single(vm.Listings);
        Assert.Equal("45 ex", vm.FloorPriceText);
    }

    // =========================================================================
    // 2. OverlayViewModel: Pale Sovereign's Demand (Unscalable, Hidden Mods, Variant)
    // =========================================================================

    [Fact]
    public async Task OverlayVm_PaleSovereignsDemand_ExposesUnscalable_TogglesHiddenMods_AndChecksVariants()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        var handler = new MockTradeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"id":"uniq1","total":0,"result":[]}""", Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig(), meta, ninja, client, _ => { }, () => { });

        const string paleTxt =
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
            10(10-10)% increased Effect of Socketed Items
            Eldritch Battery
            --------
            Her endeavours to halt the Waking Decay demanded blood.
            """;

        var item = Poe2ClipboardParser.Parse(paleTxt, meta);
        await vm.LoadItemAsync(item, forcePinned: true);

        Assert.Equal(4, vm.Mods.Count);
        Assert.Equal(2, vm.HiddenModsCount);
        Assert.True(vm.HasHiddenMods);
        Assert.Contains("2", vm.ShowHiddenButtonText);

        // VisibleMods shows only the 2 Unscalable Variant mods initially
        Assert.Equal(2, vm.VisibleMods.Count);
        Assert.All(vm.VisibleMods, m =>
        {
            Assert.True(m.IsUnscalable);
            Assert.True(m.IsVariantTag);
            Assert.Equal("VARIANT", m.DomainLabel);
            Assert.True(m.IsChecked);
        });

        // Toggling ShowHiddenMods reveals only the 2 hidden fixed/non-variable stats
        vm.ToggleShowHiddenModsCommand.Execute(null);
        Assert.True(vm.ShowHiddenMods);
        Assert.Equal(2, vm.VisibleMods.Count);
        Assert.All(vm.VisibleMods, m => Assert.True(m.IsHiddenByDefault));

        // Toggling back restores the 2 active variant mods
        vm.ToggleShowHiddenModsCommand.Execute(null);
        Assert.False(vm.ShowHiddenMods);
        Assert.Equal(2, vm.VisibleMods.Count);
    }

    // =========================================================================
    // 3. OverlayViewModel: [F] Fractured toggle on ModFilterItemVm
    // =========================================================================

    [Fact]
    public async Task OverlayVm_ModRowFracturedToggle_FlipsDomainBetweenExplicitAndFractured()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        var handler = new MockTradeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"id":"frac1","total":0,"result":[]}""", Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig { SmartInitialSearch = false, LockedInitialSearch = false }, meta, ninja, client, _ => { }, () => { });

        const string rareTxt =
            """
            Item Class: Amulets
            Rarity: Rare
            Glyph Heart
            Amber Amulet
            --------
            Item Level: 82
            --------
            +105 to maximum Life (fractured)
            """;

        var item = Poe2ClipboardParser.Parse(rareTxt, meta);
        await vm.LoadItemAsync(item, forcePinned: true);

        var modRow = Assert.Single(vm.Mods);
        Assert.True(modRow.CanToggleFractured);
        Assert.True(modRow.IsOriginallyFractured);
        Assert.False(modRow.IsFractured);
        Assert.Equal("EXPLICIT", modRow.DomainLabel);
        Assert.Equal("explicit.stat_3299347043", modRow.Model.MatchedStat?.Id);

        // Toggle [F] ON
        modRow.ToggleFracturedCommand.Execute(null);
        Assert.True(modRow.IsFractured);
        Assert.Equal(ModDomain.Fractured, modRow.Model.Domain);
        Assert.Equal("FRACTURED", modRow.DomainLabel);
        Assert.Equal("fractured.stat_3299347043", modRow.Model.MatchedStat?.Id);

        // Toggle [F] OFF
        modRow.ToggleFracturedCommand.Execute(null);
        Assert.False(modRow.IsFractured);
        Assert.Equal(ModDomain.Explicit, modRow.Model.Domain);
        Assert.Equal("EXPLICIT", modRow.DomainLabel);
        Assert.Equal("explicit.stat_3299347043", modRow.Model.MatchedStat?.Id);
    }

    // =========================================================================
    // 4. OverlayViewModel: Runes, Soul Cores, Idols + Exchange Bulk Tabs
    // =========================================================================

    [Fact]
    public async Task OverlayVm_Socketables_PopulateAugmentEffects_AndRunExchangeModeTabs()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        const string exchangeJson =
            """
            {
              "id": "exch_rune_1",
              "total": 12,
              "result": {
                "o1": {
                  "id": "o1",
                  "listing": {
                    "indexed": "2026-12-23T08:00:00Z",
                    "account": { "name": "ExSeller#1", "lastCharacterName": "ExChar", "online": {} },
                    "offers": [ { "exchange": { "currency": "exalted", "amount": 15 }, "item": { "currency": "greater-iron-rune", "amount": 1, "stock": 10 } } ]
                  }
                },
                "o2": {
                  "id": "o2",
                  "listing": {
                    "indexed": "2026-12-23T08:05:00Z",
                    "account": { "name": "ChSeller#2", "lastCharacterName": "ChChar", "online": { "status": "afk" } },
                    "offers": [ { "exchange": { "currency": "chaos", "amount": 2 }, "item": { "currency": "greater-iron-rune", "amount": 2, "stock": 8 } } ]
                  }
                },
                "o3": {
                  "id": "o3",
                  "listing": {
                    "indexed": "2026-12-23T08:07:00Z",
                    "account": { "name": "DivSeller#3", "lastCharacterName": "DivChar" },
                    "offers": [ { "exchange": { "currency": "divine", "amount": 1 }, "item": { "currency": "greater-iron-rune", "amount": 20, "stock": 40 } } ]
                  }
                }
              }
            }
            """;

        var handler = new MockTradeHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/api/trade2/exchange/poe2/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(exchangeJson, Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"item_fallback","total":0,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig(), meta, ninja, client, _ => { }, () => { });

        // 4a. Greater Iron Rune -> AugmentEffects + Exchange Bulk mode with Exalted / Chaos / Divine tabs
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
            """;

        var rune = Poe2ClipboardParser.Parse(runeTxt, meta);
        Assert.True(rune.IsSocketable);
        await vm.LoadItemAsync(rune, forcePinned: true);

        Assert.True(vm.HasAugmentEffects);
        Assert.Equal(2, vm.AugmentEffects.Count);
        Assert.True(vm.CanUseExchangeMode);
        Assert.True(vm.IsExchangeMode);
        Assert.True(vm.ShowExchangeTable);
        Assert.False(vm.ShowItemTradeTable);

        Assert.Equal("Exalted (1)", vm.ExchangeExaltedTabLabel);
        Assert.Equal("Chaos (1)", vm.ExchangeChaosTabLabel);
        Assert.Equal("Divine (1)", vm.ExchangeDivineTabLabel);
        Assert.Single(vm.ExchangeOffers);
        Assert.Equal("15", vm.ExchangeOffers[0].UnitPriceText);

        // Switch to Chaos and Divine tabs
        vm.SelectExchangeChaosCommand.Execute(null);
        Assert.True(vm.IsExchangeChaosSelected);
        Assert.Equal("chaos / шт", vm.ExchangeRateColumnHeader);
        Assert.Equal("ChChar", Assert.Single(vm.ExchangeOffers).SellerText);

        vm.SelectExchangeDivineCommand.Execute(null);
        Assert.True(vm.IsExchangeDivineSelected);
        Assert.Equal("div / шт", vm.ExchangeRateColumnHeader);
        Assert.Equal("DivChar", Assert.Single(vm.ExchangeOffers).SellerText);

        // 4b. Soul Core of Azcapa -> IsSocketable + Exchange mode
        const string soulCoreTxt =
            """
            Item Class: Socketable
            Rarity: Currency
            Soul Core of Azcapa
            --------
            Stack Size: 1/10
            --------
            Martial Weapon: +15 to Spirit
            """;
        var soulCore = Poe2ClipboardParser.Parse(soulCoreTxt, meta);
        Assert.True(soulCore.IsSocketable);
        await vm.LoadItemAsync(soulCore, forcePinned: true);
        Assert.True(vm.HasAugmentEffects);
        Assert.True(vm.CanUseExchangeMode);
        Assert.True(vm.IsExchangeMode);

        // 4c. Hawk Idol (missing StaticTradeTag) -> falls back to Item Trade mode cleanly without Exchange crash
        const string hawkTxt =
            """
            Item Class: Socketable
            Rarity: Currency
            Hawk Idol
            --------
            Stack Size: 1/10
            --------
            Armour: 12% increased Evasion Rating
            """;
        var hawk = Poe2ClipboardParser.Parse(hawkTxt, meta);
        Assert.True(hawk.IsSocketable);
        await vm.LoadItemAsync(hawk, forcePinned: true);
        Assert.True(vm.HasAugmentEffects);
        Assert.False(vm.CanUseExchangeMode);
        Assert.False(vm.IsExchangeMode);
        Assert.True(vm.ShowItemTradeTable);
    }

    // =========================================================================
    // 5. OverlayViewModel: Runeshape OCR panel + Gem pricing
    // =========================================================================

    [Fact]
    public async Task OverlayVm_LoadRuneshapeScan_ResolvesGemsVerisiumForgemarksRunesCurrencyWithoutCrashing()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        var handler = new MockTradeHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"gem_search","total":3,"result":["g1"]}""", Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "result": [
                        {
                          "id": "g1",
                          "listing": {
                            "method": "psapi",
                            "indexed": "2026-12-23T08:00:00Z",
                            "price": { "amount": 90, "currency": "exalted" },
                            "account": { "name": "GemSeller#1" }
                          },
                          "item": { "ilvl": 80 }
                        }
                      ]
                    }
                    """, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig(), meta, ninja, client, _ => { }, () => { });

        var ocrLines = new[]
        {
            "Runeshape Combinations",
            "Skill Level 20: Rain of Blades",   // priced via poe.ninja (600 ex / 2 div)
            "Skill Level 20: Voltaic Barrier",  // priced via mocked Trade2 gem search (90 ex)
            "1x Liquid Verisium",
            "Forgemarks",
            "Runes",
            "Currency"
        };

        var scan = RuneshapeOcrParser.ParseOcrLines(ocrLines, ninja.Snapshot, knownGemNames: new[] { "Rain of Blades", "Voltaic Barrier" });
        vm.LoadRuneshapeScan(scan, forcePinned: true);

        Assert.True(vm.HasRuneshapeRows);
        Assert.False(vm.HasNormalTradeUi);
        Assert.Equal(6, vm.RuneshapeRows.Count);

        // Allow background FetchRuneshapeGemPricesAsync to complete deterministically
        for (var i = 0; i < 40; i++)
        {
            var rain = vm.RuneshapeRows.First(r => r.Model.GemName == "Rain of Blades");
            var voltaic = vm.RuneshapeRows.First(r => r.Model.GemName == "Voltaic Barrier");
            if (rain.Model.TotalExalted > 0 && voltaic.Model.TotalExalted > 0)
                break;
            await Task.Delay(25);
        }

        var rainRow = vm.RuneshapeRows.First(r => r.Model.GemName == "Rain of Blades");
        Assert.Equal(600.0, rainRow.Model.TotalExalted);
        Assert.True(rainRow.IsTopPick);

        var voltaicRow = vm.RuneshapeRows.First(r => r.Model.GemName == "Voltaic Barrier");
        Assert.Equal(90.0, voltaicRow.Model.TotalExalted);

        Assert.Contains(vm.RuneshapeRows, r => r.Model.ItemName == "Liquid Verisium");
        Assert.Contains(vm.RuneshapeRows, r => r.Model.IsSpecialNonCurrency && r.Model.ItemName == "Forgemarks");
        Assert.Contains(vm.RuneshapeRows, r => r.Model.IsSpecialNonCurrency && r.Model.ItemName == "Runes");
        Assert.Contains(vm.RuneshapeRows, r => r.Model.IsSpecialNonCurrency && r.Model.ItemName == "Currency");
    }

    // =========================================================================
    // 6. DashboardViewModel & Zero Background Ctrl Auto-Spam Verification
    // =========================================================================

    [Fact]
    public void DashboardVm_ClampsUiScaleAndWindowDimensions_AndExcludesOnlineLeagueStatus()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);
        var cfgPath = Path.Combine(dir, "settings.json");
        var cfg = new AppConfig();

        var vm = new DashboardViewModel(cfg, cfgPath, meta, ninja, _ => { });

        // UiScale defaults to 2.0 and clamps to [1.0, 2.5]
        Assert.Equal(2.0, vm.UiScale);
        vm.UiScale = 0.25;
        Assert.Equal(1.0, vm.UiScale);
        vm.UiScale = 9.0;
        Assert.Equal(2.5, vm.UiScale);
        vm.UiScale = 2.0;

        // Clamped within work area (and never overflows 1920x1080 when work area is <= 1080p)
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width > 100 && workArea.Height > 100)
        {
            Assert.True(vm.WindowWidth <= Math.Max(700.0, workArea.Width - 24.0));
            Assert.True(vm.WindowHeight <= Math.Max(480.0, workArea.Height - 24.0));
        }

        // StatusOptions: available, securable, online, any (NO onlineleague)
        Assert.Equal(new[] { "available", "securable", "online", "any" }, vm.StatusOptions.ToArray());
        Assert.DoesNotContain("onlineleague", vm.StatusOptions, StringComparer.OrdinalIgnoreCase);

        // SaveSettings enforces AutoHoverPriceBadge = false
        cfg.AutoHoverPriceBadge = true;
        vm.SaveSettings();
        Assert.False(cfg.AutoHoverPriceBadge);
        var reloaded = AppConfig.Load(cfgPath);
        Assert.False(reloaded.AutoHoverPriceBadge);
    }

    [Fact]
    public void ZeroBackgroundCtrlAutoSpam_VerifiedViaReflectionAndSourceInspection()
    {
        // 1. Reflection checks on App, DashboardViewModel, and NativeOverlayHooks
        var appFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Assert.Null(typeof(ExilePulse2.App.App).GetField("_autoHoverTimer", appFlags));
        Assert.Null(typeof(ExilePulse2.App.App).GetField("_trayAutoHoverItem", appFlags));
        Assert.Null(typeof(ExilePulse2.App.App).GetMethod("AutoHoverTickAsync", appFlags));

        Assert.Null(typeof(DashboardViewModel).GetProperty("AutoHoverPriceBadge"));
        Assert.Null(typeof(DashboardViewModel).GetProperty("AutoHoverShowRareHint"));
        Assert.Null(typeof(DashboardViewModel).GetProperty("AutoHoverDwellMs"));

        var repeatGuardField = typeof(NativeOverlayHooks).GetField("_repeatGuard", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(repeatGuardField);
        Assert.Equal(typeof(HotkeyRepeatGuard), repeatGuardField!.FieldType);

        // 2. Source inspection on App.xaml.cs, DashboardWindow.xaml, NativeOverlayHooks.cs
        var root = GetPoe2PriceCheckerRoot();
        var appCs = File.ReadAllText(Path.Combine(root, "src", "ExilePulse2.App", "App.xaml.cs"));
        var dashXaml = File.ReadAllText(Path.Combine(root, "src", "ExilePulse2.App", "Views", "DashboardWindow.xaml"));
        var hooksCs = File.ReadAllText(Path.Combine(root, "src", "ExilePulse2.App", "Interop", "NativeOverlayHooks.cs"));

        Assert.DoesNotContain("_autoHoverTimer", appCs, StringComparison.Ordinal);
        Assert.DoesNotContain("AutoHoverTickAsync", appCs, StringComparison.Ordinal);
        Assert.DoesNotContain("_trayAutoHoverItem", appCs, StringComparison.Ordinal);

        Assert.DoesNotContain("AutoHoverPriceBadge", dashXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("AutoHoverDwellMs", dashXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("AutoHoverShowRareHint", dashXaml, StringComparison.Ordinal);

        Assert.Contains("HotkeyRepeatGuard", hooksCs, StringComparison.Ordinal);
        Assert.Contains("ClipboardCopyPlan.Create", hooksCs, StringComparison.Ordinal);
        Assert.Contains("IsCtrlPhysicallyHeld()", hooksCs, StringComparison.Ordinal);
        Assert.Contains("ReleaseStuckInjectedModifiersAndResetGuard", hooksCs, StringComparison.Ordinal);
        // Never allow ReconcileModifierStatesFromOs() to promote _physicalLCtrlDown = true from GetAsyncKeyState (which sees SendInput-injected Ctrl!)
        Assert.DoesNotContain("GetAsyncKeyState(VK_LCONTROL) & 0x8000) != 0) _physicalLCtrlDown = true", hooksCs, StringComparison.Ordinal);
    }

    [Fact]
    public void AppleThemeManager_SwitchesDarkLiquidGlassAndLightAppleHig_AndPersistsInAppConfig()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);
        var cfgPath = Path.Combine(dir, "settings.json");

        var cfg = new AppConfig();
        Assert.Equal("dark", cfg.AppleTheme);

        cfg.AppleTheme = "light";
        cfg.Save(cfgPath);
        var reloadedLight = AppConfig.Load(cfgPath);
        Assert.Equal("light", reloadedLight.AppleTheme);

        cfg.AppleTheme = "invalid-value";
        cfg.Save(cfgPath);
        var reloadedNormalized = AppConfig.Load(cfgPath);
        Assert.Equal("dark", reloadedNormalized.AppleTheme);

        using var http = new HttpClient(new MockTradeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(cfg, meta, ninja, client, _ => { }, () => { });

        var prevLight = ExilePulse2.App.Themes.AppleThemeManager.IsLight;
        try
        {
            ExilePulse2.App.Themes.AppleThemeManager.ApplyTheme(false, new ResourceDictionary());
            Assert.False(ExilePulse2.App.Themes.AppleThemeManager.IsLight);
            vm.RefreshThemeBrushes();
            var darkRow = new TradeListingRowVm(new TradeListingRow { PriceAmount = 10, CurrencyId = "exalted", ExaltedEquivalent = 10 });
            var darkFg = ((System.Windows.Media.SolidColorBrush)darkRow.PriceColorBrush).Color;
            Assert.True(darkFg.R > 200 && darkFg.G > 200 && darkFg.B > 200);

            ExilePulse2.App.Themes.AppleThemeManager.ApplyTheme(true, new ResourceDictionary());
            Assert.True(ExilePulse2.App.Themes.AppleThemeManager.IsLight);
            vm.RefreshThemeBrushes();
            var lightRow = new TradeListingRowVm(new TradeListingRow { PriceAmount = 10, CurrencyId = "exalted", ExaltedEquivalent = 10 });
            var lightFg = ((System.Windows.Media.SolidColorBrush)lightRow.PriceColorBrush).Color;
            Assert.True(lightFg.R < 60 && lightFg.G < 60 && lightFg.B < 60);
        }
        finally
        {
            ExilePulse2.App.Themes.AppleThemeManager.ApplyTheme(prevLight, new ResourceDictionary());
        }
    }

    [Fact]
    public async Task DashboardVm_MovingMinRollPctSlider_ImmediatelyUpdatesConfigAndInitialOverlayPriceCheck()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);
        var cfgPath = Path.Combine(dir, "settings.json");
        var cfg = new AppConfig(); // starts at DefaultMinRollRatio = 0.85

        var dvm = new DashboardViewModel(cfg, cfgPath, meta, ninja, _ => { });
        Assert.Equal(85, dvm.MinRollPct);

        // User drags slider to 95% WITHOUT clicking "Сохранить настройки"
        dvm.MinRollPct = 95;

        // Config in memory AND persisted settings.json must immediately reflect 0.95 (NOT 0.85!)
        Assert.Equal(0.95, cfg.DefaultMinRollRatio, 3);
        var reloaded = AppConfig.Load(cfgPath);
        Assert.Equal(0.95, reloaded.DefaultMinRollRatio, 3);

        // Now user presses Ctrl+D on a Rare item with +100 Life and 200 ES
        const string helmetTxt =
            """
            Item Class: Helmets
            Rarity: Rare
            Rapture Bliss
            Expert Feathered Tiara
            --------
            Quality: +20% (augmented)
            Energy Shield: 200 (augmented)
            --------
            Item Level: 82
            --------
            +100 to maximum Life
            """;

        var parsed = Poe2ClipboardParser.Parse(helmetTxt, meta, cfg.DefaultMinRollRatio);
        Assert.Equal(95.0, parsed.Mods[0].FilterMin);

        var handler = new MockTradeHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"s1","total":0,"result":[]}""", Encoding.UTF8, "application/json") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"result":[]}""", Encoding.UTF8, "application/json") };
        });

        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var ovm = new OverlayViewModel(cfg, meta, ninja, client, _ => { }, () => { });

        await ovm.LoadItemAsync(parsed, forcePinned: true);

        // Mod FilterMinText and EsChip must both use 95% (95 and 190), NOT 85% (85 and 170)!
        Assert.Equal("95", ovm.Mods[0].FilterMinText);
        Assert.Equal(190, ovm.EsChip.MinInt);

        // Custom ±5% segment pill must be active, and ±15% must NOT be falsely highlighted
        Assert.True(ovm.HasCustomRollPreset);
        Assert.Equal("±5%", ovm.CustomRollLabel);
        Assert.True(ovm.IsRollCustom);
        Assert.False(ovm.IsRoll15);
        Assert.False(ovm.IsRoll10);
        Assert.False(ovm.IsRollExact);
    }

    [Fact]
    public async Task GitHubUpdateService_ChecksLatestRelease_ValidatesTrustedHosts_AndPreservesSettingsInScript()
    {
        var handler = new MockTradeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {
                  "tag_name": "v1.2.0",
                  "html_url": "https://github.com/sashawin3211/ExilePulse2/releases/tag/v1.2.0",
                  "body": "Faster OCR and new filters",
                  "assets": [
                    {
                      "name": "ExilePulse2-win-x64.zip",
                      "size": 31457280,
                      "browser_download_url": "https://github.com/sashawin3211/ExilePulse2/releases/download/v1.2.0/ExilePulse2-win-x64.zip"
                    }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        });

        using var http = new HttpClient(handler);
        var svc = new GitHubUpdateService(http);

        var newer = await svc.CheckForUpdateAsync("sashawin3211/ExilePulse2", new Version(1, 1, 0));
        Assert.True(newer.IsUpdateAvailable);
        Assert.Equal("v1.2.0", newer.LatestTag);
        Assert.Equal("ExilePulse2-win-x64.zip", newer.AssetName);
        Assert.Equal("https://github.com/sashawin3211/ExilePulse2/releases/download/v1.2.0/ExilePulse2-win-x64.zip", newer.DownloadUrl);

        var same = await svc.CheckForUpdateAsync("sashawin3211/ExilePulse2", new Version(1, 2, 0));
        Assert.False(same.IsUpdateAvailable);

        Assert.True(GitHubUpdateService.IsTrustedGitHubDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset/file.zip"));
        Assert.False(GitHubUpdateService.IsTrustedGitHubDownloadUrl("http://github.com/sashawin3211/ExilePulse2/file.zip"));
        Assert.False(GitHubUpdateService.IsTrustedGitHubDownloadUrl("https://evil.example.com/github.com/file.zip"));

        var ps = GitHubUpdateService.BuildUpdaterPowerShellScript(1234, @"C:\Temp\upd", @"C:\Temp\upd\app", @"C:\Games\ExilePulse2");
        Assert.Contains("$_.Name -ieq 'data'", ps, StringComparison.Ordinal);
        Assert.Contains("ExilePulse2.exe", ps, StringComparison.Ordinal);

        // Verify FormatAssetSize never prints "801 МБ" for 80.06 MB (83,945,447 bytes) and formats KB cleanly for <1 MB delta patches!
        Assert.DoesNotContain("801", DashboardViewModel.FormatAssetSize(83_945_447L), StringComparison.Ordinal);
        Assert.Contains("80", DashboardViewModel.FormatAssetSize(83_945_447L), StringComparison.Ordinal);
        Assert.Contains("КБ", DashboardViewModel.FormatAssetSize(420 * 1024L), StringComparison.Ordinal);

        // Verify delta-patch-net10.zip (~400 KB) is preferred automatically when coreclr.dll is already present locally,
        // and full ExilePulse2-win-x64.zip is chosen for clean installs!
        var deltaHandler = new MockTradeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {
                  "tag_name": "v1.3.0",
                  "html_url": "https://github.com/sashawin3211/ExilePulse2/releases/tag/v1.3.0",
                  "body": "Delta update test",
                  "assets": [
                    {
                      "name": "ExilePulse2-win-x64.zip",
                      "size": 72000000,
                      "browser_download_url": "https://github.com/sashawin3211/ExilePulse2/releases/download/v1.3.0/ExilePulse2-win-x64.zip"
                    },
                    {
                      "name": "delta-patch-net10.zip",
                      "size": 430000,
                      "browser_download_url": "https://github.com/sashawin3211/ExilePulse2/releases/download/v1.3.0/delta-patch-net10.zip"
                    }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        });
        using var deltaHttp = new HttpClient(deltaHandler);
        var deltaSvc = new GitHubUpdateService(deltaHttp);

        var emptyInstallDir = NewTempDir();
        var cleanRes = await deltaSvc.CheckForUpdateAsync("sashawin3211/ExilePulse2", new Version(1, 2, 0), installBaseDir: emptyInstallDir);
        Assert.Equal("ExilePulse2-win-x64.zip", cleanRes.AssetName);

        var scInstallDir = NewTempDir();
        File.WriteAllText(Path.Combine(scInstallDir, "coreclr.dll"), "stub");
        var scRes = await deltaSvc.CheckForUpdateAsync("sashawin3211/ExilePulse2", new Version(1, 2, 0), installBaseDir: scInstallDir);
        Assert.Equal("delta-patch-net10.zip", scRes.AssetName);
        Assert.Equal(430000L, scRes.AssetSizeBytes);
    }

    [Fact]
    public async Task OverlayVm_AffixEdits_DebounceFor1Second_AndFlushImmediatelyOnMouseLeave()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        var searchHits = 0;
        var handler = new MockTradeHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref searchHits);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"deb_1","total":3,"result":[]}""", Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"result":[]}""", Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var cfg = new AppConfig { SmartInitialSearch = true };
        var vm = new OverlayViewModel(cfg, meta, ninja, client, _ => { }, () => { });

        // Verify default debounce is 3000 ms (3 seconds)
        Assert.Equal(3000, vm.SearchDebounceMs);

        // Use 350ms window in unit test for fast deterministic assertions while exercising exact debounce + flush code paths
        vm.SearchDebounceMs = 350;

        const string itemTxt =
            """
            Item Class: Helmets
            Rarity: Rare
            Rapture Bliss
            Amber Amulet
            --------
            Item Level: 82
            --------
            +90 to maximum Life
            Eldritch Battery
            """;

        var parsed = Poe2ClipboardParser.Parse(itemTxt, meta);
        await vm.LoadItemAsync(parsed, forcePinned: true);
        Assert.Equal(1, searchHits); // initial search on open

        // 1. Moving mouse out when NO edits were made must fire ZERO searches
        await vm.FlushPendingSearchAsync();
        Assert.Equal(1, searchHits);

        // 2. Rapid burst of checkbox toggles + roll edits + preset click must NOT fire before debounce expires
        vm.Mods[0].IsChecked = false;
        vm.Mods[0].IsChecked = true;
        vm.Mods[0].FilterMinText = "75";
        vm.Mods[1].IsChecked = true;
        Assert.True(vm.HasPendingSearch);

        await Task.Delay(90);
        Assert.Equal(1, searchHits); // Still 0 extra searches burned!

        // Wait for debounce window to elapse -> fires ONE coalesced search
        await Task.Delay(420);
        Assert.Equal(2, searchHits);
        Assert.False(vm.HasPendingSearch);

        // 3. Another affix edit followed immediately by mouse-leave flush fires RIGHT AWAY and does NOT double-fire later
        vm.Mods[0].FilterMinText = "80";
        Assert.True(vm.HasPendingSearch);

        await vm.FlushPendingSearchAsync();
        Assert.Equal(3, searchHits);
        Assert.False(vm.HasPendingSearch);

        // Even after original 350ms timer window passes, no duplicate 4th search is sent
        await Task.Delay(420);
        Assert.Equal(3, searchHits);
    }

    [Fact]
    public async Task DashboardVm_EconomyTab_LazyBuilds1500Quotes_SwapsAtomically_AndFiltersUnder50Ms()
    {
        var dir = NewTempDir();
        var (meta, _) = CreateSeededServices(dir);

        var largeQuotes = new List<NinjaItemQuote>(1500);
        for (var i = 0; i < 1500; i++)
        {
            var isRune = i % 10 == 0;
            largeQuotes.Add(new NinjaItemQuote
            {
                Id = $"item-{i}",
                Name = isRune ? $"Greater Rune #{i}" : $"Currency Fragment #{i}",
                Category = isRune ? "Runes" : "Fragments",
                ExaltedValue = 1500 - i,
                DivineValue = Math.Round((1500 - i) / 300.0, 4),
                ChaosValue = Math.Round((1500 - i) / 15.0, 2),
                VolumeDivine = 42.5,
                Change7dPct = (i % 2 == 0) ? 12.4 : -8.3
            });
        }

        var largeSnap = new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 20.0,
            AllQuotes = largeQuotes
        };
        File.WriteAllText(
            Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json"),
            JsonSerializer.Serialize(largeSnap));

        var ninja = new PoeNinjaExchangeService(dir);
        await ninja.RefreshAsync("Conquerors of Wraeclast");

        var cfgPath = Path.Combine(dir, "settings.json");
        var cfg = new AppConfig();
        var vm = new DashboardViewModel(cfg, cfgPath, meta, ninja, _ => { });

        var filteredNotifications = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.FilteredQuotes))
                filteredNotifications++;
        };

        // 1. Before opening Tab 1 (SelectedTabIndex == 0), SyncFromLoadedServices prebuilds rows lazily without binding 1,500 rows
        vm.SyncFromLoadedServices();
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.Empty(vm.FilteredQuotes);
        Assert.Equal(0, filteredNotifications);
        Assert.Equal("1500 курсов", vm.EconomyCountText);

        // 2. Switching to Tab 1 ("Курсы PoE 2") swaps FilteredQuotes atomically in ONE PropertyChanged event (not 1,501 CollectionChanged events!)
        var swOpen = System.Diagnostics.Stopwatch.StartNew();
        vm.SelectedTabIndex = 1;
        swOpen.Stop();

        Assert.Equal(1500, vm.FilteredQuotes.Count);
        Assert.Equal(1, filteredNotifications);
        Assert.Equal("Показано: 1500", vm.EconomyCountText);
        Assert.True(swOpen.ElapsedMilliseconds < 100, $"Tab 1 open took {swOpen.ElapsedMilliseconds}ms (expected < 100ms)");

        // 3. Frozen static brushes & pre-cached strings on NinjaQuoteRowVm
        var posRow = vm.FilteredQuotes[0];
        var negRow = vm.FilteredQuotes[1];
        Assert.True(posRow.TrendBrush.IsFrozen);
        Assert.True(negRow.TrendBrush.IsFrozen);
        Assert.Same(posRow.TrendBrush, vm.FilteredQuotes[2].TrendBrush);
        Assert.Equal("+12,4%".Replace(',', System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator[0]), posRow.Change7dStr);

        // 4. Instant search filtering across 1,500 quotes in < 50ms with single atomic PropertyChanged
        filteredNotifications = 0;
        var swFilter = System.Diagnostics.Stopwatch.StartNew();
        vm.EconomySearchQuery = "Rune";
        swFilter.Stop();

        Assert.Equal(150, vm.FilteredQuotes.Count);
        Assert.Equal(1, filteredNotifications);
        Assert.Equal("Найдено: 150 из 1500", vm.EconomyCountText);
        Assert.True(swFilter.ElapsedMilliseconds < 50, $"Filtering 1500 rows took {swFilter.ElapsedMilliseconds}ms (expected < 50ms)");

        // 5. XAML regression guard: DataGrid, pack://#Inter, NumeralAlignment="Tabular", and ClipToBounds="True" are completely gone
        var root = GetPoe2PriceCheckerRoot();
        var dashXaml = File.ReadAllText(Path.Combine(root, "src", "ExilePulse2.App", "Views", "DashboardWindow.xaml"));
        var overlayXaml = File.ReadAllText(Path.Combine(root, "src", "ExilePulse2.App", "Views", "PriceOverlayWindow.xaml"));
        var stylesXaml = File.ReadAllText(Path.Combine(root, "src", "ExilePulse2.App", "Themes", "AppleSharedStyles.xaml"));

        Assert.DoesNotContain("<DataGrid", dashXaml, StringComparison.Ordinal);
        Assert.Contains("AppleVirtualizedListBox", dashXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("#Inter", stylesXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("NumeralAlignment", dashXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("NumeralAlignment", overlayXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("NumeralAlignment", stylesXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ClipToBounds=\"True\"", dashXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ClipToBounds=\"True\"", overlayXaml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OverlayPosition_DocksAtTopNextToStashOrInventoryLikeExiledExchange2_AndShowsAllModsWithoutInnerScroll()
    {
        // 1. 4K (3840x2160 @ 100% Windows DPI, UiScale = 2.0):
        // PoE 2 Stash/Inventory panel width = 2160 * (986 / 1600) = 1331.1 px; visible card width = 496 * 2.0 = 992 px.
        var screen4K = new Rect(0, 0, 3840, 2160);

        // Stash check (cursor in left half, X = 420): docks at top (Y = 0, visible card Y = 12), flush right of Stash (1331.1 px)
        var stash4K = ExilePulse2.App.Views.OverlayPositionCalculator.ComputeDockedTopPosition(
            viewportDips: screen4K,
            workAreaDips: screen4K,
            cursorDipX: 420,
            uiScale: 2.0);
        Assert.False(stash4K.IsInventorySide);
        Assert.Equal(0.0, stash4K.WindowTopDips, 2);
        Assert.Equal(12.0, stash4K.VisibleCardTopDips, 2);
        Assert.Equal(2160.0 * (986.0 / 1600.0), stash4K.VisibleCardLeftDips, 2);

        // Inventory check (cursor in right half, X = 3500): docks at exact same top Y, flush left of Inventory (3840 - 1331.1 - 992 = 1516.9 px)
        var inv4K = ExilePulse2.App.Views.OverlayPositionCalculator.ComputeDockedTopPosition(
            viewportDips: screen4K,
            workAreaDips: screen4K,
            cursorDipX: 3500,
            uiScale: 2.0);
        Assert.True(inv4K.IsInventorySide);
        Assert.Equal(0.0, inv4K.WindowTopDips, 2);
        Assert.Equal(12.0, inv4K.VisibleCardTopDips, 2);
        Assert.Equal(3840.0 - 2160.0 * (986.0 / 1600.0) - (496.0 * 2.0), inv4K.VisibleCardLeftDips, 2);

        // 2. 1080p (1920x1080, UiScale = 1.0) & narrow window clamping
        var screen1080 = new Rect(0, 0, 1920, 1080);
        var stash1080 = ExilePulse2.App.Views.OverlayPositionCalculator.ComputeDockedTopPosition(screen1080, screen1080, 300, 1.0);
        Assert.Equal(1080.0 * (986.0 / 1600.0), stash1080.VisibleCardLeftDips, 2);
        Assert.Equal(0.0, stash1080.WindowTopDips, 2);

        var narrowWork = new Rect(0, 0, 1024, 768);
        var clampedRight = ExilePulse2.App.Views.OverlayPositionCalculator.ComputeDockedTopPosition(narrowWork, narrowWork, 100, 2.0);
        Assert.True(clampedRight.VisibleCardLeftDips >= 6.0);
        Assert.True(clampedRight.VisibleCardLeftDips + 496.0 * 2.0 <= 1024.0 - 6.0 + 0.01);

        // 3. Modifiers XAML layout & domain badge clarity: ZERO MaxHeight / inner ScrollViewer around VisibleMods
        var root = GetPoe2PriceCheckerRoot();
        var overlayXaml = File.ReadAllText(Path.Combine(root, "src", "ExilePulse2.App", "Views", "PriceOverlayWindow.xaml"));

        Assert.DoesNotContain("MaxHeight=\"215\"", overlayXaml, StringComparison.Ordinal);
        var modsIdx = overlayXaml.IndexOf("ItemsSource=\"{Binding VisibleMods}\"", StringComparison.Ordinal);
        var scrollResultsIdx = overlayXaml.IndexOf("Grid.Row=\"2\"", StringComparison.Ordinal);
        Assert.True(modsIdx > 0 && scrollResultsIdx > modsIdx, "VisibleMods must sit in fixed Row 1 above scrollable Row 2 results");

        // 4. ModFilterItemVm hides redundant 'explicit' domain pill and shows implicit / fractured pills dynamically
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);
        var handler = new MockTradeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"id":"s1","total":0,"result":[]}""", Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig { SmartInitialSearch = false }, meta, ninja, client, _ => { }, () => { });

        const string itemTxt =
            """
            Item Class: Tablets
            Rarity: Rare
            Delirium Tablet
            --------
            Item Level: 80
            --------
            Adds a Mirror of Delirium to a Map 10 uses remaining (implicit)
            --------
            +90 to maximum Life
            """;

        var parsed = Poe2ClipboardParser.Parse(itemTxt, meta);
        await vm.LoadItemAsync(parsed, forcePinned: true);
        Assert.Equal(2, vm.VisibleMods.Count);

        var implicitVm = vm.VisibleMods.First(m => m.DomainLabel == "IMPLICIT");
        var explicitVm = vm.VisibleMods.First(m => m.DomainLabel == "EXPLICIT");
        Assert.True(implicitVm.ShowDomainBadge);
        Assert.False(explicitVm.ShowDomainBadge);

        explicitVm.IsFractured = true;
        Assert.True(explicitVm.ShowDomainBadge);
        Assert.Equal("fractured", explicitVm.DomainLabelLower);
    }

    [Fact]
    public void RitualGridDetector_DetectsAcrossAllResolutionsAndAspectRatios_IgnoresCursor_AndRejects12x12Stash()
    {
        // 1. Verify resolution-independent detection across 1080p (16:9), 1440p (16:9), 4K (3840x2160),
        //    3440x1440 (21:9 Ultrawide), and 5120x1440 (32:9 Super-Ultrawide > 2.4:1 pillarbox)
        var testResolutions = new (int W, int H, double LeftRatioOfActiveW)[]
        {
            (1920, 1080, 0.16),
            (2560, 1440, 0.16),
            (3840, 2160, 0.16),
            (3440, 1440, 0.247),
            (5120, 1440, 0.247)
        };

        foreach (var (w, h, leftRatio) in testResolutions)
        {
            var scale = h / ExilePulse2.App.Services.RitualGridDetector.ReferenceHeight;
            var expectedCell = ExilePulse2.App.Services.RitualGridDetector.ReferenceCellPx * scale;
            var activeW = Math.Min(w, (int)Math.Round(h * ExilePulse2.App.Services.RitualGridDetector.MaxActiveAspectRatio));
            var activeLeft = (w - activeW) / 2;
            var gx = activeLeft + (int)Math.Round(activeW * leftRatio);
            var gy = (int)Math.Round(ExilePulse2.App.Services.RitualGridDetector.ReferenceGridTopKeyboardMouse * scale);

            using var bmp = RenderSyntheticRitualOrStashFrame(w, h, gx, gy, expectedCell, rows: 10, withCandles: true);
            var det = ExilePulse2.App.Services.RitualGridDetector.Detect(bmp);

            Assert.True(det.IsPresent, $"Failed to detect Ritual 12x10 grid at {w}x{h}");
            Assert.InRange(det.GridLeftPx, gx - 3.0, gx + 3.0);
            Assert.InRange(det.GridTopPx, gy - 3.0, gy + 3.0);
            Assert.InRange(det.CellSizePx, expectedCell * 0.97, expectedCell * 1.03);

            // Occupied items seeded: (col 0..1, row 0..1) 2x2 Helmet, (col 2, row 0..3) 1x4 Sceptre, (col 0, row 9) 1x1 Omen
            Assert.True(det.Occupied[0, 0] && det.Occupied[1, 1]);
            Assert.True(det.Occupied[0, 2] && det.Occupied[3, 2]);
            Assert.True(det.Occupied[9, 0]);
            // Empty cell (row 2, col 9) has a bright white cursor arrow drawn on black ground -> must NOT trigger false positive!
            Assert.False(det.Occupied[2, 9], $"White mouse cursor on empty cell triggered false occupancy at {w}x{h}");
            Assert.Equal(9, det.OccupiedCellCount);
        }

        // 2. Reject 12x12 Hideout Stash / Gamble grid (rows continue to 12 with no Ritual candles)
        using (var stashBmp = RenderSyntheticRitualOrStashFrame(2560, 1440, 200, 356, 70.18, rows: 12, withCandles: false))
        {
            var stashDet = ExilePulse2.App.Services.RitualGridDetector.Detect(stashBmp);
            Assert.False(stashDet.IsPresent);
        }

        // 2b. 2K (2560x1440) stress cases that previously broke in 2K:
        //     - All 12/12 columns packed with items + red/orange item in bottom-right cell (col 11, row 9)
        //     - 2K 16:10 (2560x1600) width-clamped UI scale (cell=70.18, top=436)
        //     - 2K Windowed (2560x1377 & 2560x1369) with taskbar & titlebar
        //     - PerMonitorV2 DPI manifest present in app.manifest
        using (var full2k = RenderSyntheticRitualOrStashFrame(2560, 1440, 410, 356, 70.18, rows: 10, withCandles: true))
        {
            using (var gf = System.Drawing.Graphics.FromImage(full2k))
            using (var redSlot = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(128, 18, 22)))
            using (var goldArt = new System.Drawing.Pen(System.Drawing.Color.FromArgb(220, 175, 65), 2f))
            {
                for (var c = 0; c < 12; c++)
                {
                    for (var r = 0; r < 10; r++)
                    {
                        var sx = (int)Math.Round(410 + c * 70.18 + 1);
                        var sy = (int)Math.Round(356 + r * 70.18 + 1);
                        gf.FillRectangle(redSlot, sx, sy, 68, 68);
                        gf.DrawEllipse(goldArt, sx + 16, sy + 16, 36, 36);
                    }
                }
            }

            var detFull2k = ExilePulse2.App.Services.RitualGridDetector.Detect(full2k);
            Assert.True(detFull2k.IsPresent, "2K 2560x1440 with 12/12 full columns & red bottom-right slot must detect!");
            Assert.InRange(detFull2k.GridLeftPx, 407, 413);
            Assert.InRange(detFull2k.GridTopPx, 353, 359);
            Assert.Equal(120, detFull2k.OccupiedCellCount);
        }

        using (var laptop2k16x10 = RenderSyntheticRitualOrStashFrame(2560, 1600, 410, 436, 70.18, rows: 10, withCandles: true))
        {
            var det16x10 = ExilePulse2.App.Services.RitualGridDetector.Detect(laptop2k16x10);
            Assert.True(det16x10.IsPresent, "2K 16:10 (2560x1600) width-clamped UI scale must detect!");
            Assert.InRange(det16x10.GridLeftPx, 407, 413);
            Assert.InRange(det16x10.GridTopPx, 433, 439);
        }

        using (var win2k = RenderSyntheticRitualOrStashFrame(2560, 1377, 392, 340, 67.11, rows: 10, withCandles: true))
        {
            var detWin2k = ExilePulse2.App.Services.RitualGridDetector.Detect(win2k);
            Assert.True(detWin2k.IsPresent, "Windowed 2K (2560x1377) must detect!");
            Assert.InRange(detWin2k.GridLeftPx, 389, 395);
            Assert.InRange(detWin2k.GridTopPx, 337, 343);
        }

        var manifestXml = File.ReadAllText(Path.Combine(GetPoe2PriceCheckerRoot(), "src", "ExilePulse2.App", "app.manifest"));
        Assert.Contains("PerMonitorV2", manifestXml, StringComparison.Ordinal);

        // 2c. Regression: Column 0 completely packed with Deferred 1x1 items (ornate gold inner border 5..7px inside Col 0)
        //     + wooden outer frame edge 1 cell to the right of Col 11 (x = 410 + 13 * 70.18 = 1322) MUST NOT shift GridLeftPx +1 col to 480!
        using (var deferredCol0 = RenderSyntheticRitualOrStashFrame(2560, 1440, 410, 356, 70.18, rows: 10, withCandles: true))
        {
            using (var gd = System.Drawing.Graphics.FromImage(deferredCol0))
            using (var bronzeDeferGround = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(46, 35, 14)))
            using (var goldDeferFrame = new System.Drawing.Pen(System.Drawing.Color.FromArgb(235, 185, 65), 3f))
            using (var woodRightOuter = new System.Drawing.Pen(System.Drawing.Color.FromArgb(95, 72, 48), 2f))
            {
                for (var r = 0; r < 10; r++)
                {
                    var sy = (int)Math.Round(356 + r * 70.18);
                    gd.FillRectangle(bronzeDeferGround, 410 + 4, sy + 4, 62, 62);
                    gd.DrawRectangle(goldDeferFrame, 410 + 5, sy + 5, 60, 60);
                }
                // Straight vertical wooden outer frame right at +13*cell (x=1322) that previously lured x0 from 410 -> 480!
                gd.DrawLine(woodRightOuter, 1322, 300, 1322, 1120);
            }

            var detDef = ExilePulse2.App.Services.RitualGridDetector.Detect(deferredCol0);
            Assert.True(detDef.IsPresent);
            Assert.InRange(detDef.GridLeftPx, 407, 413);
            Assert.True(detDef.Occupied[1, 0] && detDef.Occupied[5, 0], "Deferred items in Column 0 must be marked occupied!");
            Assert.False(detDef.Occupied[5, 11], "Empty Column 11 must not absorb the outer wooden frame!");
        }

        // 2d. Regression: Flush-left bright parchment panel (Expedition "Runeshape Combinations" with periodic rune boxes)
        //     MUST NEVER trigger a Ritual false positive or block Expedition WinRT OCR!
        using (var expParchment = new System.Drawing.Bitmap(2560, 1440, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            using (var ge = System.Drawing.Graphics.FromImage(expParchment))
            using (var parchment = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(158, 146, 122)))
            using (var runeBoxPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(85, 75, 60), 2f))
            {
                ge.Clear(System.Drawing.Color.FromArgb(18, 20, 18));
                ge.FillRectangle(parchment, 20, 120, 960, 1080);
                for (var r = 0; r < 11; r++)
                    for (var c = 0; c < 12; c++)
                        ge.DrawRectangle(runeBoxPen, 34 + c * 73, 380 + r * 73, 70, 68);
            }

            var detExp = ExilePulse2.App.Services.RitualGridDetector.Detect(expParchment);
            Assert.False(detExp.IsPresent, "Expedition Runeshape parchment panel must never false-positive as Ritual Favours!");
        }

        // 2e. Regression: 12x12 Hideout Stash Tab EVEN WITH warm hideout torchlight/gold trim at bottom corners AND 24x24 Quad Stash Tab
        //     MUST NEVER trigger Ritual detection, and OCR header evaluator must reject STASH/ТАЙНИК and require FAVOURS/TRIBUTE!
        using (var stashWithTorches = RenderSyntheticRitualOrStashFrame(2560, 1440, 410, 356, 70.18, rows: 12, withCandles: true))
        {
            Assert.False(ExilePulse2.App.Services.RitualGridDetector.Detect(stashWithTorches).IsPresent, "12x12 Stash with warm hideout lighting must be rejected!");
        }

        using (var quadStash = RenderSyntheticRitualOrStashFrame(2560, 1440, 410, 356, 35.09, rows: 24, withCandles: true))
        {
            using (var gq = System.Drawing.Graphics.FromImage(quadStash))
            using (var quadPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(52, 50, 48), 1f))
            {
                var qw = (int)Math.Round(24 * 35.09);
                var qh = (int)Math.Round(24 * 35.09);
                for (var c = 13; c <= 24; c++)
                {
                    var lx = (int)Math.Round(410 + c * 35.09);
                    gq.DrawLine(quadPen, lx, 356, lx, 356 + qh);
                }
                for (var r = 0; r <= 24; r++)
                {
                    var ly = (int)Math.Round(356 + r * 35.09);
                    gq.DrawLine(quadPen, 410, ly, 410 + qw, ly);
                }
            }
            Assert.False(ExilePulse2.App.Services.RitualGridDetector.Detect(quadStash).IsPresent, "24x24 Quad Stash Tab must never be mistaken for 12x10 Ritual!");
        }

        Assert.Equal(true, ExilePulse2.App.Services.ScreenRuneshapeOcrService.EvaluateRitualHeaderLines(["FAVOURS", "5 309 TRIBUTE"]));
        Assert.Equal(true, ExilePulse2.App.Services.ScreenRuneshapeOcrService.EvaluateRitualHeaderLines(["ПОДНОШЕНИЯ", "5 119 дани"]));
        Assert.Equal(false, ExilePulse2.App.Services.ScreenRuneshapeOcrService.EvaluateRitualHeaderLines(["STASH", "Currency Tab"]));
        Assert.Equal(false, ExilePulse2.App.Services.ScreenRuneshapeOcrService.EvaluateRitualHeaderLines(["ТАЙНИК"]));
        Assert.Null(ExilePulse2.App.Services.ScreenRuneshapeOcrService.EvaluateRitualHeaderLines(["Quad Tab 1", "Dump 30"]));

        // 3. Verify PoE 2 item class footprints (1x1 Omen, 2x1 Belt, 1x2 Flask/Tablet, 2x2 Helmet, 2x3 Body Armour, 1x3..2x4 Sceptre)
        var omenFp = ExilePulse2.App.Services.RitualGridDetector.GetItemFootprintBounds(new ParsedPoe2Item { Rarity = Poe2ItemRarity.Currency, ItemClassRaw = "Omen" });
        Assert.True(omenFp.IsFixed && omenFp.MinCols == 1 && omenFp.MinRows == 1);

        var beltFp = ExilePulse2.App.Services.RitualGridDetector.GetItemFootprintBounds(new ParsedPoe2Item { Rarity = Poe2ItemRarity.Unique, ItemClassRaw = "Belts" });
        Assert.True(beltFp.IsFixed && beltFp.MinCols == 2 && beltFp.MinRows == 1);

        var chestFp = ExilePulse2.App.Services.RitualGridDetector.GetItemFootprintBounds(new ParsedPoe2Item { Rarity = Poe2ItemRarity.Unique, ItemClassRaw = "Body Armours" });
        Assert.True(chestFp.IsFixed && chestFp.MinCols == 2 && chestFp.MinRows == 3);

        var sceptreFp = ExilePulse2.App.Services.RitualGridDetector.GetItemFootprintBounds(new ParsedPoe2Item { Rarity = Poe2ItemRarity.Unique, ItemClassRaw = "Sceptres" });
        Assert.False(sceptreFp.IsFixed);
        Assert.Equal((1, 3, 2, 4), (sceptreFp.MinCols, sceptreFp.MinRows, sceptreFp.MaxCols, sceptreFp.MaxRows));
    }

    private static System.Drawing.Bitmap RenderSyntheticRitualOrStashFrame(
        int width,
        int height,
        int gridX,
        int gridY,
        double cellPx,
        int rows,
        bool withCandles)
    {
        var bmp = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.Clear(System.Drawing.Color.FromArgb(14, 15, 18));

        // Fill dark grid interior
        var gw = (int)Math.Round(12 * cellPx);
        var gh = (int)Math.Round(rows * cellPx);
        using (var gridBg = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(8, 8, 10)))
            g.FillRectangle(gridBg, gridX, gridY, gw, gh);

        // Seed navy-blue occupied item slots: 2x2 at (0,0), 1x4 at (2,0), 1x1 at (0,9)
        using (var navy = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(16, 22, 56)))
        {
            void FillSlot(int c, int r, int cw, int rh) =>
                g.FillRectangle(
                    navy,
                    (int)Math.Round(gridX + c * cellPx + 2),
                    (int)Math.Round(gridY + r * cellPx + 2),
                    (int)Math.Round(cw * cellPx - 3),
                    (int)Math.Round(rh * cellPx - 3));

            FillSlot(0, 0, 2, 2);
            FillSlot(2, 0, 1, 4);
            FillSlot(0, 9, 1, 1);
        }

        // Draw crisp periodic 12-col x N-row cell borders
        using (var borderPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(52, 50, 48), 1f))
        {
            for (var c = 0; c <= 12; c++)
            {
                var lx = (int)Math.Round(gridX + c * cellPx);
                g.DrawLine(borderPen, lx, gridY, lx, gridY + gh);
            }
            for (var r = 0; r <= rows; r++)
            {
                var ly = (int)Math.Round(gridY + r * cellPx);
                g.DrawLine(borderPen, gridX, ly, gridX + gw, ly);
            }
        }

        // Draw a small white mouse cursor triangle on empty cell (col 9, row 2) (~3% area)
        using (var white = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(240, 240, 240)))
        {
            var cx = (int)Math.Round(gridX + 9.35 * cellPx);
            var cy = (int)Math.Round(gridY + 2.35 * cellPx);
            var sz = Math.Max(3, (int)Math.Round(cellPx * 0.14));
            g.FillRectangle(white, cx, cy, sz, sz);
        }

        // Draw warm Ritual candles at bottom-left and bottom-right below row 9
        if (withCandles)
        {
            using var flame = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(235, 145, 35));
            var cSize = Math.Max(6, (int)Math.Round(cellPx * 0.45));
            var cy = (int)Math.Round(gridY + 9.75 * cellPx);
            g.FillRectangle(flame, Math.Max(0, gridX - cSize / 2), Math.Min(height - cSize, cy), cSize, cSize);
            g.FillRectangle(flame, Math.Min(width - cSize, gridX + gw - cSize / 2), Math.Min(height - cSize, cy), cSize, cSize);
        }

        return bmp;
    }

    [Fact]
    public async Task UniqueDatabasePricing_ParsesAggregatedOverview_PricesUniquesInZeroTradeCalls_AndEliminatesTradeFromRitual()
    {
        // 1. Verify RitualScannerService has ZERO dependency on Poe2TradeApiClient (100% local DB)
        var ritualFields = typeof(ExilePulse2.App.Services.RitualScannerService)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.DoesNotContain(ritualFields, f => f.FieldType == typeof(Poe2TradeApiClient));

        // 2. Verify ParseAggregatedOverviewJson parses Uniques (with BaseType variants), Ultimatum->SoulCores, Ritual Omens, and PrecursorTablets
        const string sampleOverviewJson =
            """
            {
              "core": { "rates": { "exalted": 340.0, "chaos": 24.0 }, "primary": "divine", "secondary": "chaos" },
              "itemOverviews": [
                {
                  "type": "Currency",
                  "lines": [
                    { "name": "Exalted Orb", "id": "exalted", "detailsId": "exalted-orb", "primaryValue": 0.00294, "volumePrimaryValue": 12000 }
                  ]
                },
                {
                  "type": "Ritual",
                  "lines": [
                    { "name": "Omen of Light", "id": "omen-of-light", "detailsId": "omen-of-light", "primaryValue": 14.0, "volumePrimaryValue": 400 }
                  ]
                },
                {
                  "type": "Ultimatum",
                  "lines": [
                    { "name": "Soul Core of Azcapa", "id": "soul-core-of-azcapa", "detailsId": "soul-core-of-azcapa", "primaryValue": 0.5, "volumePrimaryValue": 90 }
                  ]
                },
                {
                  "type": "UniqueAccessories",
                  "lines": [
                    { "name": "Headhunter", "variant": "Heavy Belt", "detailsId": "headhunter-heavy-belt", "primaryValue": 279.0, "sparkline": { "totalChange": -5.0, "data": [0, -5] } }
                  ]
                },
                {
                  "type": "UniqueWeapons",
                  "lines": [
                    { "name": "Twisted Empyrean", "variant": "Aberrant Sledge", "detailsId": "twisted-empyrean-aberrant-sledge", "primaryValue": 5.0 },
                    { "name": "Twisted Empyrean", "variant": "Runemastered Aberrant Sledge", "detailsId": "twisted-empyrean-runemastered", "primaryValue": 3.0 }
                  ]
                },
                {
                  "type": "UniqueArmours",
                  "lines": [
                    { "name": "Deidbell", "variant": "Elite Greathelm", "detailsId": "deidbell-elite-greathelm", "primaryValue": 0.0 }
                  ]
                },
                {
                  "type": "PrecursorTablets",
                  "lines": [
                    { "name": "Overseer Tablet", "variant": "Normal", "detailsId": "overseer-tablet-normal", "primaryValue": 0.25 }
                  ]
                }
              ]
            }
            """;

        var dir = NewTempDir();
        var (meta, _) = CreateSeededServices(dir);
        var parsedSnap = PoeNinjaExchangeService.ParseAggregatedOverviewJson(sampleOverviewJson, "Conquerors of Wraeclast");
        Assert.NotNull(parsedSnap);
        Assert.Equal(340.0, parsedSnap!.ExaltedPerDivine);
        Assert.Contains(parsedSnap.AllQuotes, q => q.Category == "SoulCores" && q.Name == "Soul Core of Azcapa");

        File.WriteAllText(
            Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json"),
            JsonSerializer.Serialize(parsedSnap));
        var ninja = new PoeNinjaExchangeService(dir);
        await ninja.RefreshAsync("Conquerors of Wraeclast");

        // Exact base variant matching on UniqueWeapons
        var regularSledge = new ParsedPoe2Item { Rarity = Poe2ItemRarity.Unique, Name = "Twisted Empyrean", BaseType = "Aberrant Sledge" };
        var runemasteredSledge = new ParsedPoe2Item { Rarity = Poe2ItemRarity.Unique, Name = "Twisted Empyrean", BaseType = "Runemastered Aberrant Sledge" };
        Assert.True(ninja.TryGetInstantQuote(regularSledge, out var regQuote) && Math.Abs(regQuote.DivineValue - 5.0) < 0.01);
        Assert.True(ninja.TryGetInstantQuote(runemasteredSledge, out var rmQuote) && Math.Abs(rmQuote.DivineValue - 3.0) < 0.01);

        // Cheap 0-div Unique still matches in DB (< 1 ex) without needing Trade2
        var deidbell = new ParsedPoe2Item { Rarity = Poe2ItemRarity.Unique, Name = "Deidbell", BaseType = "Elite Greathelm" };
        Assert.True(ninja.TryGetInstantQuote(deidbell, out var deidQuote) && deidQuote.DivineValue == 0.0);

        // Unidentified Unique fallback by BaseType
        var unidHh = new ParsedPoe2Item { Rarity = Poe2ItemRarity.Unique, Identified = false, BaseType = "Heavy Belt" };
        Assert.True(ninja.TryGetInstantQuote(unidHh, out var unidQuote) && Math.Abs(unidQuote.DivineValue - 279.0) < 0.01);

        // 3. Quick Ctrl+D (forcePinned: false) on Headhunter uses 100% local DB -> ZERO GGG Trade2 API calls!
        var tradeCalls = 0;
        var handler = new MockTradeHttpHandler(_ =>
        {
            Interlocked.Increment(ref tradeCalls);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"u1","total":1,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig { SmartInitialSearch = true, LockedInitialSearch = true }, meta, ninja, client, _ => { }, () => { });

        const string hhTxt =
            """
            Item Class: Belts
            Rarity: Unique
            Headhunter
            Heavy Belt
            --------
            Item Level: 82
            --------
            +60 to maximum Life
            """;
        var parsedHh = Poe2ClipboardParser.Parse(hhTxt, meta);

        await vm.LoadItemAsync(parsedHh, forcePinned: false);
        Assert.True(vm.HasNinjaQuote);
        Assert.Equal("279", vm.NinjaQuickAmount);
        Assert.Equal(0, tradeCalls); // Zero Trade2 calls on quick Ctrl+D!

        // Ctrl+Alt+D (forcePinned: true) still queries live Trade2 listings on demand
        await vm.LoadItemAsync(parsedHh, forcePinned: true);
        Assert.Equal(1, tradeCalls);
    }

    [Fact]
    public async Task WeaponDps_MatchesGggTrade2GroundTruth_HandlesThousandsSeparators_Q20_CultistChaos_AndPurePdpsChip()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        // 1. High-end 1,000+ max-hit weapon with comma thousands separator ("414-1,043") and +29% Exceptional quality
        //    (Previously "414-1,043" broke on comma and gave 429.5 DPS instead of 1508.0 DPS!)
        const string dragonCrossbow =
            """
            Item Class: Crossbows
            Rarity: Rare
            Dragon Core
            Siege Crossbow
            --------
            Quality: +29% (augmented)
            Physical Damage: 414-1,043 (augmented)
            Critical Hit Chance: 5.00%
            Attacks per Second: 2.07 (augmented)
            Reload Time: 0.60 (augmented)
            --------
            Sockets: S S
            --------
            Item Level: 82
            --------
            36% increased Physical Damage (rune)
            --------
            173% increased Physical Damage
            Adds 54 to 94 Physical Damage
            25% increased Attack Speed
            +7 to Level of all Projectile Skills
            """;

        var cb = Poe2ClipboardParser.Parse(dragonCrossbow, meta);
        Assert.False(cb.Metrics.IsQualityNormalizedTo20);
        Assert.Equal(1508.0, cb.Metrics.PhysicalDps, 1);
        Assert.Equal(1508.0, cb.Metrics.TotalDps, 1);

        // Russian space thousands separator ("414-1 043") + comma decimal APS ("2,07") + 1,120 ES armour
        const string ruCrossbow =
            """
            Класс предмета: Арбалеты
            Редкость: Редкий
            Ядро Дракона
            Осадный арбалет
            --------
            Качество: +29% (улучшено)
            Физический урон: 414-1 043 (улучшено)
            Атак в секунду: 2,07 (улучшено)
            --------
            Уровень предмета: 82
            """;
        var ruCb = Poe2ClipboardParser.Parse(ruCrossbow, meta);
        Assert.Equal(1508.0, ruCb.Metrics.TotalDps, 1);

        // 2. GGG Trade2 & Exiled Exchange 2 @20% Quality normalization on uncorrupted <20% Q drops:
        //    - Tawhoan Greatclub: Q=+3%, Phys 299-407 (avg 353), APS 1.10
        //      EE2 exact: 353 * (1.20 / 1.03) * 1.10 = 452.39 (within 0.26 DPS of GGG server's pre-rounded 452.65)
        const string greatclubQ3 =
            """
            Item Class: Two Hand Maces
            Rarity: Rare
            Dread Batter
            Tawhoan Greatclub
            --------
            Quality: +3% (augmented)
            Physical Damage: 299-407 (augmented)
            Critical Hit Chance: 5.00%
            Attacks per Second: 1.10
            --------
            Item Level: 80
            """;
        var gc = Poe2ClipboardParser.Parse(greatclubQ3, meta);
        Assert.True(gc.Metrics.IsQualityNormalizedTo20);
        Assert.Equal(452.39, gc.Metrics.PhysicalDps, 2);
        Assert.Equal(452.39, gc.Metrics.TotalDps, 2);
        Assert.True(Math.Abs(gc.Metrics.PhysicalDps - 452.65) < 0.35);
        Assert.Equal(388.3, gc.Metrics.RawPhysicalDps, 1);

        //    - Corrupted / Twice Corrupted same weapon MUST NOT normalize to @20% Q!
        var gcCorrupted = Poe2ClipboardParser.Parse(greatclubQ3 + "\n--------\nTwice Corrupted", meta);
        Assert.True(gcCorrupted.Corrupted);
        Assert.False(gcCorrupted.Metrics.IsQualityNormalizedTo20);
        Assert.Equal(388.3, gcCorrupted.Metrics.PhysicalDps, 1);

        //    - Giant Maul: Q=+2%, Phys 265-405 (avg 335), Fire 3-7 (avg 5), APS 1.20
        //      EE2 exact: pdps = 335 * (1.20 / 1.02) * 1.20 = 472.94 (GGG server 472.8), edps = 6.0, dps = 478.94 (GGG server 478.8)
        const string giantMaulQ2 =
            """
            Item Class: Two Hand Maces
            Rarity: Rare
            Dire Blunt
            Giant Maul
            --------
            Quality: +2% (augmented)
            Physical Damage: 265-405 (augmented)
            Fire Damage: 3-7 (augmented)
            Attacks per Second: 1.20 (augmented)
            --------
            Item Level: 81
            """;
        var gm = Poe2ClipboardParser.Parse(giantMaulQ2, meta);
        Assert.Equal(472.94, gm.Metrics.PhysicalDps, 2);
        Assert.Equal(6.0, gm.Metrics.ElementalDps, 2);
        Assert.Equal(478.94, gm.Metrics.TotalDps, 2);
        Assert.True(Math.Abs(gm.Metrics.PhysicalDps - 472.8) < 0.25);

        // 3. Cultist Bow with Chaos Damage -> GGG extended: pdps=142.2, edps=110.4, dps=268.2
        const string cultistBow =
            """
            Item Class: Bows
            Rarity: Rare
            Viper Arc
            Cultist Bow
            --------
            Quality: +20% (augmented)
            Physical Damage: 87-150 (augmented)
            Lightning Damage: 7-177 (augmented)
            Chaos Damage: 7-19
            Attacks per Second: 1.20 (augmented)
            --------
            Item Level: 80
            """;
        var cult = Poe2ClipboardParser.Parse(cultistBow, meta);
        Assert.Equal(142.2, cult.Metrics.PhysicalDps, 2);
        Assert.Equal(110.4, cult.Metrics.ElementalDps, 2);
        Assert.Equal(15.6, cult.Metrics.ChaosDps, 2);
        Assert.Equal(268.2, cult.Metrics.TotalDps, 2);

        // 4. OverlayViewModel auto-enables PdpsChip (and disables Total DpsChip) on pure/mostly Physical weapons
        //    so cheap tri-ele weapons don't pollute pure-physical price checks, AND leaves local Attack Speed unchecked!
        var lastReqBody = string.Empty;
        var handler = new MockTradeHttpHandler(req =>
        {
            if (req.RequestUri!.ToString().Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
                lastReqBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"w1","total":0,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig { SmartInitialSearch = true, DefaultMinRollRatio = 0.90 }, meta, ninja, client, _ => { }, () => { });

        await vm.LoadItemAsync(cb, forcePinned: true);
        Assert.True(vm.PdpsChip.IsActive);
        Assert.False(vm.DpsChip.IsActive);
        Assert.Contains("\"pdps\":", lastReqBody, StringComparison.Ordinal);
        Assert.DoesNotContain("\"dps\":", lastReqBody, StringComparison.Ordinal);
        Assert.All(cb.Mods.Where(m => m.Skeleton.Contains("attack speed")), m => Assert.False(m.IsChecked));

        // 5. Clicking RollExactCommand (100%) updates PdpsChip / DpsChip min filter values too (not just explicit mods!)
        vm.RollExactCommand.Execute(null);
        Assert.Equal(1508.0, vm.PdpsChip.MinDouble);
        vm.CancelPendingWork();
    }

    [Fact]
    public async Task OverlayVm_UncorruptedOverSocketedEquipment_AutoActivatesRuneSocketsAndNotCorrupted_AndAllowsManual2To3SocketCheck()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);

        var lastReqBody = string.Empty;
        var handler = new MockTradeHttpHandler(req =>
        {
            if (req.RequestUri!.ToString().Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
                lastReqBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"sock1","total":0,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig { SmartInitialSearch = true, LockedInitialSearch = true }, meta, ninja, client, _ => { }, () => { });

        // 1. Uncorrupted 2-socket Helmet (normalMax = 1 -> over-socketed!)
        const string helmet2Sock =
            """
            Item Class: Helmets
            Rarity: Normal
            Exceptional Archon Crown
            --------
            Energy Shield: 138
            --------
            Sockets: S S
            --------
            Item Level: 82
            """;
        var helm = Poe2ClipboardParser.Parse(helmet2Sock, meta);
        Assert.Equal(2, helm.Metrics.AugmentSockets);
        await vm.LoadItemAsync(helm, forcePinned: true);

        Assert.True(vm.SocketsChip.IsVisible);
        Assert.True(vm.SocketsChip.IsActive);
        Assert.Equal(2, vm.SocketsChip.MinInt);
        Assert.Equal("Not Corrupted", vm.CorruptedStateLabel);
        Assert.True(vm.IsCorruptedPillActive);

        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            var filters = doc.RootElement.GetProperty("query").GetProperty("filters");
            Assert.Equal(2, filters.GetProperty("equipment_filters").GetProperty("filters").GetProperty("rune_sockets").GetProperty("min").GetInt32());
            Assert.Equal("false", filters.GetProperty("misc_filters").GetProperty("filters").GetProperty("corrupted").GetProperty("option").GetString());
            Assert.Equal(82, filters.GetProperty("type_filters").GetProperty("filters").GetProperty("ilvl").GetProperty("min").GetInt32());
        }

        // 2. Uncorrupted 3-socket Body Armour (normalMax = 2 -> over-socketed!)
        const string chest3Sock =
            """
            Item Class: Body Armours
            Rarity: Rare
            Soul Shroud
            Assassin Garb
            --------
            Evasion Rating: 910 (augmented)
            --------
            Sockets: S S S
            --------
            Item Level: 82
            """;
        var chest = Poe2ClipboardParser.Parse(chest3Sock, meta);
        Assert.Equal(3, chest.Metrics.AugmentSockets);
        await vm.LoadItemAsync(chest, forcePinned: true);

        Assert.True(vm.SocketsChip.IsVisible);
        Assert.True(vm.SocketsChip.IsActive);
        Assert.Equal(3, vm.SocketsChip.MinInt);
        Assert.Equal("Not Corrupted", vm.CorruptedStateLabel);

        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            var filters = doc.RootElement.GetProperty("query").GetProperty("filters");
            Assert.Equal(3, filters.GetProperty("equipment_filters").GetProperty("filters").GetProperty("rune_sockets").GetProperty("min").GetInt32());
            Assert.Equal("false", filters.GetProperty("misc_filters").GetProperty("filters").GetProperty("corrupted").GetProperty("option").GetString());
        }

        // 3. Standard 0-socket Bow -> SocketsChip is visible (pre-filled to 3, inactive), and manually entering "2" or "3" activates rune_sockets + Not Corrupted!
        const string bow0Sock =
            """
            Item Class: Bows
            Rarity: Rare
            Storm Horn
            Gemini Bow
            --------
            Physical Damage: 120-220 (augmented)
            Attacks per Second: 1.25 (augmented)
            --------
            Item Level: 82
            """;
        var bow = Poe2ClipboardParser.Parse(bow0Sock, meta);
        await vm.LoadItemAsync(bow, forcePinned: true);
        Assert.True(vm.SocketsChip.IsVisible);
        Assert.False(vm.SocketsChip.IsActive);
        Assert.Equal(3, vm.SocketsChip.MinInt);
        Assert.Equal("Not Corrupted", vm.CorruptedStateLabel);

        vm.SocketsChip.ToggleActiveCommand.Execute(null);
        Assert.True(vm.SocketsChip.IsActive);
        await vm.FlushPendingSearchAsync();

        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            var filters = doc.RootElement.GetProperty("query").GetProperty("filters");
            Assert.Equal(3, filters.GetProperty("equipment_filters").GetProperty("filters").GetProperty("rune_sockets").GetProperty("min").GetInt32());
            Assert.Equal("false", filters.GetProperty("misc_filters").GetProperty("filters").GetProperty("corrupted").GetProperty("option").GetString());
        }

        vm.SocketsChip.IsActive = false;
        vm.SocketsChip.MinText = "2";
        Assert.True(vm.SocketsChip.IsActive);
        await vm.FlushPendingSearchAsync();

        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            var filters = doc.RootElement.GetProperty("query").GetProperty("filters");
            Assert.Equal(2, filters.GetProperty("equipment_filters").GetProperty("filters").GetProperty("rune_sockets").GetProperty("min").GetInt32());
            Assert.Equal("false", filters.GetProperty("misc_filters").GetProperty("filters").GetProperty("corrupted").GetProperty("option").GetString());
        }
    }

    [Fact]
    public async Task TasalianFocus_AndDuplicateStatDisambiguation_ResolvesFocusStaffWand_SuppressesLocalArmourStats_AndEmitsCountGroupForTiedMultiIds()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "items_en.json"),
            """
            {"result":[
              {"id":"armour","label":"Armour","entries":[
                {"type":"Tasalian Focus"},
                {"type":"Amber Amulet"}
              ]},
              {"id":"weapon","label":"Weapons","entries":[
                {"type":"Voltaic Staff"},
                {"type":"Attuned Wand"},
                {"type":"Omen Sceptre"}
              ]},
              {"id":"map","label":"Maps","entries":[
                {"type":"Overseer Tablet"},
                {"type":"Delirium Tablet"}
              ]}
            ]}
            """);
        File.WriteAllText(Path.Combine(dir, "stats_en.json"),
            """
            {"result":[
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_2886964002","text":"#% more Spell Damage","type":"explicit"},
                {"id":"explicit.stat_586295982","text":"#% more Spell Damage","type":"explicit"},
                {"id":"explicit.stat_3217704906","text":"#% more Spell Damage","type":"explicit"},
                {"id":"explicit.stat_4015621042","text":"#% increased Energy Shield (Local)","type":"explicit"},
                {"id":"explicit.stat_4052037485","text":"# to maximum Energy Shield (Local)","type":"explicit"},
                {"id":"explicit.stat_3489782002","text":"# to maximum Energy Shield","type":"explicit"},
                {"id":"explicit.stat_3372524247","text":"#% to Fire Resistance","type":"explicit"},
                {"id":"explicit.stat_1671376347","text":"#% to Lightning Resistance","type":"explicit"},
                {"id":"explicit.stat_4220027924","text":"#% to Cold Resistance","type":"explicit"},
                {"id":"explicit.stat_2897413282","text":"# to all Attributes","type":"explicit"},
                {"id":"explicit.stat_1379411836","text":"# to all Attributes","type":"explicit"},
                {"id":"explicit.stat_3984865854","text":"#% increased Spirit","type":"explicit"},
                {"id":"explicit.stat_1416406066","text":"#% increased Spirit","type":"explicit"},
                {"id":"explicit.stat_2704225257","text":"# to Spirit","type":"explicit"},
                {"id":"explicit.stat_3981240776","text":"# to Spirit","type":"explicit"},
                {"id":"explicit.stat_3042527515","text":"Map contains an additional Shrine","type":"explicit"},
                {"id":"explicit.stat_1468737867","text":"Map contains an additional Shrine","type":"explicit"},
                {"id":"explicit.stat_3336230913","text":"# to maximum Runic Ward","type":"explicit"},
                {"id":"explicit.stat_774059442","text":"# to maximum Runic Ward","type":"explicit"}
              ]},
              {"id":"fractured","label":"Fractured","entries":[
                {"id":"fractured.stat_2886964002","text":"#% more Spell Damage","type":"fractured"},
                {"id":"fractured.stat_586295982","text":"#% more Spell Damage","type":"fractured"},
                {"id":"fractured.stat_3217704906","text":"#% more Spell Damage","type":"fractured"}
              ]},
              {"id":"rune","label":"Rune","entries":[
                {"id":"rune.stat_2704225257","text":"# to Spirit","type":"rune"},
                {"id":"rune.stat_3981240776","text":"# to Spirit","type":"rune"}
              ]},
              {"id":"desecrated","label":"Desecrated","entries":[
                {"id":"desecrated.stat_4015621042","text":"#% increased Energy Shield (Local)","type":"desecrated"}
              ]},
              {"id":"pseudo","label":"Pseudo","entries":[
                {"id":"pseudo.pseudo_total_elemental_resistance","text":"+#% total Elemental Resistance","type":"pseudo"}
              ]}
            ]}
            """);

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();
        var ninja = new PoeNinjaExchangeService(dir);

        var lastReqBody = string.Empty;
        var handler = new MockTradeHttpHandler(req =>
        {
            if (req.RequestUri!.ToString().Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
                lastReqBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"focus1","total":145,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig { SmartInitialSearch = true, DefaultMinRollRatio = 0.85 }, meta, ninja, client, _ => { }, () => { });

        // 1. User's exact Gale Charm Tasalian Focus
        const string focusTxt =
            """
            Item Class: Foci
            Rarity: Rare
            Gale Charm
            Tasalian Focus
            --------
            Energy Shield: 282 (augmented)
            --------
            Requires: Level 80, 106 (augmented) Int
            --------
            Item Level: 82
            --------
            { Prefix Modifier "Occultist's" (Tier: 1) }
            20(20-21)% more Spell Damage
            { Desecrated Prefix Modifier "Fearless" (Tier: 4) — Energy Shield }
            66(56-67)% increased Energy Shield
            { Prefix Modifier "Scintillating" (Tier: 2) — Energy Shield }
            +79(74-80) to maximum Energy Shield
            { Suffix Modifier "of the Volcano" (Tier: 3) — Elemental, Fire, Resistance }
            +31(31-35)% to Fire Resistance
            { Suffix Modifier "of the Lightning" (Tier: 2) — Elemental, Lightning, Resistance }
            +38(36-40)% to Lightning Resistance
            { Suffix Modifier "of the Polar Bear" (Tier: 3) — Elemental, Cold, Resistance }
            +32(31-35)% to Cold Resistance
            """;

        var focus = Poe2ClipboardParser.Parse(focusTxt, meta, 0.85);
        Assert.Equal("armour.focus", focus.TradeCategory);
        Assert.Equal(338, focus.Metrics.EnergyShield);

        var moreSpell = focus.Mods.Single(m => m.Skeleton == "#% more spell damage");
        Assert.Equal("explicit.stat_3217704906", moreSpell.MatchedStat?.Id);
        Assert.Single(moreSpell.CandidateStats);
        Assert.True(moreSpell.IsChecked);
        Assert.True(moreSpell.IsSmartPriority);
        Assert.Equal(17.0, moreSpell.FilterMin);

        // Toggle [F] on Focus #% more Spell Damage -> fractured.stat_3217704906
        Assert.True(moreSpell.CanToggleFractured);
        Assert.True(moreSpell.ToggleFractured(true));
        Assert.Equal("fractured.stat_3217704906", moreSpell.MatchedStat?.Id);
        Assert.True(moreSpell.ToggleFractured(false));
        Assert.Equal("explicit.stat_3217704906", moreSpell.MatchedStat?.Id);

        // Local ES mods MUST NOT be auto-checked alongside EsChip (ARMOUR_STATS parity)
        var esPct = focus.Mods.Single(m => m.MatchedStat?.Id == "explicit.stat_4015621042");
        var esFlat = focus.Mods.Single(m => m.MatchedStat?.Id == "explicit.stat_4052037485");
        Assert.False(esPct.IsChecked);
        Assert.False(esPct.IsSmartPriority);
        Assert.False(esFlat.IsChecked);
        Assert.False(esFlat.IsSmartPriority);

        // Pseudo total elemental resistance is checked (101 * 0.85 = 85); individual resistances are unchecked
        var pseudoEle = focus.Mods.Single(m => m.MatchedStat?.Id == "pseudo.pseudo_total_elemental_resistance");
        Assert.True(pseudoEle.IsChecked);
        Assert.Equal(85.0, pseudoEle.FilterMin);
        Assert.All(focus.Mods.Where(m => !m.IsSynthesizedPseudo && m.Skeleton.Contains("resistance")), m =>
        {
            Assert.False(m.IsChecked);
            Assert.False(m.IsSmartPriority);
        });

        await vm.LoadItemAsync(focus, forcePinned: true);
        Assert.True(vm.EsChip.IsActive);
        Assert.Equal(287, vm.EsChip.MinInt);

        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            var q = doc.RootElement.GetProperty("query");
            var filters = q.GetProperty("filters");
            Assert.Equal("armour.focus", filters.GetProperty("type_filters").GetProperty("filters").GetProperty("category").GetProperty("option").GetString());
            Assert.Equal(287, filters.GetProperty("equipment_filters").GetProperty("filters").GetProperty("es").GetProperty("min").GetInt32());
            Assert.Equal("false", filters.GetProperty("misc_filters").GetProperty("filters").GetProperty("corrupted").GetProperty("option").GetString());

            var statsArr = q.GetProperty("stats");
            Assert.Equal(1, statsArr.GetArrayLength());
            var andFilters = statsArr[0].GetProperty("filters");
            Assert.Equal(2, andFilters.GetArrayLength());
            var ids = Enumerable.Range(0, andFilters.GetArrayLength()).Select(i => andFilters[i].GetProperty("id").GetString()).ToList();
            Assert.Contains("pseudo.pseudo_total_elemental_resistance", ids);
            Assert.Contains("explicit.stat_3217704906", ids);
            Assert.DoesNotContain("explicit.stat_2886964002", ids);
            Assert.DoesNotContain("explicit.stat_4015621042", ids);
            Assert.DoesNotContain("explicit.stat_4052037485", ids);
        }

        // 2. Staff vs Wand #% more Spell Damage, Attributes, Spirit, Body Armour Rune Spirit, Overseer vs Delirium Tablet
        Assert.Equal("explicit.stat_2886964002", meta.MatchMod("#% more spell damage", ModDomain.Explicit, "weapon.staff")?.Id);
        Assert.Equal("explicit.stat_586295982", meta.MatchMod("#% more spell damage", ModDomain.Explicit, "weapon.wand")?.Id);
        Assert.Equal("explicit.stat_2897413282", meta.MatchMod("# to all attributes", ModDomain.Explicit, "weapon.wand")?.Id);
        Assert.Equal("explicit.stat_1379411836", meta.MatchMod("# to all attributes", ModDomain.Explicit, "accessory.amulet")?.Id);
        Assert.Equal("explicit.stat_3984865854", meta.MatchMod("#% increased spirit", ModDomain.Explicit, "weapon.sceptre")?.Id);
        Assert.Equal("explicit.stat_1416406066", meta.MatchMod("#% increased spirit", ModDomain.Explicit, "accessory.amulet")?.Id);
        Assert.Equal("explicit.stat_3981240776", meta.MatchMod("# to spirit", ModDomain.Explicit, "armour.chest")?.Id);
        Assert.Equal("rune.stat_2704225257", meta.MatchMod("# to spirit", ModDomain.Rune, "armour.chest")?.Id);
        Assert.Equal("explicit.stat_3042527515", meta.MatchModCandidates("map contains an additional shrine", ModDomain.Explicit, "map.tablet", "Overseer Tablet").Single().Id);
        Assert.Equal("explicit.stat_1468737867", meta.MatchModCandidates("map contains an additional shrine", ModDomain.Explicit, "map.tablet", "Delirium Tablet").Single().Id);

        // 3. Genuinely tied multi-ID stats -> emit type: "count", value: { min: 1 } group matching Exiled Exchange 2!
        var wardCandidates = meta.MatchModCandidates("# to maximum runic ward", ModDomain.Explicit, "armour.focus");
        Assert.Equal(2, wardCandidates.Count);
        var unknownCatSpellCandidates = meta.MatchModCandidates("#% more spell damage", ModDomain.Explicit, tradeCategory: null);
        Assert.Equal(3, unknownCatSpellCandidates.Count);

        var tiedItem = new ParsedPoe2Item
        {
            Rarity = Poe2ItemRarity.Rare,
            TradeCategory = "armour.focus",
            BaseType = "Tasalian Focus",
            Mods =
            {
                new ParsedItemMod
                {
                    CleanText = "+50 to maximum Runic Ward",
                    Skeleton = "# to maximum runic ward",
                    Domain = ModDomain.Explicit,
                    MatchedStat = wardCandidates[0],
                    CandidateStats = wardCandidates,
                    FilterMin = 42,
                    IsChecked = true
                },
                new ParsedItemMod
                {
                    CleanText = "20% more Spell Damage",
                    Skeleton = "#% more spell damage",
                    Domain = ModDomain.Explicit,
                    MatchedStat = unknownCatSpellCandidates[0],
                    CandidateStats = unknownCatSpellCandidates,
                    FilterMin = 17,
                    IsChecked = true
                }
            }
        };

        var tiedJson = client.BuildSearchRequestJson(tiedItem, new TradeSearchOptions());
        using (var doc = JsonDocument.Parse(tiedJson))
        {
            var stats = doc.RootElement.GetProperty("query").GetProperty("stats");
            Assert.Equal(3, stats.GetArrayLength());
            Assert.Equal("and", stats[0].GetProperty("type").GetString());
            Assert.Equal(0, stats[0].GetProperty("filters").GetArrayLength());

            Assert.Equal("count", stats[1].GetProperty("type").GetString());
            Assert.Equal(1, stats[1].GetProperty("value").GetProperty("min").GetInt32());
            var wardIds = Enumerable.Range(0, stats[1].GetProperty("filters").GetArrayLength())
                .Select(i => stats[1].GetProperty("filters")[i].GetProperty("id").GetString()).ToList();
            Assert.Contains("explicit.stat_3336230913", wardIds);
            Assert.Contains("explicit.stat_774059442", wardIds);

            Assert.Equal("count", stats[2].GetProperty("type").GetString());
            Assert.Equal(1, stats[2].GetProperty("value").GetProperty("min").GetInt32());
            var spellIds = Enumerable.Range(0, stats[2].GetProperty("filters").GetArrayLength())
                .Select(i => stats[2].GetProperty("filters")[i].GetProperty("id").GetString()).ToList();
            Assert.Contains("explicit.stat_3217704906", spellIds);
            Assert.Contains("explicit.stat_2886964002", spellIds);
            Assert.Contains("explicit.stat_586295982", spellIds);
        }
    }

    [Fact]
    public async Task OverlayVm_DivineRatePopover_IncludesChaosRateAndConversionTable()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);
        using var http = new HttpClient(new MockTradeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig(), meta, ninja, client, _ => { }, () => { });

        // Seeded services: ExaltedPerDivine = 300, ChaosPerDivine = 20
        const string itemTxt =
            """
            Item Class: Amulets
            Rarity: Rare
            Test Torc
            Amber Amulet
            --------
            Item Level: 80
            """;
        var item = Poe2ClipboardParser.Parse(itemTxt, meta);
        await vm.LoadItemAsync(item, forcePinned: false);

        Assert.Equal("300 ex · 20 c", vm.DivineRateNumberText);
        Assert.Equal("1 c ≈ 15 ex", vm.ChaosToExaltText);
        Assert.Equal(9, vm.DivineConversions.Count);
        Assert.Equal("0.1 div", vm.DivineConversions[0].DivLabel);
        Assert.Equal("⇒ 30 ex", vm.DivineConversions[0].ExaltLabel);
        Assert.Equal("·  2 c", vm.DivineConversions[0].ChaosLabel);
        Assert.Equal("0.5 div", vm.DivineConversions[4].DivLabel);
        Assert.Equal("⇒ 150 ex", vm.DivineConversions[4].ExaltLabel);
        Assert.Equal("·  10 c", vm.DivineConversions[4].ChaosLabel);
    }

    [Fact]
    public async Task DefaultSearchType_IsSecurableInstantOnly_AndSelectableAndPersistentInOverlayAndDashboard()
    {
        var dir = NewTempDir();
        var (meta, ninja) = CreateSeededServices(dir);
        var cfgPath = Path.Combine(dir, "settings.json");
        var cfg = new AppConfig();
        Assert.Equal("securable", cfg.ListingStatus);

        var lastReqBody = string.Empty;
        var handler = new MockTradeHttpHandler(req =>
        {
            if (req.RequestUri!.ToString().Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
                lastReqBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"st1","total":7,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var dvm = new DashboardViewModel(cfg, cfgPath, meta, ninja, _ => { });
        var ovm = new OverlayViewModel(cfg, meta, ninja, client, _ => { }, () => { });
        ovm.ListingStatusChanged += () =>
        {
            cfg.Save(cfgPath);
            dvm.SyncListingStatusFromConfig();
        };

        // 1. Default in Dashboard & Overlay is Instant-only ("securable")
        Assert.Equal("securable", dvm.ListingStatus);
        Assert.Equal("securable", dvm.SelectedStatusFilterOption.Value);
        Assert.Contains("Instant", dvm.SelectedStatusFilterOption.Label, StringComparison.Ordinal);

        const string itemTxt =
            """
            Item Class: Amulets
            Rarity: Rare
            Glyph Torc
            Amber Amulet
            --------
            Item Level: 82
            --------
            +95 to maximum Life
            """;
        var item = Poe2ClipboardParser.Parse(itemTxt, meta);
        await ovm.LoadItemAsync(item, forcePinned: true);

        Assert.Equal("securable", ovm.ListingStatus);
        Assert.Equal("⚡ Instant", ovm.ListingStatusDisplay);
        Assert.StartsWith("✓", ovm.StatusSecurableMenuLabel, StringComparison.Ordinal);
        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            Assert.Equal("securable", doc.RootElement.GetProperty("query").GetProperty("status").GetProperty("option").GetString());
        }

        // 2. Switching search type inside the Overlay persists to AppConfig + Dashboard and survives next item check
        ovm.SetStatusAvailableCommand.Execute(null);
        Assert.Equal("available", ovm.ListingStatus);
        Assert.Equal("Inst+Onl", ovm.ListingStatusDisplay);
        Assert.Equal("available", cfg.ListingStatus);
        Assert.Equal("available", dvm.SelectedStatusFilterOption.Value);
        Assert.Equal("available", AppConfig.Load(cfgPath).ListingStatus);

        await ovm.LoadItemAsync(item, forcePinned: true);
        Assert.Equal("available", ovm.ListingStatus);
        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            Assert.Equal("available", doc.RootElement.GetProperty("query").GetProperty("status").GetProperty("option").GetString());
        }

        // 3. Switching back via Dashboard Settings dropdown updates config & next Overlay load immediately
        dvm.SelectedStatusFilterOption = dvm.StatusFilterOptions.First(o => o.Value == "securable");
        Assert.Equal("securable", cfg.ListingStatus);
        await ovm.LoadItemAsync(item, forcePinned: true);
        Assert.Equal("securable", ovm.ListingStatus);
        Assert.Equal("⚡ Instant", ovm.ListingStatusDisplay);
    }

    [Fact]
    public async Task RareRitualTablet_MatchesAnAdditionalTimePlural_ChecksAllBeneficialMods_KeepsDiscreteMin2_DisablesIlvl_AndHidesNinjaBlankQuote()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "items_en.json"),
            """{"result":[{"id":"map","label":"Maps","entries":[{"type":"Ritual Precursor Tablet"}]}]}""");
        File.WriteAllText(Path.Combine(dir, "items_ru.json"),
            """{"result":[{"id":"map","label":"Карты","entries":[{"type":"Плитка Предтеч Ритуала"}]}]}""");
        File.WriteAllText(Path.Combine(dir, "stats_en.json"),
            """
            {"result":[
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_3166002380","text":"Adds Ritual Altars to a Map \n# use remaining","type":"implicit"}
              ]},
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_2306002879","text":"#% increased Rarity of Items found in Map","type":"explicit"},
                {"id":"explicit.stat_57434274","text":"#% increased Experience gain in Map","type":"explicit"},
                {"id":"explicit.stat_120737942","text":"Ritual Altars in Map allow rerolling Favours an additional time","type":"explicit"},
                {"id":"explicit.stat_159726667","text":"Monsters Sacrificed at Ritual Altars in Map grant #% increased Tribute","type":"explicit"},
                {"id":"explicit.stat_2282052746","text":"Rerolling Favours at Ritual Altars in Map costs #% increased Tribute","type":"explicit"},
                {"id":"explicit.stat_1468737867","text":"Map contains an additional Shrine","type":"explicit"},
                {"id":"explicit.stat_2224050171","text":"Breaches in Map contain # additional Clasped Hand","type":"explicit"},
                {"id":"explicit.stat_999111222","text":"Bow Attacks fire # additional Arrows","type":"explicit"}
              ]}
            ]}
            """);
        File.WriteAllText(Path.Combine(dir, "stats_ru.json"),
            """
            {"result":[
              {"id":"implicit","label":"Implicit","entries":[
                {"id":"implicit.stat_3166002380","text":"Добавляет алтари Ритуала на карту\nОсталось зарядов - #","type":"implicit"}
              ]},
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_120737942","text":"Алтари Ритуала на карте позволяют обновить награды дополнительно 1 раз","type":"explicit"}
              ]}
            ]}
            """);

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();

        var snap = new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 26.0,
            AllQuotes =
            [
                new NinjaItemQuote { Id = "ritual-precursor-tablet", Name = "Ritual Precursor Tablet", Category = "PrecursorTablets", ExaltedValue = 212.0, ChaosValue = 8.06, DivineValue = 0.7 }
            ]
        };
        File.WriteAllText(Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json"), JsonSerializer.Serialize(snap));
        var ninja = new PoeNinjaExchangeService(dir);
        await ninja.RefreshAsync("Conquerors of Wraeclast");

        // 1. User's exact 5-mod T1 Rare Ritual Precursor Tablet at DefaultMinRollRatio = 0.98 (±2%)
        const string rareRitualTablet =
            """
            Item Class: Tablets
            Rarity: Rare
            Vortex Slab
            Ritual Precursor Tablet
            --------
            Item Level: 82
            --------
            Adds Ritual Altars to a Map
            10 uses remaining (implicit)
            --------
            { Prefix Modifier "Collector's" (Tier: 1) }
            10(8-10)% increased Rarity of Items found in Map
            { Prefix Modifier "Scholar's" (Tier: 1) }
            18(15-20)% increased Experience gain in Map
            { Suffix Modifier "of Indulgence" (Tier: 1) }
            Ritual Altars in Map allow rerolling Favours 2(1-2) additional times
            { Suffix Modifier "of Tribute" (Tier: 1) }
            Monsters Sacrificed at Ritual Altars in Map grant 25(20-25)% increased Tribute
            """;

        var cfg = new AppConfig { DefaultMinRollRatio = 0.98, SmartInitialSearch = true };
        var parsed = Poe2ClipboardParser.Parse(rareRitualTablet, meta, cfg.DefaultMinRollRatio);
        Assert.Equal("map.tablet", parsed.TradeCategory);
        Assert.Equal(5, parsed.Mods.Count);
        Assert.All(parsed.Mods, m =>
        {
            Assert.NotNull(m.MatchedStat);
            Assert.True(m.IsChecked);
            Assert.True(m.IsSmartPriority);
        });

        var rerollMod = parsed.Mods.Single(m => m.MatchedStat?.Id == "explicit.stat_120737942");
        Assert.Equal(2.0, rerollMod.FilterMin); // Discrete count 2 MUST stay 2 (NOT floor(2 * 0.98) = 1!)

        var lastReqBody = string.Empty;
        var handler = new MockTradeHttpHandler(req =>
        {
            if (req.RequestUri!.ToString().Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
                lastReqBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"rtab1","total":3,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(cfg, meta, ninja, client, _ => { }, () => { });

        await vm.LoadItemAsync(parsed, forcePinned: true);

        Assert.Equal(0, vm.UnmatchedModsCount);
        Assert.False(vm.IlvlChip.IsActive); // iLvl 82 MUST NOT be auto-enabled on rolled Rare/Magic Tablets!
        Assert.False(vm.HasNinjaQuote);     // Blank white base quote (212 ex) MUST NOT pollute rolled Rare Tablet!

        // Switching roll tolerance to ±15% keeps discrete "10 uses remaining" = 10 and "2 additional times" = 2!
        vm.Roll15Command.Execute(null);
        Assert.Equal("10", vm.Mods.Single(m => m.Model.MatchedStat?.Id == "implicit.stat_3166002380").FilterMinText);
        Assert.Equal("2", vm.Mods.Single(m => m.Model.MatchedStat?.Id == "explicit.stat_120737942").FilterMinText);
        vm.CancelPendingWork();

        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            var q = doc.RootElement.GetProperty("query");
            Assert.Equal("securable", q.GetProperty("status").GetProperty("option").GetString());
            var tf = q.GetProperty("filters").GetProperty("type_filters").GetProperty("filters");
            Assert.False(tf.TryGetProperty("ilvl", out _));
            Assert.Equal(5, q.GetProperty("stats")[0].GetProperty("filters").GetArrayLength());
        }

        // 2. Downside Tablet mod ("costs #% increased Tribute"), Russian "2 раза", other pluralized Tablet mods, and "+1 an additional Arrow"
        Assert.Equal("explicit.stat_120737942", meta.MatchMod("алтари ритуала на карте позволяют обновить награды дополнительно # раза", ModDomain.Explicit, "map.tablet")?.Id);
        Assert.Equal("explicit.stat_1468737867", meta.MatchMod("map contains # additional shrines", ModDomain.Explicit, "map.waystone")?.Id);
        Assert.Equal("explicit.stat_2224050171", meta.MatchMod("breaches in map contain # additional clasped hands", ModDomain.Explicit, "map.tablet")?.Id);

        const string bow1Arrow =
            """
            Item Class: Bows
            Rarity: Rare
            Wind Gale
            Gemini Bow
            --------
            Item Level: 82
            --------
            Bow Attacks fire an additional Arrow
            """;
        var parsedBow = Poe2ClipboardParser.Parse(bow1Arrow, meta, 0.85);
        var arrowMod = Assert.Single(parsedBow.Mods);
        Assert.Equal("explicit.stat_999111222", arrowMod.MatchedStat?.Id);
        Assert.True(arrowMod.IsChecked);
        Assert.Equal(1.0, arrowMod.FilterMin);

        // 3. XAML regression guard: numeric chip Borders bind Visibility="{Binding IsVisible}" (never XxxChip.IsVisible inside XxxChip DataContext!)
        var overlayXaml = File.ReadAllText(Path.Combine(GetPoe2PriceCheckerRoot(), "src", "ExilePulse2.App", "Views", "PriceOverlayWindow.xaml"));
        Assert.DoesNotContain("Chip.IsVisible", overlayXaml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gloomform_CorruptionEnhancement_ParsesAsEnchant_AutoChecks_AndRunsLiveTrade2SearchEvenWithNinjaUniqueDbQuote()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "leagues_en.json"),
            """{"result":[{"id":"Conquerors of Wraeclast","realm":"poe2","text":"Conquerors of Wraeclast"}]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "items_en.json"),
            """
            {"result":[
              {"id":"armour","label":"Armour","entries":[
                {"type":"Waxed Jacket","text":"Gloomform Waxed Jacket","name":"Gloomform","flags":{"unique":true}}
              ]}
            ]}
            """);
        File.WriteAllText(Path.Combine(dir, "stats_en.json"),
            """
            {"result":[
              {"id":"enchant","label":"Enchant","entries":[
                {"id":"enchant.stat_472520716","text":"#% of Damage taken Recouped as Mana","type":"enchant"}
              ]},
              {"id":"skill","label":"Skill","entries":[
                {"id":"skill.shadow_illusion","text":"Grants Skill: Level # Shadow Illusion","type":"skill"}
              ]},
              {"id":"explicit","label":"Explicit","entries":[
                {"id":"explicit.stat_472520716","text":"#% of Damage taken Recouped as Mana","type":"explicit"},
                {"id":"explicit.stat_1999113864","text":"#% increased Evasion and Energy Shield","type":"explicit"},
                {"id":"explicit.stat_3261801346","text":"# to Dexterity","type":"explicit"},
                {"id":"explicit.stat_3372524247","text":"#% to Fire Resistance","type":"explicit"},
                {"id":"explicit.stat_1263695895","text":"#% increased Light Radius","type":"explicit"},
                {"id":"explicit.stat_3013194536","text":"Evasion Rating is doubled while Sprinting","type":"explicit"},
                {"id":"explicit.stat_2080373320","text":"Enemies in your Presence are Blinded","type":"explicit"},
                {"id":"explicit.stat_1464727508","text":"Enemies in your Presence are Blinded","type":"explicit"}
              ]}
            ]}
            """);

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();

        // Seed Gloomform in local Unique DB (1 ex uncorrupted floor) to verify quick Ctrl+D does NOT skip Trade2 when Enchant is present!
        var snap = new NinjaExchangeSnapshot
        {
            League = "Conquerors of Wraeclast",
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = 300.0,
            ChaosPerDivine = 26.0,
            AllQuotes =
            [
                new NinjaItemQuote { Id = "gloomform-waxed-jacket", Name = "Gloomform (Waxed Jacket)", BaseType = "Waxed Jacket", Category = "UniqueArmours", ExaltedValue = 1.0, DivineValue = 0.003 }
            ]
        };
        File.WriteAllText(Path.Combine(dir, "ninja_poe2_v2_Conquerors of Wraeclast.json"), JsonSerializer.Serialize(snap));
        var ninja = new PoeNinjaExchangeService(dir);
        await ninja.RefreshAsync("Conquerors of Wraeclast");

        const string gloomformTxt =
            """
            Item Class: Body Armours
            Rarity: Unique
            Gloomform
            Waxed Jacket
            --------
            Quality: +20% (augmented)
            Evasion Rating: 139 (augmented)
            Energy Shield: 65 (augmented)
            --------
            Requires: Level 11, 12 (augmented) Dex, 12 (augmented) Int
            --------
            Sockets: S S 
            --------
            Item Level: 79
            --------
            { Corruption Enhancement — Life, Mana }
            16(10-20)% of Damage taken Recouped as Mana
            --------
            Grants Skill: Level 18 Shadow Illusion
            --------
            { Unique Modifier — Evasion, Energy Shield }
            118(100-150)% increased Evasion and Energy Shield
            { Unique Modifier — Attribute }
            +10(10-20) to Dexterity
            { Unique Modifier — Elemental, Fire, Resistance }
            +12(10-20)% to Fire Resistance
            { Unique Modifier }
            20% reduced Light Radius
            { Unique Modifier }
            Evasion Rating is doubled while Sprinting — Unscalable Value
            { Unique Modifier — Ailment }
            Enemies in your Presence are Blinded — Unscalable Value
            --------
            "It was in this forsaken land that thieves,
            murderers, and outcasts sought refuge:
            first from the Empire, and later from themselves."
            - Kylian Cyaxan
            --------
            Corrupted
            """;

        var item = Poe2ClipboardParser.Parse(gloomformTxt, meta, 0.85);
        Assert.Equal(Poe2ItemRarity.Unique, item.Rarity);
        Assert.True(item.Corrupted);

        // 1. "{ Corruption Enhancement — Life, Mana }" MUST resolve to ModDomain.Enchant ("enchant.stat_472520716"), visible & auto-checked!
        var enchantMod = item.Mods[0];
        Assert.Equal(ModDomain.Enchant, enchantMod.Domain);
        Assert.Equal("Corrupted", enchantMod.GenerationTag);
        Assert.Equal("enchant.stat_472520716", enchantMod.MatchedStat?.Id);
        Assert.False(enchantMod.IsHiddenByDefault);
        Assert.True(enchantMod.IsChecked);
        Assert.Equal(13.0, enchantMod.FilterMin);

        // Non-variant Unscalable Unique constant lines ("while Sprinting", "Presence are Blinded") are hidden under const-roll
        Assert.True(item.Mods.Single(m => m.CleanText.Contains("Sprinting")).IsHiddenByDefault);
        Assert.True(item.Mods.Single(m => m.CleanText.Contains("Blinded")).IsHiddenByDefault);

        // 2. Quick Ctrl+D (forcePinned: false) MUST execute live Trade2 search with enchant.stat_472520716 (not stop at 1 ex Unique DB!)
        var tradeCalls = 0;
        var lastReqBody = string.Empty;
        var handler = new MockTradeHttpHandler(req =>
        {
            if (req.RequestUri!.ToString().Contains("/api/trade2/search/poe2/", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref tradeCalls);
                lastReqBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"gf1","total":18,"result":[]}""", Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var client = new Poe2TradeApiClient(meta, ninja, http);
        var vm = new OverlayViewModel(new AppConfig { SmartInitialSearch = true, DefaultMinRollRatio = 0.85 }, meta, ninja, client, _ => { }, () => { });

        await vm.LoadItemAsync(item, forcePinned: false);
        Assert.Equal(1, tradeCalls);
        Assert.False(vm.SocketsChip.IsActive); // Normal 2-socket chest should not needlessly restrict rune_sockets >= 2

        using (var doc = JsonDocument.Parse(lastReqBody))
        {
            var q = doc.RootElement.GetProperty("query");
            Assert.Equal("Gloomform", q.GetProperty("name").GetString());
            Assert.Equal("Waxed Jacket", q.GetProperty("type").GetString());
            var statFilter = Assert.Single(q.GetProperty("stats")[0].GetProperty("filters").EnumerateArray());
            Assert.Equal("enchant.stat_472520716", statFilter.GetProperty("id").GetString());
            Assert.Equal(13, statFilter.GetProperty("value").GetProperty("min").GetInt32());
        }
    }

    [Fact]
    public async Task DashboardViewModel_SyncFromLoadedServices_NeverLoopsOnWpfComboBoxNullReset_AndDeduplicatesConfigWrites()
    {
        var dir = NewTempDir();
        var cfgPath = Path.Combine(dir, "settings.json");
        var cfg = new AppConfig { League = "Conquerors of Wraeclast" };
        cfg.Save(cfgPath);
        Assert.True(File.Exists(cfgPath));

        // Verify AppConfig.Save skips redundant disk writes when content is unchanged
        var firstStamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(cfgPath, firstStamp);
        cfg.Save(cfgPath);
        Assert.Equal(firstStamp, File.GetLastWriteTimeUtc(cfgPath));

        File.WriteAllText(Path.Combine(dir, "leagues_en.json"), """{"result":[{"id":"Conquerors of Wraeclast","text":"Conquerors of Wraeclast"},{"id":"HC Conquerors of Wraeclast","text":"HC Conquerors of Wraeclast"},{"id":"Standard","text":"Standard"}]}""");
        File.WriteAllText(Path.Combine(dir, "stats_en.json"), """{"result":[{"id":"explicit","label":"Explicit","entries":[{"id":"explicit.stat_1","text":"# to Life","type":"explicit"}]}]}""");
        File.WriteAllText(Path.Combine(dir, "items_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "static_en.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "stats_ru.json"), """{"result":[]}""");
        File.WriteAllText(Path.Combine(dir, "items_ru.json"), """{"result":[]}""");

        var meta = new TradeMetadataService(dir);
        await meta.InitializeAsync();

        var ninjaHttpCalls = 0;
        var handler = new MockTradeHttpHandler(_ =>
        {
            Interlocked.Increment(ref ninjaHttpCalls);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"core":{"items":[{"id":"divine","name":"Divine Orb"},{"id":"exalted","name":"Exalted Orb"}],"rates":{"exalted":290,"chaos":22}},"items":[{"id":"exalted","name":"Exalted Orb"}],"lines":[{"id":"exalted","primaryValue":0.0034}]}""", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var ninja = new PoeNinjaExchangeService(dir, http);

        var vm = new DashboardViewModel(cfg, cfgPath, meta, ninja, _ => { });

        // Simulate WPF ComboBox TwoWay SelectedItem behavior: whenever AvailableLeagues resets/mutates,
        // WPF ComboBox synchronously pushes null into SelectedItem -> vm.League!
        var collectionMutations = 0;
        vm.AvailableLeagues.CollectionChanged += (_, _) =>
        {
            collectionMutations++;
            vm.League = null!;
        };

        // Call SyncFromLoadedServices multiple times:
        // 1st call updates 4 default leagues -> 3 seeded leagues (triggers CollectionChanged -> pushes null!),
        // 2nd & 3rd calls see identical leagues (must NOT clear/mutate AvailableLeagues at all!)
        vm.SyncFromLoadedServices();
        vm.SyncFromLoadedServices();
        vm.SyncFromLoadedServices();

        await Task.Delay(120);

        Assert.Equal("Conquerors of Wraeclast", vm.League);
        Assert.Equal("Conquerors of Wraeclast", cfg.League);
        Assert.Equal(0, ninjaHttpCalls); // Zero cascading RefreshNinjaAsync loops!
        Assert.True(collectionMutations <= 4, $"AvailableLeagues mutated {collectionMutations} times instead of once!");

        // Verify NativeOverlayHooks installs & disposes cleanly on its own dedicated background Win32 pump thread
        using var hooks = new ExilePulse2.App.Interop.NativeOverlayHooks();
        hooks.Install();
        hooks.Dispose();
    }
}
