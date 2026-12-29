using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;

namespace ExilePulse2.Core.Services;

public sealed class TradeSearchOptions
{
    public string League { get; set; } = "Conquerors of Wraeclast";
    public string StatusOption { get; set; } = "securable";
    public bool CollapseByAccount { get; set; } = true;
    public bool LockBaseType { get; set; }
    public bool UseCategoryFilter { get; set; } = true;
    public RarityFilterOption RarityFilter { get; set; } = RarityFilterOption.Auto;

    public bool FilterItemLevel { get; set; }
    public int? MinItemLevel { get; set; }
    public int? MaxItemLevel { get; set; }
    public bool FilterQuality { get; set; }
    public int? MinQuality { get; set; }
    public string? CurrencyFilter { get; set; }
    public bool? FilterCorrupted { get; set; }
    public bool? FilterIdentified { get; set; }
    public bool? FilterMirrored { get; set; }
    public bool? FilterSanctified { get; set; }
    public bool FilterTotalDps { get; set; }
    public double? MinTotalDps { get; set; }
    public bool FilterPhysicalDps { get; set; }
    public double? MinPhysicalDps { get; set; }
    public bool FilterElementalDps { get; set; }
    public double? MinElementalDps { get; set; }
    public bool FilterArmour { get; set; }
    public int? MinArmour { get; set; }
    public bool FilterEvasion { get; set; }
    public int? MinEvasion { get; set; }
    public bool FilterEnergyShield { get; set; }
    public int? MinEnergyShield { get; set; }
    public bool FilterSpirit { get; set; }
    public int? MinSpirit { get; set; }
    public bool FilterAugmentSockets { get; set; }
    public int? MinAugmentSockets { get; set; }
    public int? MaxAugmentSockets { get; set; }
    public bool FilterGemSockets { get; set; }
    public int? MinGemSockets { get; set; }
    public bool FilterWaystoneTier { get; set; }
    public int? MinWaystoneTier { get; set; }
    public bool FilterGemLevel { get; set; }
    public int? MinGemLevel { get; set; }

    public string PoeSessId { get; set; } = string.Empty;
}

public sealed class Poe2TradeApiClient
{
    private sealed class LruCacheEntry
    {
        public DateTimeOffset CreatedUtc { get; init; }
        public TradePriceCheckResult Result { get; init; } = null!;
    }

    private sealed class ExchangeLruCacheEntry
    {
        public DateTimeOffset CreatedUtc { get; init; }
        public TradeExchangeResult Result { get; init; } = null!;
    }

    private readonly HttpClient _http;
    private readonly TradeMetadataService _metadata;
    private readonly PoeNinjaExchangeService _ninja;
    public RateLimitGovernor RateGovernor { get; } = new();

    private readonly object _cacheLock = new();
    private readonly Dictionary<string, LruCacheEntry> _cache = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _lruOrder = new();
    private readonly Dictionary<string, ExchangeLruCacheEntry> _exchangeCache = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _exchangeLruOrder = new();
    private const int MaxCacheEntries = 128;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(90);

    public Poe2TradeApiClient(
        TradeMetadataService metadata,
        PoeNinjaExchangeService ninja,
        HttpClient? httpClient = null)
    {
        _metadata = metadata;
        _ninja = ninja;
        _http = httpClient ?? TradeMetadataService.CreateSharedHttpClient();
    }

    public string BuildSearchRequestJson(ParsedPoe2Item item, TradeSearchOptions opts)
    {
        var statusOption = string.Equals(opts.StatusOption, "onlineleague", StringComparison.OrdinalIgnoreCase)
            ? "securable"
            : (string.IsNullOrWhiteSpace(opts.StatusOption) ? "securable" : opts.StatusOption);

        var query = new Dictionary<string, object?>
        {
            ["status"] = new Dictionary<string, object?> { ["option"] = statusOption }
        };

        // Top-level Name & Type resolution following PoE 2 Trade2 schema
        if (item.Rarity == Poe2ItemRarity.Unique)
        {
            if (!string.IsNullOrWhiteSpace(item.EffectiveSearchName))
            {
                query["name"] = item.EffectiveSearchName;
                if (!string.IsNullOrWhiteSpace(item.EffectiveSearchBaseType))
                    query["type"] = item.EffectiveSearchBaseType;
            }
            else if (!string.IsNullOrWhiteSpace(item.EffectiveSearchBaseType))
            {
                // Unidentified Unique fallback: search by BaseType + identified: false
                query["type"] = item.EffectiveSearchBaseType;
            }
        }
        else if (item.Rarity is Poe2ItemRarity.Currency or Poe2ItemRarity.Gem or Poe2ItemRarity.DivinationCard or Poe2ItemRarity.Normal ||
                 item.IsCurrencyOrExchange ||
                 opts.LockBaseType)
        {
            if (!string.IsNullOrWhiteSpace(item.EffectiveSearchBaseType))
                query["type"] = item.EffectiveSearchBaseType;
        }

        // Active mod filters (single ID -> query.stats[0] "and"; tied multi-IDs -> separate "count" min:1 group, 1:1 with EE2)
        var andFilters = new List<object>();
        var countGroups = new List<Dictionary<string, object?>>();
        foreach (var mod in item.Mods)
        {
            if (!mod.IsChecked || mod.MatchedStat == null)
                continue;

            object? valObj = null;
            if (mod.FilterMin.HasValue || mod.FilterMax.HasValue)
            {
                var d = new Dictionary<string, object?>();
                if (mod.FilterMin.HasValue) d["min"] = mod.FilterMin.Value;
                if (mod.FilterMax.HasValue) d["max"] = mod.FilterMax.Value;
                valObj = d;
            }

            var candidateIds = new List<string>();
            if (mod.CandidateStats.Count > 1 &&
                mod.CandidateStats.Any(c => string.Equals(c.Id, mod.MatchedStat.Id, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var c in mod.CandidateStats)
                {
                    if (!candidateIds.Contains(c.Id, StringComparer.OrdinalIgnoreCase))
                        candidateIds.Add(c.Id);
                }
            }
            else
            {
                candidateIds.Add(mod.MatchedStat.Id);
            }

            if (candidateIds.Count == 1)
            {
                var f = new Dictionary<string, object?>
                {
                    ["id"] = candidateIds[0],
                    ["disabled"] = false
                };
                if (valObj != null)
                    f["value"] = valObj;

                andFilters.Add(f);
            }
            else
            {
                var groupFilters = new List<object>(candidateIds.Count);
                foreach (var cid in candidateIds)
                {
                    var f = new Dictionary<string, object?>
                    {
                        ["id"] = cid,
                        ["disabled"] = false
                    };
                    if (valObj != null)
                        f["value"] = valObj;

                    groupFilters.Add(f);
                }

                countGroups.Add(new Dictionary<string, object?>
                {
                    ["type"] = "count",
                    ["value"] = new Dictionary<string, object?> { ["min"] = 1 },
                    ["disabled"] = false,
                    ["filters"] = groupFilters
                });
            }
        }

        var statGroups = new List<Dictionary<string, object?>>(1 + countGroups.Count)
        {
            new Dictionary<string, object?>
            {
                ["type"] = "and",
                ["filters"] = andFilters
            }
        };
        statGroups.AddRange(countGroups);
        query["stats"] = statGroups;

        var filters = new Dictionary<string, object?>();
        var hasTypeQuery = query.ContainsKey("type");

        // Type Filters (category + rarity + ilvl + quality)
        // Rule: omit type_filters.filters.category whenever query["type"] is set,
        // and never emit sub-categories currency.rune / currency.soulcore / currency.idol / currency.socketable / currency.omen.
        var typeFiltersInner = new Dictionary<string, object?>();
        if (opts.UseCategoryFilter &&
            !hasTypeQuery &&
            !string.IsNullOrWhiteSpace(item.TradeCategory) &&
            item.Rarity != Poe2ItemRarity.Unique &&
            !IsBlockedTrade2SearchCategory(item.TradeCategory))
        {
            typeFiltersInner["category"] = new { option = item.TradeCategory };
        }

        var rarityOpt = ResolveRarityOption(item, opts);
        if (!string.IsNullOrEmpty(rarityOpt))
            typeFiltersInner["rarity"] = new { option = rarityOpt };

        if (opts.FilterItemLevel && (opts.MinItemLevel is > 0 || opts.MaxItemLevel is > 0))
        {
            var ilvlObj = new Dictionary<string, object?>();
            if (opts.MinItemLevel is > 0) ilvlObj["min"] = opts.MinItemLevel.Value;
            if (opts.MaxItemLevel is > 0) ilvlObj["max"] = opts.MaxItemLevel.Value;
            typeFiltersInner["ilvl"] = ilvlObj;
        }

        if (opts.FilterQuality && opts.MinQuality is > 0)
            typeFiltersInner["quality"] = new { min = opts.MinQuality.Value };

        if (typeFiltersInner.Count > 0)
            filters["type_filters"] = new { filters = typeFiltersInner };

        // Equipment Filters
        var equipFiltersInner = new Dictionary<string, object?>();
        if (opts.FilterTotalDps && opts.MinTotalDps is > 0) equipFiltersInner["dps"] = new { min = opts.MinTotalDps.Value };
        if (opts.FilterPhysicalDps && opts.MinPhysicalDps is > 0) equipFiltersInner["pdps"] = new { min = opts.MinPhysicalDps.Value };
        if (opts.FilterElementalDps && opts.MinElementalDps is > 0) equipFiltersInner["edps"] = new { min = opts.MinElementalDps.Value };
        if (opts.FilterArmour && opts.MinArmour is > 0) equipFiltersInner["ar"] = new { min = opts.MinArmour.Value };
        if (opts.FilterEvasion && opts.MinEvasion is > 0) equipFiltersInner["ev"] = new { min = opts.MinEvasion.Value };
        if (opts.FilterEnergyShield && opts.MinEnergyShield is > 0) equipFiltersInner["es"] = new { min = opts.MinEnergyShield.Value };
        if (opts.FilterSpirit && opts.MinSpirit is > 0) equipFiltersInner["spirit"] = new { min = opts.MinSpirit.Value };
        if (opts.FilterAugmentSockets && (opts.MinAugmentSockets is > 0 || opts.MaxAugmentSockets is > 0))
        {
            var sockObj = new Dictionary<string, object?>();
            if (opts.MinAugmentSockets is > 0) sockObj["min"] = opts.MinAugmentSockets.Value;
            if (opts.MaxAugmentSockets is > 0) sockObj["max"] = opts.MaxAugmentSockets.Value;
            equipFiltersInner["rune_sockets"] = sockObj;
        }

        if (equipFiltersInner.Count > 0)
            filters["equipment_filters"] = new { filters = equipFiltersInner };

        // Endgame / Waystone Filters
        if (opts.FilterWaystoneTier && opts.MinWaystoneTier is > 0)
        {
            filters["map_filters"] = new
            {
                filters = new Dictionary<string, object?> { ["map_tier"] = new { min = opts.MinWaystoneTier.Value } }
            };
        }

        // Misc Filters (corrupted, gem_level, identified, mirrored, sanctified)
        var miscFiltersInner = new Dictionary<string, object?>();
        if (opts.FilterCorrupted.HasValue)
            miscFiltersInner["corrupted"] = new { option = opts.FilterCorrupted.Value ? "true" : "false" };
        if (opts.FilterGemLevel && opts.MinGemLevel is > 0)
            miscFiltersInner["gem_level"] = new { min = opts.MinGemLevel.Value };
        if (opts.FilterGemSockets && opts.MinGemSockets is > 0)
            miscFiltersInner["gem_sockets"] = new { min = opts.MinGemSockets.Value };
        if (opts.FilterIdentified.HasValue)
            miscFiltersInner["identified"] = new { option = opts.FilterIdentified.Value ? "true" : "false" };
        if (opts.FilterMirrored.HasValue)
            miscFiltersInner["mirrored"] = new { option = opts.FilterMirrored.Value ? "true" : "false" };
        if (opts.FilterSanctified.HasValue)
            miscFiltersInner["sanctified"] = new { option = opts.FilterSanctified.Value ? "true" : "false" };

        if (miscFiltersInner.Count > 0)
            filters["misc_filters"] = new { filters = miscFiltersInner };

        // Trade Filters
        var tradeFiltersInner = new Dictionary<string, object?>();
        if (opts.CollapseByAccount)
            tradeFiltersInner["collapse"] = new { option = "true" };
        if (!string.IsNullOrWhiteSpace(opts.CurrencyFilter))
            tradeFiltersInner["price"] = new { option = opts.CurrencyFilter };
        if (tradeFiltersInner.Count > 0)
            filters["trade_filters"] = new { filters = tradeFiltersInner };

        if (filters.Count > 0)
            query["filters"] = filters;

        var payload = new Dictionary<string, object?>
        {
            ["query"] = query,
            ["sort"] = new { price = "asc" }
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
    }

    private static bool IsBlockedTrade2SearchCategory(string category) =>
        category.Equals("currency.rune", StringComparison.OrdinalIgnoreCase) ||
        category.Equals("currency.soulcore", StringComparison.OrdinalIgnoreCase) ||
        category.Equals("currency.idol", StringComparison.OrdinalIgnoreCase) ||
        category.Equals("currency.socketable", StringComparison.OrdinalIgnoreCase) ||
        category.Equals("currency.omen", StringComparison.OrdinalIgnoreCase);

    private static string? ResolveRarityOption(ParsedPoe2Item item, TradeSearchOptions opts)
    {
        switch (opts.RarityFilter)
        {
            case RarityFilterOption.Any:
                return null;
            case RarityFilterOption.NonUnique:
                return "nonunique";
            case RarityFilterOption.Normal:
                return "normal";
            case RarityFilterOption.Magic:
                return "magic";
            case RarityFilterOption.Unique:
                return "unique";
            case RarityFilterOption.UniqueFoil:
                return "uniquefoil";
            case RarityFilterOption.Auto:
            default:
                if (item.Rarity == Poe2ItemRarity.Normal &&
                    !item.IsCurrencyOrExchange &&
                    (item.TradeCategory == "map.tablet" || opts.FilterItemLevel))
                {
                    return "normal";
                }
                if (item.Rarity is Poe2ItemRarity.Rare or Poe2ItemRarity.Magic && !item.IsCurrencyOrExchange)
                    return "nonunique";
                if (item.Rarity == Poe2ItemRarity.Unique)
                    return "unique";
                return null;
        }
    }

    public async Task<TradePriceCheckResult> SearchAsync(
        ParsedPoe2Item item,
        TradeSearchOptions opts,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var reqJson = BuildSearchRequestJson(item, opts);
        var cacheKey = $"{opts.League}|{reqJson}";

        if (TryGetCached(cacheKey, out var cached))
        {
            return new TradePriceCheckResult
            {
                SearchId = cached.SearchId,
                TradeUrl = cached.TradeUrl,
                RequestJson = reqJson,
                TotalMatches = cached.TotalMatches,
                AllResultIds = cached.AllResultIds,
                FetchedCount = cached.FetchedCount,
                Listings = cached.Listings,
                Histogram = cached.Histogram,
                FloorSummary = cached.FloorSummary,
                MedianSummary = cached.MedianSummary,
                ConfidenceNote = cached.ConfidenceNote,
                FromCache = true,
                ElapsedMs = 0
            };
        }

        // Rate-limit protection before issuing search POST
        var searchLimit = RateGovernor.EvaluateDelay("trade-search-request-limit");
        if (searchLimit.IsBlocked)
        {
            return new TradePriceCheckResult
            {
                RequestJson = reqJson,
                IsRateLimited = true,
                RetryAfterSeconds = searchLimit.SuggestedWait.TotalSeconds,
                ErrorMessage = searchLimit.Summary,
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        if (searchLimit.SuggestedWait > TimeSpan.Zero)
            await Task.Delay(searchLimit.SuggestedWait, ct);

        var leagueEsc = Uri.EscapeDataString(opts.League);
        var searchUrl = $"https://www.pathofexile.com/api/trade2/search/poe2/{leagueEsc}";
        using var reqMsg = new HttpRequestMessage(HttpMethod.Post, searchUrl)
        {
            Content = new StringContent(reqJson, Encoding.UTF8, "application/json")
        };
        AttachSessionCookie(reqMsg, opts.PoeSessId);

        using var resp = await _http.SendAsync(reqMsg, ct);
        RateGovernor.RecordResponse(resp, "trade-search-request-limit");

        if ((int)resp.StatusCode == 429)
        {
            var statusAfter = RateGovernor.EvaluateDelay("trade-search-request-limit");
            return new TradePriceCheckResult
            {
                RequestJson = reqJson,
                IsRateLimited = true,
                RetryAfterSeconds = Math.Max(5.0, statusAfter.SuggestedWait.TotalSeconds),
                ErrorMessage = $"HTTP 429 от GGG Trade — пауза {Math.Max(5.0, statusAfter.SuggestedWait.TotalSeconds):F0}с",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        if (!resp.IsSuccessStatusCode)
        {
            var errText = await resp.Content.ReadAsStringAsync(ct);
            return new TradePriceCheckResult
            {
                RequestJson = reqJson,
                ErrorMessage = $"Trade2 Search {(int)resp.StatusCode}: {Truncate(errText, 140)}",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        var searchJson = await resp.Content.ReadAsStringAsync(ct);
        using var searchDoc = JsonDocument.Parse(searchJson);
        var searchId = searchDoc.RootElement.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? string.Empty) : string.Empty;
        var total = searchDoc.RootElement.TryGetProperty("total", out var totEl) && totEl.TryGetInt32(out var tv) ? tv : 0;

        var allIds = new List<string>();
        if (searchDoc.RootElement.TryGetProperty("result", out var resArr) && resArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in resArr.EnumerateArray())
            {
                var id = r.GetString();
                if (!string.IsNullOrWhiteSpace(id))
                    allIds.Add(id);
            }
        }

        var browserUrl = $"https://www.pathofexile.com/trade2/search/poe2/{leagueEsc}/{searchId}";
        var listings = new List<TradeListingRow>();

        if (allIds.Count > 0 && !string.IsNullOrWhiteSpace(searchId))
        {
            var batch = allIds.Take(10).ToList();
            var fetched = await FetchBatchAsync(batch, searchId, opts.PoeSessId, ct);
            listings.AddRange(fetched);
        }

        var result = new TradePriceCheckResult
        {
            SearchId = searchId,
            TradeUrl = browserUrl,
            RequestJson = reqJson,
            TotalMatches = total,
            AllResultIds = allIds,
            FetchedCount = Math.Min(10, allIds.Count),
            Listings = listings,
            ElapsedMs = sw.ElapsedMilliseconds
        };

        ComputeStatisticsAndHistogram(result);
        PutCached(cacheKey, result);
        return result;
    }

    public async Task<TradePriceCheckResult> FetchMoreAsync(
        TradePriceCheckResult current,
        string poeSessId,
        CancellationToken ct = default)
    {
        if (current == null || !current.HasMore || string.IsNullOrWhiteSpace(current.SearchId))
            return current!;

        var nextIds = current.AllResultIds.Skip(current.FetchedCount).Take(10).ToList();
        if (nextIds.Count == 0)
            return current;

        var more = await FetchBatchAsync(nextIds, current.SearchId, poeSessId, ct);
        current.Listings.AddRange(more);
        current.FetchedCount += nextIds.Count;
        ComputeStatisticsAndHistogram(current);
        return current;
    }

    private async Task<List<TradeListingRow>> FetchBatchAsync(
        IReadOnlyList<string> ids,
        string searchId,
        string poeSessId,
        CancellationToken ct)
    {
        if (ids.Count == 0)
            return new List<TradeListingRow>();

        var lim = RateGovernor.EvaluateDelay("trade-fetch-request-limit");
        if (lim.IsBlocked)
            return new List<TradeListingRow>();
        if (lim.SuggestedWait > TimeSpan.Zero)
            await Task.Delay(lim.SuggestedWait, ct);

        var joined = string.Join(",", ids);
        var url = $"https://www.pathofexile.com/api/trade2/fetch/{joined}?query={Uri.EscapeDataString(searchId)}&realm=poe2";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        AttachSessionCookie(req, poeSessId);

        using var resp = await _http.SendAsync(req, ct);
        RateGovernor.RecordResponse(resp, "trade-fetch-request-limit");
        if (!resp.IsSuccessStatusCode)
            return new List<TradeListingRow>();

        var body = await resp.Content.ReadAsStringAsync(ct);
        return ParseFetchListingsJson(body);
    }

    internal List<TradeListingRow> ParseFetchListingsJson(string json)
    {
        var list = new List<TradeListingRow>();
        if (string.IsNullOrWhiteSpace(json))
            return list;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("result", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return list;

        var now = DateTime.UtcNow;
        foreach (var entry in arr.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;

            var listingId = entry.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? string.Empty) : string.Empty;
            if (!entry.TryGetProperty("listing", out var lst) || lst.ValueKind != JsonValueKind.Object)
                continue;

            double amount = 0;
            var curId = string.Empty;
            if (lst.TryGetProperty("price", out var priceObj) && priceObj.ValueKind == JsonValueKind.Object)
            {
                if (priceObj.TryGetProperty("amount", out var amEl) && amEl.TryGetDouble(out var av))
                    amount = av;
                if (priceObj.TryGetProperty("currency", out var curEl))
                    curId = curEl.GetString() ?? string.Empty;
            }

            if (amount <= 0 || string.IsNullOrEmpty(curId))
                continue;

            var method = lst.TryGetProperty("method", out var mEl) ? (mEl.GetString() ?? string.Empty) : string.Empty;
            var isInstant = method.Equals("psapi", StringComparison.OrdinalIgnoreCase);
            var fee = lst.TryGetProperty("fee", out var feeEl) && feeEl.TryGetInt32(out var feeVal) ? feeVal : 0;

            var indexedUtc = now;
            if (lst.TryGetProperty("indexed", out var idxEl) &&
                DateTime.TryParse(idxEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var parsedDt))
            {
                indexedUtc = parsedDt;
            }

            var accountName = string.Empty;
            if (lst.TryGetProperty("account", out var accEl) && accEl.TryGetProperty("name", out var accN))
                accountName = accN.GetString() ?? string.Empty;

            var ilvl = 0;
            var quality = 0;
            var corrupted = false;
            var mods = new List<string>();

            if (entry.TryGetProperty("item", out var itemObj) && itemObj.ValueKind == JsonValueKind.Object)
            {
                if (itemObj.TryGetProperty("ilvl", out var ilEl) && ilEl.TryGetInt32(out var iv))
                    ilvl = iv;
                if (itemObj.TryGetProperty("corrupted", out var cEl) && cEl.ValueKind == JsonValueKind.True)
                    corrupted = true;

                if (itemObj.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in props.EnumerateArray())
                    {
                        var pName = p.TryGetProperty("name", out var pn) ? pn.GetString() : null;
                        if (string.Equals(pName, "Quality", StringComparison.OrdinalIgnoreCase) &&
                            p.TryGetProperty("values", out var pVals) &&
                            pVals.ValueKind == JsonValueKind.Array &&
                            pVals.GetArrayLength() > 0)
                        {
                            var qStr = pVals[0][0].GetString() ?? string.Empty;
                            if (int.TryParse(qStr.Trim('+', '%', ' '), out var qv))
                                quality = qv;
                        }
                    }
                }

                var itemSocketsCount = 0;
                if (itemObj.TryGetProperty("sockets", out var sockArr) && sockArr.ValueKind == JsonValueKind.Array)
                    itemSocketsCount = sockArr.GetArrayLength();

                var headerBadges = new List<string>(4);
                if (itemSocketsCount >= 2)
                    headerBadges.Add($"{itemSocketsCount}S");

                if (itemObj.TryGetProperty("extended", out var extObj) && extObj.ValueKind == JsonValueKind.Object)
                {
                    var extDps = extObj.TryGetProperty("dps", out var dpsEl) && dpsEl.TryGetDouble(out var dv) ? dv : 0.0;
                    var extPdps = extObj.TryGetProperty("pdps", out var pdpsEl) && pdpsEl.TryGetDouble(out var pdv) ? pdv : 0.0;
                    var extEdps = extObj.TryGetProperty("edps", out var edpsEl) && edpsEl.TryGetDouble(out var edv) ? edv : 0.0;
                    if (extDps > 0.5)
                    {
                        headerBadges.Add($"DPS {extDps:0.#}");
                        if (extPdps > 0.5) headerBadges.Add($"pDPS {extPdps:0.#}");
                        if (extEdps > 0.5) headerBadges.Add($"eDPS {extEdps:0.#}");
                    }
                }

                if (headerBadges.Count > 0)
                    mods.Add($"[{string.Join(" · ", headerBadges)}]");

                // PoE 2 returns mods as JSON objects with "description" (and [Key|Display] links) OR plain strings!
                foreach (var modArrayName in new[] { "runeMods", "enchantMods", "implicitMods", "fracturedMods", "desecratedMods", "explicitMods" })
                {
                    if (itemObj.TryGetProperty(modArrayName, out var modArr))
                        mods.AddRange(ExtractModStrings(modArr));
                }
            }

            var curMeta = _metadata.GetCurrencyInfo(curId);
            var exEq = _ninja.ConvertToExalted(amount, curId);
            var exPerDiv = Math.Max(1.0, _ninja.Snapshot.ExaltedPerDivine);

            list.Add(new TradeListingRow
            {
                ListingId = listingId,
                PriceAmount = amount,
                CurrencyId = curId,
                CurrencyLabel = curMeta?.Text ?? curId,
                CurrencyIconUrl = curMeta?.ImageUrl,
                ExaltedEquivalent = exEq,
                DivineEquivalent = exEq / exPerDiv,
                IsInstantBuyout = isInstant,
                GoldFee = fee,
                SellerAccount = accountName,
                IndexedUtc = indexedUtc,
                AgeText = FormatAge(now - indexedUtc),
                ItemLevel = ilvl,
                Quality = quality,
                Corrupted = corrupted,
                ModLines = mods
            });
        }

        return list;
    }

    internal static List<string> ExtractModStrings(JsonElement arrayElem)
    {
        var result = new List<string>();
        if (arrayElem.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var el in arrayElem.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                    result.Add(StatTextNormalizer.StripPoe2Markup(s));
            }
            else if (el.ValueKind == JsonValueKind.Object &&
                     el.TryGetProperty("description", out var descEl) &&
                     descEl.ValueKind == JsonValueKind.String)
            {
                var desc = descEl.GetString();
                if (!string.IsNullOrWhiteSpace(desc))
                    result.Add(StatTextNormalizer.StripPoe2Markup(desc));
            }
        }
        return result;
    }

    private void ComputeStatisticsAndHistogram(TradePriceCheckResult res)
    {
        res.Histogram.Clear();
        if (res.Listings.Count == 0)
        {
            res.FloorSummary = res.TotalMatches == 0 ? "Лоты не найдены" : "Нет цен";
            res.MedianSummary = "—";
            res.ConfidenceNote = res.TotalMatches == 0 ? "Попробуй снять 1-2 мода или ослабить роллы" : string.Empty;
            return;
        }

        var exPerDiv = Math.Max(1.0, _ninja.Snapshot.ExaltedPerDivine);
        var sortedEx = res.Listings.Select(x => x.ExaltedEquivalent).OrderBy(x => x).ToList();
        var medianEx = sortedEx[sortedEx.Count / 2];

        // Flag suspicious bottom price-fixing outliers when enough samples exist
        for (var i = 0; i < res.Listings.Count; i++)
        {
            var row = res.Listings[i];
            row.IsPriceFixOutlier = i < 3 &&
                                    res.Listings.Count >= 6 &&
                                    medianEx >= 3.0 &&
                                    row.ExaltedEquivalent < medianEx * 0.38;
        }

        var cleanRows = res.Listings.Where(r => !r.IsPriceFixOutlier).ToList();
        if (cleanRows.Count == 0)
            cleanRows = res.Listings;

        var floorRow = cleanRows[0];
        res.FloorSummary = FormatPriceWithApproxDiv(floorRow.ExaltedEquivalent, exPerDiv, floorRow);
        res.MedianSummary = $"Медиана: {FormatExOrDiv(medianEx, exPerDiv)}";

        var instantCount = res.Listings.Count(r => r.IsInstantBuyout);
        res.ConfidenceNote = $"Найдено: {res.TotalMatches} (Instant ⚡ {instantCount}/{res.Listings.Count})";

        // Cluster top 5 common price labels
        var groups = res.Listings
            .GroupBy(l => l.PriceDisplay)
            .Select(g => new { Label = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .Take(5)
            .ToList();

        var maxGroupCount = Math.Max(1, groups.Max(g => g.Count));
        foreach (var g in groups)
        {
            res.Histogram.Add(new PriceBucket
            {
                Label = g.Label,
                Count = g.Count,
                ShareRatio = (double)g.Count / maxGroupCount
            });
        }
    }

    private static string FormatPriceWithApproxDiv(double exEq, double exPerDiv, TradeListingRow floorRow)
    {
        if (exEq >= exPerDiv * 0.9)
            return $"{floorRow.PriceDisplay} (≈ {exEq / exPerDiv:0.##} div)";
        return $"{floorRow.PriceDisplay}";
    }

    private static string FormatExOrDiv(double exEq, double exPerDiv)
    {
        if (exEq >= exPerDiv * 0.9)
            return $"{exEq / exPerDiv:0.##} div ({exEq:0.#} ex)";
        return $"{exEq:0.#} ex";
    }

    private static string FormatAge(TimeSpan age)
    {
        if (age.TotalMinutes < 1) return "только что";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}м";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}ч";
        return $"{(int)age.TotalDays}д";
    }

    private static void AttachSessionCookie(HttpRequestMessage req, string poeSessId)
    {
        if (!string.IsNullOrWhiteSpace(poeSessId))
            req.Headers.Add("Cookie", $"POESESSID={poeSessId.Trim()}");
    }

    private bool TryGetCached(string key, out TradePriceCheckResult result)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var entry))
            {
                if (DateTimeOffset.UtcNow - entry.CreatedUtc <= CacheTtl)
                {
                    result = entry.Result;
                    return true;
                }
                _cache.Remove(key);
                _lruOrder.Remove(key);
            }
        }
        result = null!;
        return false;
    }

    private void PutCached(string key, TradePriceCheckResult result)
    {
        if (!string.IsNullOrEmpty(result.ErrorMessage))
            return;

        lock (_cacheLock)
        {
            if (_cache.ContainsKey(key))
                _lruOrder.Remove(key);

            _cache[key] = new LruCacheEntry
            {
                CreatedUtc = DateTimeOffset.UtcNow,
                Result = result
            };
            _lruOrder.AddFirst(key);

            while (_lruOrder.Count > MaxCacheEntries && _lruOrder.Last is { } last)
            {
                _cache.Remove(last.Value);
                _lruOrder.RemoveLast();
            }
        }
    }

    private static string Truncate(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= max ? text : text[..max] + "...";
    }

    public string BuildExchangeRequestJson(
        string wantTag,
        IReadOnlyList<string> haveCurrencies,
        string statusOption = "online",
        int? minimumStock = null)
    {
        var normalizedStatus = NormalizeExchangeStatus(statusOption);
        var filteredHave = (haveCurrencies ?? Array.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c) && !c.Equals(wantTag, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var query = new Dictionary<string, object?>
        {
            ["status"] = new Dictionary<string, object?> { ["option"] = normalizedStatus },
            ["have"] = filteredHave,
            ["want"] = new[] { wantTag }
        };

        if (minimumStock is > 1)
            query["minimum"] = minimumStock.Value;

        var payload = new Dictionary<string, object?>
        {
            ["engine"] = "new",
            ["query"] = query,
            ["sort"] = new Dictionary<string, object?> { ["have"] = "asc" }
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
    }

    public ExchangeCurrencyBucket ParseExchangeResponseJson(string json, string haveCurrency) =>
        ParseExchangeResponseJson(json, haveCurrency, out _, out _);

    internal ExchangeCurrencyBucket ParseExchangeResponseJson(
        string json,
        string haveCurrency,
        out string searchId,
        out int total)
    {
        searchId = string.Empty;
        total = 0;

        var curLabel = _metadata.GetCurrencyInfo(haveCurrency)?.Text ?? FormatExchangeCurrencyLabel(haveCurrency);
        var offers = new List<ExchangeOfferRow>();

        if (string.IsNullOrWhiteSpace(json))
            return new ExchangeCurrencyBucket { CurrencyId = haveCurrency, CurrencyLabel = curLabel, TotalOffers = 0, Offers = offers };

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("id", out var idEl))
            searchId = idEl.GetString() ?? string.Empty;
        if (root.TryGetProperty("total", out var totEl) && totEl.TryGetInt32(out var tv))
            total = tv;

        if (!root.TryGetProperty("result", out var resultObj) || resultObj.ValueKind != JsonValueKind.Object)
            return new ExchangeCurrencyBucket { CurrencyId = haveCurrency, CurrencyLabel = curLabel, TotalOffers = total, Offers = offers };

        var now = DateTime.UtcNow;
        var parsedEntries = 0;
        foreach (var prop in resultObj.EnumerateObject())
        {
            var entry = prop.Value;
            if (entry.ValueKind != JsonValueKind.Object)
                continue;

            var listingId = entry.TryGetProperty("id", out var eid) ? (eid.GetString() ?? prop.Name) : prop.Name;
            if (!entry.TryGetProperty("listing", out var lst) || lst.ValueKind != JsonValueKind.Object)
                continue;

            if (!lst.TryGetProperty("offers", out var offersArr) ||
                offersArr.ValueKind != JsonValueKind.Array ||
                offersArr.GetArrayLength() == 0)
            {
                continue;
            }

            parsedEntries++;
            var offer0 = offersArr[0];
            if (!offer0.TryGetProperty("exchange", out var exchObj) ||
                !offer0.TryGetProperty("item", out var itemObj))
            {
                continue;
            }

            var offerCur = exchObj.TryGetProperty("currency", out var curEl) ? (curEl.GetString() ?? string.Empty) : string.Empty;
            if (!string.IsNullOrWhiteSpace(haveCurrency) &&
                !offerCur.Equals(haveCurrency, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var exchangeAmt = exchObj.TryGetProperty("amount", out var exAmtEl) && exAmtEl.TryGetDouble(out var eav) ? eav : 0.0;
            var itemAmt = itemObj.TryGetProperty("amount", out var itAmtEl) && itAmtEl.TryGetDouble(out var iav) ? iav : 0.0;
            var stock = itemObj.TryGetProperty("stock", out var stEl) && stEl.TryGetInt32(out var sv) ? sv : 0;
            if (exchangeAmt <= 0 || itemAmt <= 0)
                continue;

            var indexedUtc = now;
            if (lst.TryGetProperty("indexed", out var idxEl) &&
                DateTime.TryParse(idxEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var dt))
            {
                indexedUtc = dt;
            }

            var accName = string.Empty;
            var accIgn = string.Empty;
            var accStatus = "offline";
            if (lst.TryGetProperty("account", out var accEl) && accEl.ValueKind == JsonValueKind.Object)
            {
                if (accEl.TryGetProperty("name", out var an)) accName = an.GetString() ?? string.Empty;
                if (accEl.TryGetProperty("lastCharacterName", out var lcn)) accIgn = lcn.GetString() ?? string.Empty;
                if (accEl.TryGetProperty("online", out var onEl) && onEl.ValueKind == JsonValueKind.Object)
                {
                    var stStr = onEl.TryGetProperty("status", out var sEl) ? sEl.GetString() : null;
                    accStatus = string.Equals(stStr, "afk", StringComparison.OrdinalIgnoreCase) ? "afk" : "online";
                }
            }

            var unitPrice = exchangeAmt / itemAmt;
            var fulfillable = (int)Math.Floor(stock / itemAmt);

            offers.Add(new ExchangeOfferRow
            {
                ListingId = listingId,
                HaveCurrency = string.IsNullOrEmpty(offerCur) ? haveCurrency : offerCur,
                ExchangeAmount = exchangeAmt,
                ItemAmount = itemAmt,
                UnitPrice = unitPrice,
                Stock = stock,
                FulfillableCount = fulfillable,
                SellerAccount = accName,
                SellerIgn = accIgn,
                AccountStatus = accStatus,
                AgeText = FormatAge(now - indexedUtc),
                IsStockLow = stock < itemAmt
            });
        }

        var topOffers = offers
            .OrderBy(o => o.UnitPrice)
            .Take(10)
            .ToList();

        var bucketTotal = parsedEntries > offers.Count
            ? offers.Count
            : (total > 0 ? total : offers.Count);

        return new ExchangeCurrencyBucket
        {
            CurrencyId = haveCurrency,
            CurrencyLabel = curLabel,
            TotalOffers = bucketTotal,
            Offers = topOffers
        };
    }

    public async Task<TradeExchangeResult> SearchExchangeAsync(
        string wantTag,
        string league,
        string statusOption = "online",
        int? minimumStock = null,
        string poeSessId = "",
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(wantTag))
        {
            return new TradeExchangeResult
            {
                WantTag = wantTag ?? string.Empty,
                ErrorMessage = "Не задан StaticTradeTag для Exchange"
            };
        }

        var normalizedStatus = NormalizeExchangeStatus(statusOption);
        var cacheKey = $"{league}|{wantTag}|{normalizedStatus}|{minimumStock ?? 1}";
        if (TryGetCachedExchange(cacheKey, out var cached))
        {
            return new TradeExchangeResult
            {
                SearchId = cached.SearchId,
                TradeUrl = cached.TradeUrl,
                WantTag = cached.WantTag,
                ExaltedBucket = cached.ExaltedBucket,
                ChaosBucket = cached.ChaosBucket,
                DivineBucket = cached.DivineBucket,
                FromCache = true,
                ElapsedMs = 0
            };
        }

        var limit = RateGovernor.EvaluateDelay("trade-exchange-request-limit");
        if (limit.IsBlocked)
        {
            return new TradeExchangeResult
            {
                WantTag = wantTag,
                IsRateLimited = true,
                RetryAfterSeconds = limit.SuggestedWait.TotalSeconds,
                ErrorMessage = limit.Summary,
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        if (limit.SuggestedWait > TimeSpan.Zero)
            await Task.Delay(limit.SuggestedWait, ct);

        var targetCurrencies = new[] { "exalted", "chaos", "divine" }
            .Where(c => !c.Equals(wantTag, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var reqJson = BuildExchangeRequestJson(wantTag, targetCurrencies, normalizedStatus, minimumStock);
        var leagueEsc = Uri.EscapeDataString(league);
        var endpoint = $"https://www.pathofexile.com/api/trade2/exchange/poe2/{leagueEsc}";

        using var reqMsg = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(reqJson, Encoding.UTF8, "application/json")
        };
        AttachSessionCookie(reqMsg, poeSessId);

        using var resp = await _http.SendAsync(reqMsg, ct);
        RateGovernor.RecordResponse(resp, "trade-exchange-request-limit");

        if ((int)resp.StatusCode == 429)
        {
            var statusAfter = RateGovernor.EvaluateDelay("trade-exchange-request-limit");
            return new TradeExchangeResult
            {
                WantTag = wantTag,
                IsRateLimited = true,
                RetryAfterSeconds = Math.Max(5.0, statusAfter.SuggestedWait.TotalSeconds),
                ErrorMessage = $"HTTP 429 от GGG Exchange — пауза {Math.Max(5.0, statusAfter.SuggestedWait.TotalSeconds):F0}с",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        if (!resp.IsSuccessStatusCode)
        {
            var errText = await resp.Content.ReadAsStringAsync(ct);
            return new TradeExchangeResult
            {
                WantTag = wantTag,
                ErrorMessage = $"Trade2 Exchange {(int)resp.StatusCode}: {Truncate(errText, 140)}",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        var body = await resp.Content.ReadAsStringAsync(ct);
        var buckets = new Dictionary<string, ExchangeCurrencyBucket>(StringComparer.OrdinalIgnoreCase);
        var searchId = string.Empty;

        foreach (var cur in targetCurrencies)
        {
            var b = ParseExchangeResponseJson(body, cur, out var sid, out _);
            if (string.IsNullOrEmpty(searchId) && !string.IsNullOrEmpty(sid))
                searchId = sid;
            buckets[cur] = b;
        }

        var tradeUrl = string.IsNullOrEmpty(searchId)
            ? $"https://www.pathofexile.com/trade2/exchange/poe2/{leagueEsc}"
            : $"https://www.pathofexile.com/trade2/exchange/poe2/{leagueEsc}/{searchId}";

        var result = new TradeExchangeResult
        {
            SearchId = searchId,
            TradeUrl = tradeUrl,
            WantTag = wantTag,
            ExaltedBucket = buckets.GetValueOrDefault("exalted"),
            ChaosBucket = buckets.GetValueOrDefault("chaos"),
            DivineBucket = buckets.GetValueOrDefault("divine"),
            ElapsedMs = sw.ElapsedMilliseconds
        };

        PutCachedExchange(cacheKey, result);
        return result;
    }

    private static string NormalizeExchangeStatus(string? statusOption) =>
        statusOption?.Trim().ToLowerInvariant() switch
        {
            "any" => "any",
            _ => "online"
        };

    private static string FormatExchangeCurrencyLabel(string currencyId) =>
        currencyId.ToLowerInvariant() switch
        {
            "exalted" => "Exalted Orb",
            "chaos" => "Chaos Orb",
            "divine" => "Divine Orb",
            _ => currencyId
        };

    private bool TryGetCachedExchange(string key, out TradeExchangeResult result)
    {
        lock (_cacheLock)
        {
            if (_exchangeCache.TryGetValue(key, out var entry))
            {
                if (DateTimeOffset.UtcNow - entry.CreatedUtc <= CacheTtl)
                {
                    result = entry.Result;
                    return true;
                }
                _exchangeCache.Remove(key);
                _exchangeLruOrder.Remove(key);
            }
        }
        result = null!;
        return false;
    }

    private void PutCachedExchange(string key, TradeExchangeResult result)
    {
        if (!string.IsNullOrEmpty(result.ErrorMessage))
            return;

        lock (_cacheLock)
        {
            if (_exchangeCache.ContainsKey(key))
                _exchangeLruOrder.Remove(key);

            _exchangeCache[key] = new ExchangeLruCacheEntry
            {
                CreatedUtc = DateTimeOffset.UtcNow,
                Result = result
            };
            _exchangeLruOrder.AddFirst(key);

            while (_exchangeLruOrder.Count > MaxCacheEntries && _exchangeLruOrder.Last is { } last)
            {
                _exchangeCache.Remove(last.Value);
                _exchangeLruOrder.RemoveLast();
            }
        }
    }
}
