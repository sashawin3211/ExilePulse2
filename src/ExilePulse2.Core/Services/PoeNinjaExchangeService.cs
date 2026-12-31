using System.Collections.Concurrent;
using System.Text.Json;
using ExilePulse2.Core.Models;

namespace ExilePulse2.Core.Services;

public sealed class PoeNinjaExchangeService
{
    private static readonly string[] Poe2ExchangeCategories =
    [
        "Currency",
        "Fragments",
        "Runes",
        "SoulCores",
        "Idols",
        "Essences",
        "Breach",
        "Ritual",
        "Delirium",
        "Expedition",
        "UncutGems",
        "LineageSupportGems",
        "Abyss",
        "Verisium",
        "Forgemarks"
    ];

    private static readonly string[] Poe2StashUniqueCategories =
    [
        "UniqueWeapons",
        "UniqueArmours",
        "UniqueAccessories",
        "UniqueFlasks",
        "UniqueJewels",
        "UniqueCharms"
    ];

    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private NinjaExchangeSnapshot _snapshot = new();
    private string _lastForceRefreshLeague = string.Empty;
    private DateTime _lastForceRefreshUtc = DateTime.MinValue;

    public NinjaExchangeSnapshot Snapshot
    {
        get { lock (_lock) return _snapshot; }
    }

    public PoeNinjaExchangeService(string cacheDir, HttpClient? httpClient = null)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(_cacheDir);
        _http = httpClient ?? TradeMetadataService.CreateSharedHttpClient();
    }

    public async Task<NinjaExchangeSnapshot> RefreshAsync(string league, bool forceRefresh = false, CancellationToken ct = default)
    {
        var effectiveLeague = string.IsNullOrWhiteSpace(league) ? "Conquerors of Wraeclast" : league.Trim();

        // Execute entire HTTP + JSON parse/serialize pipeline on the thread pool so 1.6 MB JSON work
        // and file I/O never run on the WPF UI synchronization context.
        return await Task.Run(async () =>
        {
            await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await RefreshCoreAsync(effectiveLeague, forceRefresh, ct).ConfigureAwait(false);
            }
            finally
            {
                _refreshGate.Release();
            }
        }, ct).ConfigureAwait(false);
    }

    private async Task<NinjaExchangeSnapshot> RefreshCoreAsync(string league, bool forceRefresh, CancellationToken ct)
    {
        // Anti-storm cooldown: never hammer poe.ninja or rewrite 1.6 MB cache multiple times within 5 seconds for the same league
        if (forceRefresh)
        {
            var cur = Snapshot;
            if (cur.AllQuotes.Count > 0 &&
                string.Equals(_lastForceRefreshLeague, league, StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow - _lastForceRefreshUtc < TimeSpan.FromSeconds(5))
            {
                return cur;
            }
        }

        var safeLeague = RegexSafeFileName(league);
        var cacheFile = Path.Combine(_cacheDir, $"ninja_poe2_v2_{safeLeague}.json");
        var ttl = TimeSpan.FromMinutes(30);

        if (!forceRefresh && File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < ttl)
        {
            try
            {
                await using var readStream = new FileStream(cacheFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 32768, useAsync: true);
                var restored = await JsonSerializer.DeserializeAsync<NinjaExchangeSnapshot>(readStream, cancellationToken: ct).ConfigureAwait(false);
                if (restored != null && restored.AllQuotes.Count > 0)
                {
                    var normSnap = RebuildLookupDictionaries(restored);
                    lock (_lock) _snapshot = normSnap;
                    return normSnap;
                }
            }
            catch
            {
                // Re-fetch if cache file is unreadable
            }
        }

        if (forceRefresh)
        {
            _lastForceRefreshLeague = league;
            _lastForceRefreshUtc = DateTime.UtcNow;
        }

        var quotesById = new ConcurrentDictionary<string, NinjaItemQuote>(StringComparer.OrdinalIgnoreCase);
        var uniqueCandidates = new ConcurrentDictionary<string, (NinjaItemQuote Quote, bool Corrupted, int ListingCount)>(StringComparer.OrdinalIgnoreCase);
        double exPerDiv = 280.0;
        double chaosPerDiv = 20.0;
        var rateSync = new object();

        // 0. Primary fast single-blob fetch (includes ALL 820+ PoE 2 Uniques + PrecursorTablets + all 15 Exchange categories in one 370KB JSON)
        var aggregatedSnap = await TryFetchAggregatedOverviewAsync(league, ct).ConfigureAwait(false);
        if (aggregatedSnap != null && aggregatedSnap.AllQuotes.Count > 100)
        {
            lock (_lock) _snapshot = aggregatedSnap;
            await WriteSnapshotAtomicallyNoLohAsync(cacheFile, aggregatedSnap, ct).ConfigureAwait(false);
            return aggregatedSnap;
        }

        var encodedLeague = Uri.EscapeDataString(league);

        // 1. Exchange Overview categories (Currency, Runes, SoulCores, Fragments, UncutGems, etc.)
        await Parallel.ForEachAsync(Poe2ExchangeCategories, ct, async (category, token) =>
        {
            var url = $"https://poe.ninja/poe2/api/economy/exchange/current/overview?league={encodedLeague}&type={category}";
            try
            {
                using var resp = await _http.GetAsync(url, token);
                if (!resp.IsSuccessStatusCode)
                    return;

                var body = await resp.Content.ReadAsStringAsync(token);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                var (localExRate, localChaosRate) = ExtractCoreRates(root, ref exPerDiv, ref chaosPerDiv, rateSync);

                var itemsMeta = new Dictionary<string, (string Name, string Image, string DetailsId)>(StringComparer.OrdinalIgnoreCase);
                if (root.TryGetProperty("items", out var itemsArr) && itemsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in itemsArr.EnumerateArray())
                    {
                        var id = it.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        var name = it.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                        var img = it.TryGetProperty("image", out var imEl) ? (imEl.GetString() ?? string.Empty) : string.Empty;
                        var det = it.TryGetProperty("detailsId", out var dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty;
                        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                            itemsMeta[id] = (name, img, det);
                    }
                }

                if (category == "Currency" && !quotesById.ContainsKey("divine"))
                {
                    quotesById["divine"] = new NinjaItemQuote
                    {
                        Id = "divine",
                        Name = "Divine Orb",
                        Category = "Currency",
                        DetailsId = "divine-orb",
                        ImageUrl = "https://assets.poe.ninja/poe2/items/stackablecurrency/currencymodvalues.webp",
                        DivineValue = 1.0,
                        ExaltedValue = localExRate,
                        ChaosValue = localChaosRate,
                        VolumeDivine = 99999,
                        Change7dPct = 0.0
                    };
                }

                if (root.TryGetProperty("lines", out var linesArr) && linesArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var line in linesArr.EnumerateArray())
                    {
                        var id = line.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        if (string.IsNullOrWhiteSpace(id))
                            continue;

                        var divVal = line.TryGetProperty("primaryValue", out var pv) && pv.ValueKind == JsonValueKind.Number && pv.TryGetDouble(out var pvd) ? pvd : 0.0;
                        var vol = line.TryGetProperty("volumePrimaryValue", out var vv) && vv.ValueKind == JsonValueKind.Number && vv.TryGetDouble(out var vvd) ? vvd : 0.0;
                        var (ch7d, spark) = ReadSparkline(line, "sparkline");

                        var meta = itemsMeta.TryGetValue(id, out var m)
                            ? m
                            : (Name: id, Image: string.Empty, DetailsId: id);

                        quotesById.TryAdd(id, new NinjaItemQuote
                        {
                            Id = id,
                            Name = meta.Name,
                            Category = category,
                            DetailsId = meta.DetailsId,
                            ImageUrl = meta.Image,
                            DivineValue = divVal,
                            ExaltedValue = divVal * localExRate,
                            ChaosValue = divVal * localChaosRate,
                            VolumeDivine = vol,
                            Change7dPct = ch7d,
                            Sparkline = spark
                        });
                    }
                }
            }
            catch
            {
                // Non-fatal per-category fetch guard
            }
        });

        // 2. Stash Unique Overview categories (UniqueWeapons, UniqueArmours, UniqueAccessories, etc.)
        await Parallel.ForEachAsync(Poe2StashUniqueCategories, ct, async (category, token) =>
        {
            var url = $"https://poe.ninja/poe2/api/economy/stash/current/item/overview?league={encodedLeague}&type={category}";
            try
            {
                using var resp = await _http.GetAsync(url, token);
                if (!resp.IsSuccessStatusCode)
                    return;

                var body = await resp.Content.ReadAsStringAsync(token);
                ParseUniqueStashOverviewInto(body, category, uniqueCandidates, ref exPerDiv, ref chaosPerDiv, rateSync);
            }
            catch
            {
                // Non-fatal per-category fetch guard
            }
        });

        foreach (var kv in uniqueCandidates)
            quotesById.TryAdd(kv.Key, kv.Value.Quote);

        var list = quotesById.Values.OrderByDescending(q => q.VolumeDivine).ThenByDescending(q => q.DivineValue).ToList();
        if (list.Count == 0 && File.Exists(cacheFile))
        {
            try
            {
                await using var readStream = new FileStream(cacheFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 32768, useAsync: true);
                var restored = await JsonSerializer.DeserializeAsync<NinjaExchangeSnapshot>(readStream, cancellationToken: ct).ConfigureAwait(false);
                if (restored != null)
                {
                    var normSnap = RebuildLookupDictionaries(restored);
                    lock (_lock) _snapshot = normSnap;
                    return normSnap;
                }
            }
            catch { }
        }

        var snapshot = RebuildLookupDictionaries(new NinjaExchangeSnapshot
        {
            League = league,
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = exPerDiv,
            ChaosPerDivine = chaosPerDiv,
            AllQuotes = list
        });

        lock (_lock) _snapshot = snapshot;
        await WriteSnapshotAtomicallyNoLohAsync(cacheFile, snapshot, ct).ConfigureAwait(false);
        return snapshot;
    }

    private static async Task WriteSnapshotAtomicallyNoLohAsync(string cacheFile, NinjaExchangeSnapshot snapshot, CancellationToken ct)
    {
        try
        {
            var tmpFile = cacheFile + ".tmp";
            await using (var fs = new FileStream(tmpFile, FileMode.Create, FileAccess.Write, FileShare.None, 32768, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(fs, snapshot, cancellationToken: ct).ConfigureAwait(false);
            }
            File.Move(tmpFile, cacheFile, overwrite: true);
        }
        catch
        {
            // Ignore non-fatal cache write failure
        }
    }

    internal static void ParseUniqueStashOverviewInto(
        string json,
        string category,
        ConcurrentDictionary<string, (NinjaItemQuote Quote, bool Corrupted, int ListingCount)> uniqueCandidates,
        ref double exPerDiv,
        ref double chaosPerDiv,
        object rateSync)
    {
        if (string.IsNullOrWhiteSpace(json))
            return;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var (localExRate, localChaosRate) = ExtractCoreRates(root, ref exPerDiv, ref chaosPerDiv, rateSync);

        if (!root.TryGetProperty("lines", out var linesArr) || linesArr.ValueKind != JsonValueKind.Array)
            return;

        foreach (var line in linesArr.EnumerateArray())
        {
            var name = line.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            var baseType = line.TryGetProperty("baseType", out var btEl) && btEl.ValueKind == JsonValueKind.String ? (btEl.GetString() ?? string.Empty) : string.Empty;
            var detailsId = line.TryGetProperty("detailsId", out var detEl) && detEl.ValueKind == JsonValueKind.String ? (detEl.GetString() ?? string.Empty) : string.Empty;
            var icon = line.TryGetProperty("icon", out var icEl) && icEl.ValueKind == JsonValueKind.String ? (icEl.GetString() ?? string.Empty) : string.Empty;
            var divVal = line.TryGetProperty("primaryValue", out var pv) && pv.ValueKind == JsonValueKind.Number && pv.TryGetDouble(out var pvd) ? pvd : 0.0;
            if (divVal <= 0)
                continue;

            var corrupted = line.TryGetProperty("corrupted", out var cEl) && cEl.ValueKind == JsonValueKind.True;
            var listingCount = line.TryGetProperty("listingCount", out var lcEl) && lcEl.ValueKind == JsonValueKind.Number && lcEl.TryGetInt32(out var lcv) ? lcv : 0;
            var (ch7d, spark) = ReadSparkline(line, "sparkLine");

            var key = !string.IsNullOrWhiteSpace(baseType)
                ? $"uniq:{name}|{baseType}"
                : $"uniq:{name}";

            var quote = new NinjaItemQuote
            {
                Id = !string.IsNullOrWhiteSpace(detailsId) ? detailsId : key,
                Name = !string.IsNullOrWhiteSpace(baseType) ? $"{name} ({baseType})" : name,
                Category = category,
                DetailsId = detailsId,
                ImageUrl = icon,
                DivineValue = divVal,
                ExaltedValue = divVal * localExRate,
                ChaosValue = divVal * localChaosRate,
                VolumeDivine = listingCount,
                Change7dPct = ch7d,
                Sparkline = spark
            };

            uniqueCandidates.AddOrUpdate(
                key,
                (quote, corrupted, listingCount),
                (_, existing) =>
                {
                    // Prefer clean (non-corrupted) entries with higher listing count
                    if (existing.Corrupted && !corrupted)
                        return (quote, corrupted, listingCount);
                    if (existing.Corrupted == corrupted && listingCount > existing.ListingCount)
                        return (quote, corrupted, listingCount);
                    return existing;
                });
        }
    }

    public bool TryGetInstantQuote(ParsedPoe2Item item, out NinjaItemQuote quote)
    {
        var snap = Snapshot;

        // 0. Static TradeTag lookup (e.g. "greater-iron-rune", "uncut-skill-gem-20", "exalted")
        if (!string.IsNullOrWhiteSpace(item.StaticTradeTag) &&
            snap.QuotesById.TryGetValue(item.StaticTradeTag, out quote!))
        {
            return true;
        }

        // 1. Unique matching from local DB: "Name (BaseType)" first, then UniqueName, then Unidentified UniqueBase floor
        if (item.Rarity == Poe2ItemRarity.Unique)
        {
            foreach (var uName in new[] { item.EffectiveSearchName, item.Name })
            {
                if (string.IsNullOrWhiteSpace(uName))
                    continue;

                var cleanName = uName.Trim();
                if (!string.IsNullOrWhiteSpace(item.EffectiveSearchBaseType) &&
                    snap.QuotesByName.TryGetValue($"{cleanName} ({item.EffectiveSearchBaseType.Trim()})", out quote!))
                {
                    return true;
                }

                if (snap.QuotesByUniqueName.TryGetValue(cleanName, out quote!) ||
                    snap.QuotesByName.TryGetValue(cleanName, out quote!))
                {
                    return true;
                }
            }

            // Unidentified Unique fallback by base type
            if (string.IsNullOrWhiteSpace(item.EffectiveSearchName) &&
                !string.IsNullOrWhiteSpace(item.EffectiveSearchBaseType) &&
                snap.QuotesByUniqueBase.TryGetValue(item.EffectiveSearchBaseType.Trim(), out quote!))
            {
                return true;
            }
        }

        // 1b. Precursor Tablets by Rarity ("Delirium Tablet (Normal)", "Overseer Tablet (Rare)")
        if (item.TradeCategory == "map.tablet" &&
            item.Rarity != Poe2ItemRarity.Unique &&
            !string.IsNullOrWhiteSpace(item.EffectiveSearchBaseType) &&
            snap.QuotesByName.TryGetValue($"{item.EffectiveSearchBaseType.Trim()} ({item.Rarity})", out quote!))
        {
            return true;
        }

        // 2. Uncut Skill/Spirit/Support Gems and Thaumaturgic Flux include "(Level X)" in poe.ninja naming
        var baseName = item.EffectiveSearchBaseType;
        if (!string.IsNullOrWhiteSpace(baseName) &&
            (baseName.Contains("Uncut ", StringComparison.OrdinalIgnoreCase) ||
             baseName.Equals("Thaumaturgic Flux", StringComparison.OrdinalIgnoreCase)) &&
            !baseName.Contains("(Level ", StringComparison.OrdinalIgnoreCase))
        {
            var lvl = item.GemLevel > 0 ? item.GemLevel : item.ItemLevel;
            if (lvl > 0 && snap.QuotesByName.TryGetValue($"{baseName} (Level {lvl})", out quote!))
                return true;
        }

        // 3. Direct name / baseType lookup (Currency, Runes, SoulCores, Idols, Talismans, Essences, Fragments, Lineage Support, Normal bases, etc.)
        //    Never match Magic/Rare rolled items (like 4-mod Rare Precursor Tablets) to blank Normal base quotes!
        if (item.Rarity is not (Poe2ItemRarity.Rare or Poe2ItemRarity.Magic))
        {
            foreach (var cand in new[] { item.EffectiveSearchName, item.EffectiveSearchBaseType, item.Name, item.BaseType })
            {
                if (string.IsNullOrWhiteSpace(cand))
                    continue;

                var trimmed = cand.Trim();
                if (snap.QuotesByName.TryGetValue(trimmed, out quote!) ||
                    snap.QuotesById.TryGetValue(trimmed, out quote!))
                {
                    return true;
                }
            }
        }

        quote = null!;
        return false;
    }

    public double ConvertToExalted(double amount, string currencyId)
    {
        if (amount <= 0)
            return 0;

        if (currencyId.Equals("exalted", StringComparison.OrdinalIgnoreCase))
            return amount;

        var snap = Snapshot;
        if (currencyId.Equals("divine", StringComparison.OrdinalIgnoreCase))
            return amount * snap.ExaltedPerDivine;

        if (snap.QuotesById.TryGetValue(currencyId, out var q) && q.ExaltedValue > 0)
            return amount * q.ExaltedValue;

        if (currencyId.Equals("chaos", StringComparison.OrdinalIgnoreCase) && snap.ChaosPerDivine > 0)
            return amount * (snap.ExaltedPerDivine / snap.ChaosPerDivine);

        return amount;
    }

    private static (double ExRate, double ChaosRate) ExtractCoreRates(
        JsonElement root,
        ref double exPerDiv,
        ref double chaosPerDiv,
        object rateSync)
    {
        lock (rateSync)
        {
            var localExRate = exPerDiv;
            var localChaosRate = chaosPerDiv;
            if (root.TryGetProperty("core", out var core) &&
                core.TryGetProperty("rates", out var rates))
            {
                if (rates.TryGetProperty("exalted", out var exEl) && exEl.ValueKind == JsonValueKind.Number && exEl.TryGetDouble(out var ex) && ex > 0)
                    localExRate = ex;
                if (rates.TryGetProperty("chaos", out var chEl) && chEl.ValueKind == JsonValueKind.Number && chEl.TryGetDouble(out var ch) && ch > 0)
                    localChaosRate = ch;

                exPerDiv = localExRate;
                chaosPerDiv = localChaosRate;
            }
            return (localExRate, localChaosRate);
        }
    }

    private static (double Change7dPct, List<double> Sparkline) ReadSparkline(JsonElement line, string propName)
    {
        double ch7d = 0.0;
        var spark = new List<double>();
        if (line.TryGetProperty(propName, out var spObj) && spObj.ValueKind == JsonValueKind.Object)
        {
            if (spObj.TryGetProperty("totalChange", out var tc) && tc.ValueKind == JsonValueKind.Number && tc.TryGetDouble(out var tcd))
                ch7d = tcd;
            if (spObj.TryGetProperty("data", out var spData) && spData.ValueKind == JsonValueKind.Array)
            {
                foreach (var pt in spData.EnumerateArray())
                {
                    if (pt.ValueKind == JsonValueKind.Number && pt.TryGetDouble(out var ptd))
                        spark.Add(ptd);
                }
            }
        }
        return (ch7d, spark);
    }

    private async Task<NinjaExchangeSnapshot?> TryFetchAggregatedOverviewAsync(string league, CancellationToken ct)
    {
        var proxyLeague = league.Equals("Standard", StringComparison.OrdinalIgnoreCase)
            ? "standard"
            : league.Equals("Hardcore", StringComparison.OrdinalIgnoreCase)
                ? "hardcore"
                : Uri.EscapeDataString(league);

        var url = $"https://api.exiledexchange2.dev/proxy/{proxyLeague}/overviewData.json";
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                return null;

            var json = await resp.Content.ReadAsStringAsync(ct);
            return ParseAggregatedOverviewJson(json, league);
        }
        catch
        {
            return null;
        }
    }

    public static NinjaExchangeSnapshot? ParseAggregatedOverviewJson(string json, string league)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        double exPerDiv = 280.0;
        double chaosPerDiv = 20.0;
        var rateSync = new object();
        ExtractCoreRates(root, ref exPerDiv, ref chaosPerDiv, rateSync);

        if (!root.TryGetProperty("itemOverviews", out var overviews) || overviews.ValueKind != JsonValueKind.Array)
            return null;

        var list = new List<NinjaItemQuote>(1600);
        var hasDivine = false;

        foreach (var ov in overviews.EnumerateArray())
        {
            var rawType = ov.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.String
                ? (tEl.GetString() ?? string.Empty)
                : string.Empty;
            if (string.IsNullOrWhiteSpace(rawType))
                continue;

            var category = rawType.Equals("Ultimatum", StringComparison.OrdinalIgnoreCase) ? "SoulCores" : rawType;
            var isUniqueCat = category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase);
            var isTabletCat = category.Equals("PrecursorTablets", StringComparison.OrdinalIgnoreCase);

            if (!ov.TryGetProperty("lines", out var linesArr) || linesArr.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var line in linesArr.EnumerateArray())
            {
                var name = line.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                    ? nEl.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var variant = line.TryGetProperty("variant", out var vEl) && vEl.ValueKind == JsonValueKind.String
                    ? (vEl.GetString() ?? string.Empty)
                    : string.Empty;
                var id = line.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? (idEl.GetString() ?? string.Empty)
                    : string.Empty;
                var detailsId = line.TryGetProperty("detailsId", out var dEl) && dEl.ValueKind == JsonValueKind.String
                    ? (dEl.GetString() ?? string.Empty)
                    : string.Empty;

                var divVal = line.TryGetProperty("primaryValue", out var pv) && pv.ValueKind == JsonValueKind.Number && pv.TryGetDouble(out var pvd)
                    ? pvd
                    : 0.0;
                var vol = line.TryGetProperty("volumePrimaryValue", out var vv) && vv.ValueKind == JsonValueKind.Number && vv.TryGetDouble(out var vvd)
                    ? vvd
                    : 0.0;
                var (ch7d, spark) = ReadSparkline(line, "sparkline");

                if (category.Equals("Currency", StringComparison.OrdinalIgnoreCase) &&
                    (id.Equals("divine", StringComparison.OrdinalIgnoreCase) || name.Equals("Divine Orb", StringComparison.OrdinalIgnoreCase)))
                {
                    hasDivine = true;
                }

                string displayName;
                string baseType = string.Empty;
                string quoteId;

                if (isUniqueCat)
                {
                    baseType = variant;
                    displayName = !string.IsNullOrWhiteSpace(variant) ? $"{name} ({variant})" : name;
                    quoteId = !string.IsNullOrWhiteSpace(detailsId) ? detailsId : $"uniq:{name}|{variant}";
                }
                else if (isTabletCat)
                {
                    baseType = name;
                    displayName = !string.IsNullOrWhiteSpace(variant) ? $"{name} ({variant})" : name;
                    quoteId = !string.IsNullOrWhiteSpace(detailsId) ? detailsId : $"tablet:{name}|{variant}";
                }
                else
                {
                    displayName = name;
                    quoteId = !string.IsNullOrWhiteSpace(id) ? id : (!string.IsNullOrWhiteSpace(detailsId) ? detailsId : name);
                }

                list.Add(new NinjaItemQuote
                {
                    Id = quoteId,
                    Name = displayName,
                    BaseType = baseType,
                    Category = category,
                    DetailsId = detailsId,
                    DivineValue = divVal,
                    ExaltedValue = divVal * exPerDiv,
                    ChaosValue = divVal * chaosPerDiv,
                    VolumeDivine = vol,
                    Change7dPct = ch7d,
                    Sparkline = spark
                });
            }
        }

        if (!hasDivine)
        {
            list.Insert(0, new NinjaItemQuote
            {
                Id = "divine",
                Name = "Divine Orb",
                Category = "Currency",
                DetailsId = "divine-orb",
                ImageUrl = "https://assets.poe.ninja/poe2/items/stackablecurrency/currencymodvalues.webp",
                DivineValue = 1.0,
                ExaltedValue = exPerDiv,
                ChaosValue = chaosPerDiv,
                VolumeDivine = 99999,
                Change7dPct = 0.0
            });
        }

        var ordered = list
            .OrderByDescending(q => q.DivineValue)
            .ThenByDescending(q => q.VolumeDivine)
            .ToList();

        return RebuildLookupDictionaries(new NinjaExchangeSnapshot
        {
            League = league,
            FetchedUtc = DateTime.UtcNow,
            ExaltedPerDivine = exPerDiv,
            ChaosPerDivine = chaosPerDiv,
            AllQuotes = ordered
        });
    }

    internal static NinjaExchangeSnapshot RebuildLookupDictionaries(NinjaExchangeSnapshot src)
    {
        var byId = new Dictionary<string, NinjaItemQuote>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, NinjaItemQuote>(StringComparer.OrdinalIgnoreCase);
        var byUniqueName = new Dictionary<string, NinjaItemQuote>(StringComparer.OrdinalIgnoreCase);
        var byUniqueBase = new Dictionary<string, NinjaItemQuote>(StringComparer.OrdinalIgnoreCase);

        foreach (var q in src.AllQuotes)
        {
            if (!string.IsNullOrWhiteSpace(q.Id))
                byId.TryAdd(q.Id, q);
            if (!string.IsNullOrWhiteSpace(q.Name))
                byName.TryAdd(q.Name, q);

            if (q.Category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase))
            {
                var (rawUniqName, rawBase) = SplitUniqueDisplayName(q.Name, q.BaseType);
                if (!string.IsNullOrWhiteSpace(rawUniqName))
                {
                    if (!byUniqueName.TryGetValue(rawUniqName, out var existing))
                    {
                        byUniqueName[rawUniqName] = q;
                    }
                    else
                    {
                        // Prefer standard non-Runemastered/non-Runeforged base as default floor when only UniqueName is queried
                        var existIsSpecial = IsSpecialVariantBase(existing.BaseType);
                        var curIsSpecial = IsSpecialVariantBase(rawBase);
                        if (existIsSpecial && !curIsSpecial)
                            byUniqueName[rawUniqName] = q;
                        else if (existIsSpecial == curIsSpecial && q.DivineValue < existing.DivineValue)
                            byUniqueName[rawUniqName] = q;
                    }
                }

                if (!string.IsNullOrWhiteSpace(rawBase))
                {
                    if (!byUniqueBase.TryGetValue(rawBase, out var existingBase) || q.DivineValue < existingBase.DivineValue)
                        byUniqueBase[rawBase] = q;
                }
            }
        }

        return new NinjaExchangeSnapshot
        {
            League = src.League,
            FetchedUtc = src.FetchedUtc,
            ExaltedPerDivine = src.ExaltedPerDivine,
            ChaosPerDivine = src.ChaosPerDivine,
            AllQuotes = src.AllQuotes,
            QuotesById = byId,
            QuotesByName = byName,
            QuotesByUniqueName = byUniqueName,
            QuotesByUniqueBase = byUniqueBase
        };
    }

    private static (string UniqueName, string BaseType) SplitUniqueDisplayName(string displayName, string explicitBase)
    {
        if (!string.IsNullOrWhiteSpace(explicitBase))
        {
            var suffix = $" ({explicitBase})";
            var uName = displayName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                ? displayName[..^suffix.Length].Trim()
                : displayName.Trim();
            return (uName, explicitBase.Trim());
        }

        var openIdx = displayName.LastIndexOf(" (", StringComparison.Ordinal);
        if (openIdx > 0 && displayName.EndsWith(')'))
        {
            return (displayName[..openIdx].Trim(), displayName[(openIdx + 2)..^1].Trim());
        }

        return (displayName.Trim(), string.Empty);
    }

    private static bool IsSpecialVariantBase(string baseType) =>
        !string.IsNullOrEmpty(baseType) &&
        (baseType.Contains("Runemastered", StringComparison.OrdinalIgnoreCase) ||
         baseType.Contains("Runeforged", StringComparison.OrdinalIgnoreCase) ||
         baseType.Contains("Foil", StringComparison.OrdinalIgnoreCase));

    private static string RegexSafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
