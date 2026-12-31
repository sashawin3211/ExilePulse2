using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;

namespace ExilePulse2.Core.Services;

public sealed class TradeMetadataService
{
    public const string DefaultUserAgent = "ExilePulse2/1.0 (Desktop Overlay Price Checker)";

    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly object _indexLock = new();

    private Dictionary<(string Group, string Skeleton), List<StatDefinition>> _statsByGroupSkeleton = new();
    private Dictionary<string, List<StatDefinition>> _statsBySkeleton = new(StringComparer.Ordinal);
    private Dictionary<string, StatDefinition> _statsById = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, StaticCurrencyEntry> _currencyById = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _currencyIdByText = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _ruToEnBase = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _ruToEnUnique = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _knownEnBasesByLenDesc = new();
    private List<string> _knownRuBasesByLenDesc = new();
    private List<string> _knownGemNamesByLenDesc = new();

    public IReadOnlyList<LeagueInfo> Leagues { get; private set; } = Array.Empty<LeagueInfo>();
    public IReadOnlyList<string> KnownGemNames
    {
        get { lock (_indexLock) return _knownGemNamesByLenDesc; }
    }
    public bool IsLoaded { get; private set; }
    public string StatusSummary { get; private set; } = "Ожидание инициализации...";
    public int StatCount => _statsById.Count;

    public TradeMetadataService(string cacheDir, HttpClient? httpClient = null)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(_cacheDir);
        _http = httpClient ?? CreateSharedHttpClient();
    }

    public static HttpClient CreateSharedHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(DefaultUserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    public async Task InitializeAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        // Run all file I/O and 18,000+ stat index construction on the thread pool so the WPF UI thread never stalls
        await Task.Run(async () =>
        {
            var ttl = TimeSpan.FromHours(12);

            var leaguesJson = await LoadOrFetchAsync("leagues_en.json", "https://www.pathofexile.com/api/trade2/data/leagues", ttl, forceRefresh, ct).ConfigureAwait(false);
            var statsEnJson = await LoadOrFetchAsync("stats_en.json", "https://www.pathofexile.com/api/trade2/data/stats", ttl, forceRefresh, ct).ConfigureAwait(false);
            var itemsEnJson = await LoadOrFetchAsync("items_en.json", "https://www.pathofexile.com/api/trade2/data/items", ttl, forceRefresh, ct).ConfigureAwait(false);
            var staticEnJson = await LoadOrFetchAsync("static_en.json", "https://www.pathofexile.com/api/trade2/data/static", ttl, forceRefresh, ct).ConfigureAwait(false);

            // Russian metadata for RU PoE 2 clients (best-effort)
            string statsRuJson = string.Empty;
            string itemsRuJson = string.Empty;
            try
            {
                statsRuJson = await LoadOrFetchAsync("stats_ru.json", "https://ru.pathofexile.com/api/trade2/data/stats", ttl, forceRefresh, ct).ConfigureAwait(false);
                itemsRuJson = await LoadOrFetchAsync("items_ru.json", "https://ru.pathofexile.com/api/trade2/data/items", ttl, forceRefresh, ct).ConfigureAwait(false);
            }
            catch
            {
                // Keep EN-only if RU domain is unreachable
            }

            BuildIndexes(leaguesJson, statsEnJson, statsRuJson, itemsEnJson, itemsRuJson, staticEnJson);
            IsLoaded = _statsById.Count > 0;
            StatusSummary = $"Статов: {_statsById.Count} | Лиг: {Leagues.Count}";
        }, ct).ConfigureAwait(false);
    }

    private async Task<string> LoadOrFetchAsync(string fileName, string url, TimeSpan ttl, bool forceRefresh, CancellationToken ct)
    {
        var path = Path.Combine(_cacheDir, fileName);
        if (!forceRefresh && File.Exists(path))
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
            if (age < ttl)
                return await File.ReadAllTextAsync(path, ct);
        }

        try
        {
            using var resp = await _http.GetAsync(url, ct);
            resp.EnsureSuccessStatusCode();
            var content = await resp.Content.ReadAsStringAsync(ct);
            await File.WriteAllTextAsync(path, content, ct);
            return content;
        }
        catch when (File.Exists(path))
        {
            // Offline/rate-limited fallback to stale cache
            return await File.ReadAllTextAsync(path, ct);
        }
    }

    private void BuildIndexes(
        string leaguesJson,
        string statsEnJson,
        string statsRuJson,
        string itemsEnJson,
        string itemsRuJson,
        string staticEnJson)
    {
        var leagues = ParseLeagues(leaguesJson);
        var byId = new Dictionary<string, StatDefinition>(StringComparer.OrdinalIgnoreCase);
        var byGroupSkel = new Dictionary<(string Group, string Skeleton), List<StatDefinition>>();
        var bySkel = new Dictionary<string, List<StatDefinition>>(StringComparer.Ordinal);

        void IndexStatsJson(string json, bool preferOverwriteById)
        {
            if (string.IsNullOrWhiteSpace(json))
                return;

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("result", out var groups) || groups.ValueKind != JsonValueKind.Array)
                return;

            foreach (var grp in groups.EnumerateArray())
            {
                var grpId = grp.TryGetProperty("id", out var gi) ? (gi.GetString() ?? "explicit") : "explicit";
                if (!grp.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var ent in entries.EnumerateArray())
                {
                    var id = ent.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                    var text = ent.TryGetProperty("text", out var txtEl) ? txtEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(text))
                        continue;

                    var hasOpt = ent.TryGetProperty("option", out var optEl) && optEl.ValueKind == JsonValueKind.Object;
                    var scopeTag = ExtractScopeTag(id, text);
                    var better = DetectStatBetterDirection(id, text);
                    if (byId.TryGetValue(id, out var existingDef))
                    {
                        if (scopeTag == StatScopeTag.None)
                            scopeTag = existingDef.ScopeTag;
                        if (better == StatBetterDirection.PositiveRoll && existingDef.Better != StatBetterDirection.PositiveRoll)
                            better = existingDef.Better;
                    }

                    var skel = StatTextNormalizer.ToTemplateSkeleton(text);
                    if (string.IsNullOrWhiteSpace(skel))
                        continue;

                    var def = new StatDefinition(id, text, grpId, skel, hasOpt, scopeTag, better);
                    if (preferOverwriteById || !byId.ContainsKey(id))
                        byId[id] = def;

                    var grpLower = grpId.ToLowerInvariant();
                    IndexWithGrammarVariants(byGroupSkel, bySkel, grpLower, skel, def);

                    // Index clipped text without PoE 2 trade-only suffixes like "(Local)" / "(На предмете)" / "(Jewel)"
                    var strippedScopeText = StripStatScopeSuffix(text);
                    if (!string.Equals(strippedScopeText, text, StringComparison.Ordinal))
                    {
                        var skelStripped = StatTextNormalizer.ToTemplateSkeleton(strippedScopeText);
                        if (!string.IsNullOrWhiteSpace(skelStripped))
                            IndexWithGrammarVariants(byGroupSkel, bySkel, grpLower, skelStripped, def);
                    }

                    // Handle multiline templates by indexing full normalized lines cleanly too
                    if (text.Contains('\n'))
                    {
                        var singleLine = Regex.Replace(text, @"\s+", " ");
                        var skelSingle = StatTextNormalizer.ToTemplateSkeleton(singleLine);
                        if (!string.IsNullOrWhiteSpace(skelSingle) && skelSingle != skel)
                            IndexWithGrammarVariants(byGroupSkel, bySkel, grpLower, skelSingle, def);

                        var singleStripped = StripStatScopeSuffix(singleLine);
                        if (!string.Equals(singleStripped, singleLine, StringComparison.Ordinal))
                        {
                            var skelSingleStripped = StatTextNormalizer.ToTemplateSkeleton(singleStripped);
                            if (!string.IsNullOrWhiteSpace(skelSingleStripped))
                                IndexWithGrammarVariants(byGroupSkel, bySkel, grpLower, skelSingleStripped, def);
                        }
                    }
                }
            }
        }

        IndexStatsJson(statsEnJson, preferOverwriteById: true);
        IndexStatsJson(statsRuJson, preferOverwriteById: false);

        var (enBases, ruBases, gemNames, ruToEnBase, ruToEnUnique) = ParseItemsAndTranslations(itemsEnJson, itemsRuJson);
        var (currencyMap, currencyIdByText) = ParseStaticCurrencies(staticEnJson);

        lock (_indexLock)
        {
            Leagues = leagues;
            _statsById = byId;
            _statsByGroupSkeleton = byGroupSkel;
            _statsBySkeleton = bySkel;
            _knownEnBasesByLenDesc = enBases;
            _knownRuBasesByLenDesc = ruBases;
            _knownGemNamesByLenDesc = gemNames;
            _ruToEnBase = ruToEnBase;
            _ruToEnUnique = ruToEnUnique;
            _currencyById = currencyMap;
            _currencyIdByText = currencyIdByText;
        }
    }

    public StatDefinition? GetStatById(string id)
    {
        lock (_indexLock)
            return _statsById.TryGetValue(id, out var d) ? d : null;
    }

    public StatDefinition? MatchMod(string skeleton, ModDomain domain, string? tradeCategory = null)
    {
        var candidates = MatchModCandidates(skeleton, domain, tradeCategory, itemHint: null);
        return candidates.Count > 0 ? candidates[0] : null;
    }

    public IReadOnlyList<StatDefinition> MatchModCandidates(
        string skeleton,
        ModDomain domain,
        string? tradeCategory = null,
        string? itemHint = null)
    {
        if (string.IsNullOrWhiteSpace(skeleton))
            return Array.Empty<StatDefinition>();

        var group = DomainToGroup(domain);
        lock (_indexLock)
        {
            if (_statsByGroupSkeleton.TryGetValue((group, skeleton), out var list) && list.Count > 0)
                return SelectTopCandidates(list, tradeCategory, itemHint);

            // For rune augments, try stripping "bonded: " prefix if player has plain rune mod or vice versa
            if (domain == ModDomain.Rune && skeleton.StartsWith("bonded: ", StringComparison.Ordinal))
            {
                var stripped = skeleton["bonded: ".Length..];
                if (_statsByGroupSkeleton.TryGetValue(("rune", stripped), out var list2) && list2.Count > 0)
                    return SelectTopCandidates(list2, tradeCategory, itemHint);
            }

            // Plural/singular/"an additional" <-> "# additional" normalization fallback for Tablet / Map / Equipment mods
            foreach (var variant in ExpandSkeletonGrammarVariants(skeleton))
            {
                if (_statsByGroupSkeleton.TryGetValue((group, variant), out var varList) && varList.Count > 0)
                    return SelectTopCandidates(varList, tradeCategory, itemHint);
            }

            // On Tablets / Waystones / Logbooks, some tooltips omit trailing " in map" / " на карте" while GGG stats_en/ru includes it
            if (tradeCategory is "map.tablet" or "map.waystone" or "map.logbook")
            {
                if (!skeleton.EndsWith(" in map", StringComparison.Ordinal) && !skeleton.Any(c => c >= 'а' && c <= 'я'))
                {
                    foreach (var variant in ExpandSkeletonGrammarVariants(skeleton + " in map"))
                    {
                        if (_statsByGroupSkeleton.TryGetValue((group, variant), out var mapList) && mapList.Count > 0)
                            return SelectTopCandidates(mapList, tradeCategory, itemHint);
                    }
                }
                else if (skeleton.Any(c => c >= 'а' && c <= 'я') && !skeleton.Contains("на карте", StringComparison.Ordinal))
                {
                    foreach (var variant in ExpandSkeletonGrammarVariants(skeleton + " на карте"))
                    {
                        if (_statsByGroupSkeleton.TryGetValue((group, variant), out var mapRuList) && mapRuList.Count > 0)
                            return SelectTopCandidates(mapRuList, tradeCategory, itemHint);
                    }
                }
            }

            // Strict domain contract: Explicit NEVER falls back to implicit, enchant, rune, or skill!
            return Array.Empty<StatDefinition>();
        }
    }

    public StatDefinition? MatchModWithNegation(
        string skeleton,
        ModDomain domain,
        out bool isNegated,
        string? tradeCategory = null)
    {
        var candidates = MatchModCandidatesWithNegation(skeleton, domain, out isNegated, tradeCategory, itemHint: null);
        return candidates.Count > 0 ? candidates[0] : null;
    }

    public IReadOnlyList<StatDefinition> MatchModCandidatesWithNegation(
        string skeleton,
        ModDomain domain,
        out bool isNegated,
        string? tradeCategory = null,
        string? itemHint = null)
    {
        isNegated = false;
        var direct = MatchModCandidates(skeleton, domain, tradeCategory, itemHint);
        if (direct.Count > 0)
            return direct;

        foreach (var negVariant in GetNegationFallbackVariants(skeleton))
        {
            var matched = MatchModCandidates(negVariant, domain, tradeCategory, itemHint);
            if (matched.Count > 0)
            {
                isNegated = true;
                return matched;
            }
        }

        return Array.Empty<StatDefinition>();
    }

    private static IEnumerable<string> GetNegationFallbackVariants(string skeleton)
    {
        if (string.IsNullOrWhiteSpace(skeleton))
            yield break;

        // EN antonym negation pairs (e.g. "#% reduced Attribute Requirements" <-> "#% increased Attribute Requirements")
        if (Regex.IsMatch(skeleton, @"\breduced\b"))
            yield return Regex.Replace(skeleton, @"\breduced\b", "increased");
        else if (Regex.IsMatch(skeleton, @"\bincreased\b"))
            yield return Regex.Replace(skeleton, @"\bincreased\b", "reduced");

        if (Regex.IsMatch(skeleton, @"\bless\b"))
            yield return Regex.Replace(skeleton, @"\bless\b", "more");
        else if (Regex.IsMatch(skeleton, @"\bmore\b"))
            yield return Regex.Replace(skeleton, @"\bmore\b", "less");

        if (Regex.IsMatch(skeleton, @"\bslower\b"))
            yield return Regex.Replace(skeleton, @"\bslower\b", "faster");
        else if (Regex.IsMatch(skeleton, @"\bfaster\b"))
            yield return Regex.Replace(skeleton, @"\bfaster\b", "slower");

        if (Regex.IsMatch(skeleton, @"\bdecreased\b"))
            yield return Regex.Replace(skeleton, @"\bdecreased\b", "increased");

        // RU antonym negation pairs
        foreach (var (from, to) in new[]
        {
            ("уменьшение", "увеличение"),
            ("уменьшенн", "увеличенн"),
            ("снижение", "повышение"),
            ("сниженн", "повышенн"),
            ("уменьшается", "увеличивается"),
            ("снижается", "повышается"),
            ("меньше", "больше"),
            ("медленнее", "быстрее")
        })
        {
            if (skeleton.Contains(from, StringComparison.Ordinal))
                yield return skeleton.Replace(from, to, StringComparison.Ordinal);
            else if (skeleton.Contains(to, StringComparison.Ordinal))
                yield return skeleton.Replace(to, from, StringComparison.Ordinal);
        }
    }

    public StatDefinition? GetFracturedCounterpart(StatDefinition? explicitStat, string skeleton, string? tradeCategory = null)
    {
        var explicitList = explicitStat != null ? [explicitStat] : Array.Empty<StatDefinition>();
        var list = GetFracturedCounterpartCandidates(explicitList, skeleton, tradeCategory, itemHint: null);
        return list.Count > 0 ? list[0] : null;
    }

    public IReadOnlyList<StatDefinition> GetFracturedCounterpartCandidates(
        IReadOnlyList<StatDefinition> explicitStats,
        string skeleton,
        string? tradeCategory = null,
        string? itemHint = null)
    {
        lock (_indexLock)
        {
            if (explicitStats.Count > 0)
            {
                var directList = new List<StatDefinition>(explicitStats.Count);
                foreach (var es in explicitStats)
                {
                    if (!es.Id.StartsWith("explicit.", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var fracId = "fractured." + es.Id["explicit.".Length..];
                    if (_statsById.TryGetValue(fracId, out var direct) &&
                        !directList.Any(x => string.Equals(x.Id, direct.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        directList.Add(direct);
                    }
                }

                if (directList.Count > 0)
                    return directList;
            }
        }

        return MatchModCandidates(skeleton, ModDomain.Fractured, tradeCategory, itemHint);
    }

    public string? ResolveStaticTradeTag(string? englishBaseType, string? englishName, int gemOrItemLevel = 0)
    {
        lock (_indexLock)
        {
            if (gemOrItemLevel > 0)
            {
                if (!string.IsNullOrWhiteSpace(englishBaseType) &&
                    _currencyIdByText.TryGetValue($"{englishBaseType.Trim()} (Level {gemOrItemLevel})", out var lvlTag))
                {
                    return lvlTag;
                }

                if (!string.IsNullOrWhiteSpace(englishName) &&
                    _currencyIdByText.TryGetValue($"{englishName.Trim()} (Level {gemOrItemLevel})", out var lvlTag2))
                {
                    return lvlTag2;
                }
            }

            if (!string.IsNullOrWhiteSpace(englishBaseType) &&
                _currencyIdByText.TryGetValue(englishBaseType.Trim(), out var baseTag))
            {
                return baseTag;
            }

            if (!string.IsNullOrWhiteSpace(englishName) &&
                _currencyIdByText.TryGetValue(englishName.Trim(), out var nameTag))
            {
                return nameTag;
            }

            return null;
        }
    }

    public static StatBetterDirection DetectStatBetterDirection(string id, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return StatBetterDirection.PositiveRoll;

        if (id.Equals("item.reload_time", StringComparison.OrdinalIgnoreCase))
            return StatBetterDirection.NegativeRoll;

        var lower = text.ToLowerInvariant();
        if (lower.Contains("dissipates #% faster") ||
            lower.Contains("рассеивается на #% быстрее") ||
            lower.Contains("increased attribute requirements") ||
            lower.Contains("увеличение требований к характеристикам") ||
            lower.Contains("increased charges per use") ||
            lower.Contains("увеличение расхода зарядов") ||
            lower.Contains("increased damage taken") ||
            lower.Contains("увеличение получаемого урона") ||
            lower.Contains("increased merchant prices") ||
            lower.Contains("increased movement speed penalty") ||
            lower.Contains("seconds to cooldown") ||
            lower.Contains("chance to be inflicted with") ||
            lower.Contains("damage from blocked hits") ||
            lower.Contains("costs #% increased tribute") ||
            lower.Contains("повышение стоимости в дани") ||
            lower.Contains("стоит увеличенное на #% количество дани") ||
            lower.Contains("require # additional enemies") ||
            lower.Contains("less recovery rate") ||
            lower.Contains("меньше скорости восстановления") ||
            (lower.Contains("increased duration of ") && lower.Contains(" on you")) ||
            (lower.Contains("reload time") && !lower.Contains("reduced") && !lower.Contains("faster")))
        {
            return StatBetterDirection.NegativeRoll;
        }

        return StatBetterDirection.PositiveRoll;
    }

    private static void IndexWithGrammarVariants(
        Dictionary<(string Group, string Skeleton), List<StatDefinition>> byGroupSkel,
        Dictionary<string, List<StatDefinition>> bySkel,
        string grpLower,
        string skeleton,
        StatDefinition def)
    {
        foreach (var v in ExpandSkeletonGrammarVariants(skeleton))
        {
            AddToListMap(byGroupSkel, (grpLower, v), def);
            AddToListMap(bySkel, v, def);
        }
    }

    private static readonly Regex EnAnAdditionalPhraseRegex = new(
        @"\ban additional ([a-z]+(?:\s+[a-z]+){0,3}?)(?=\s+(?:in|on|to|for|from|when|while|after|before|at|of|with|around|per|that|which)\b|$|[,\.])",
        RegexOptions.Compiled);

    private static readonly Regex EnHashNounPhraseRegex = new(
        @"# ((?:(?:additional|extra|buried|vaal|unearthed|sinister|random|rare|magic|unique|blue|red|green|grasping|wind|cold|fire|chaos|endurance|frenzy|power|cooldown|charm|skill|prefix|suffix|clasped|azmeri|verisium|bloodbound|rogue|summoning|hiveborn)\s+){0,3})([a-z]+)\b",
        RegexOptions.Compiled);

    private static IEnumerable<string> ExpandSkeletonGrammarVariants(string skeleton)
    {
        var yielded = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();

        void Enqueue(string s)
        {
            if (!string.IsNullOrWhiteSpace(s) && yielded.Add(s))
                queue.Enqueue(s);
        }

        Enqueue(skeleton);
        if (skeleton.Contains('ё'))
            Enqueue(skeleton.Replace('ё', 'е'));

        while (queue.Count > 0 && yielded.Count < 24)
        {
            var cur = queue.Dequeue();
            yield return cur;

            // 1. Direct common PoE 2 EN singular <-> plural phrases
            foreach (var (a, b) in EnSingularPluralPairs)
            {
                if (cur.Contains(a, StringComparison.Ordinal))
                    Enqueue(cur.Replace(a, b, StringComparison.Ordinal));
                if (cur.Contains(b, StringComparison.Ordinal))
                    Enqueue(cur.Replace(b, a, StringComparison.Ordinal));
            }

            // 2. "an additional <noun phrase>" -> "# additional <pluralized phrase>" & "# additional <singular phrase>"
            var anMatch = EnAnAdditionalPhraseRegex.Match(cur);
            if (anMatch.Success)
            {
                var phrase = anMatch.Groups[1].Value;
                var pluralPhrase = PluralizeLastEnglishWord(phrase);
                Enqueue(cur[..anMatch.Index] + "# additional " + pluralPhrase + cur[(anMatch.Index + anMatch.Length)..]);
                if (!string.Equals(pluralPhrase, phrase, StringComparison.Ordinal))
                    Enqueue(cur[..anMatch.Index] + "# additional " + phrase + cur[(anMatch.Index + anMatch.Length)..]);
            }

            // 3. "# [adjectives] <noun>" -> singularize & pluralize head noun (e.g. "# additional clasped hand(s)", "# additional arrows" -> "an additional arrow")
            foreach (Match hm in EnHashNounPhraseRegex.Matches(cur))
            {
                var adjs = hm.Groups[1].Value;
                var noun = hm.Groups[2].Value;
                if (noun is "in" or "on" or "to" or "of" or "for" or "per" or "and" or "or" or "with" or "from" or "at" or "by" or "as")
                    continue;

                var plural = PluralizeEnglishNoun(noun);
                var singular = SingularizeEnglishNoun(noun);

                if (!string.Equals(plural, noun, StringComparison.Ordinal))
                    Enqueue(cur[..hm.Index] + "# " + adjs + plural + cur[(hm.Index + hm.Length)..]);
                if (!string.Equals(singular, noun, StringComparison.Ordinal))
                    Enqueue(cur[..hm.Index] + "# " + adjs + singular + cur[(hm.Index + hm.Length)..]);

                if (adjs.StartsWith("additional ", StringComparison.Ordinal))
                {
                    var restAdjs = adjs["additional ".Length..];
                    Enqueue(cur[..hm.Index] + "an additional " + restAdjs + singular + cur[(hm.Index + hm.Length)..]);
                }
            }

            // 4. Russian PoE 2 Tablet / Map / Equipment numeral inflection pairs ("1 раз" -> "# раз" vs "2 раза" -> "# раза", etc.)
            foreach (var (ruA, ruB) in RuInflectionPairs)
            {
                if (cur.Contains(ruA, StringComparison.Ordinal))
                    Enqueue(cur.Replace(ruA, ruB, StringComparison.Ordinal));
                if (cur.Contains(ruB, StringComparison.Ordinal))
                    Enqueue(cur.Replace(ruB, ruA, StringComparison.Ordinal));
            }
        }
    }

    private static string PluralizeLastEnglishWord(string phrase)
    {
        var idx = phrase.LastIndexOf(' ');
        if (idx < 0)
            return PluralizeEnglishNoun(phrase);
        return phrase[..(idx + 1)] + PluralizeEnglishNoun(phrase[(idx + 1)..]);
    }

    private static string PluralizeEnglishNoun(string word)
    {
        if (string.IsNullOrEmpty(word) || word.EndsWith("ss", StringComparison.Ordinal))
            return word.EndsWith("ss", StringComparison.Ordinal) ? word + "es" : word;
        if (word.EndsWith("ies", StringComparison.Ordinal) ||
            word.EndsWith("xes", StringComparison.Ordinal) ||
            word.EndsWith("ches", StringComparison.Ordinal) ||
            word.EndsWith("shes", StringComparison.Ordinal) ||
            word.EndsWith("sses", StringComparison.Ordinal))
            return word;
        if (word.EndsWith('s'))
            return word;
        if (word.EndsWith('y') && word.Length > 2 && !"aeiou".Contains(word[^2]))
            return word[..^1] + "ies";
        if (word.EndsWith('x') || word.EndsWith("ch", StringComparison.Ordinal) || word.EndsWith("sh", StringComparison.Ordinal))
            return word + "es";
        return word + "s";
    }

    private static string SingularizeEnglishNoun(string word)
    {
        if (string.IsNullOrEmpty(word) || word.Length <= 3 || word.EndsWith("ss", StringComparison.Ordinal))
            return word;
        if (word.EndsWith("ies", StringComparison.Ordinal) && word.Length > 4)
            return word[..^3] + "y";
        if (word.EndsWith("sses", StringComparison.Ordinal) ||
            word.EndsWith("xes", StringComparison.Ordinal) ||
            word.EndsWith("ches", StringComparison.Ordinal) ||
            word.EndsWith("shes", StringComparison.Ordinal))
            return word[..^2];
        if (word.EndsWith('s') && !word.EndsWith("us", StringComparison.Ordinal) && !word.EndsWith("is", StringComparison.Ordinal))
            return word[..^1];
        return word;
    }

    private static readonly (string A, string B)[] EnSingularPluralPairs =
    [
        ("use remaining", "uses remaining"),
        ("every second", "every # seconds"),
        ("for # second", "for # seconds"),
        ("past # second", "past # seconds"),
        ("# second ", "# seconds "),
        ("# time ", "# times "),
        ("# metre ", "# metres "),
        ("# prefix modifier allowed", "# prefix modifiers allowed"),
        ("# suffix modifier allowed", "# suffix modifiers allowed"),
        ("a bloodbound feeder", "# bloodbound feeders"),
        ("the first unearthed runic monster will be a rare monster", "the first # unearthed runic monsters will be rare monsters")
    ];

    private static readonly (string A, string B)[] RuInflectionPairs =
    [
        ("дополнительно # раз", "дополнительно # раза"),
        ("дополнительно # раза", "дополнительно # раз(-а)"),
        ("еще # раз", "еще # раза"),
        ("еще # раза", "еще # раз(-а)"),
        ("# реликт ", "# реликта "),
        ("# реликта ", "# реликтов "),
        ("# реликт ", "# реликта(-ов) "),
        ("# реликты ", "# реликт "),
        ("дополнительный алтарь", "дополнительных алтарей: #"),
        ("дополнительную сущность", "дополнительные сущности: #"),
        ("дополнительные сущности: #", "дополнительных сущностей: #"),
        ("дополнительный ларец", "дополнительных ларцов: #"),
        ("дополнительного духа азмири", "дополнительных духов азмири: #"),
        ("дополнительного редкого монстра", "дополнительных редких монстров: #"),
        ("дополнительных редких монстров: #", "# дополнительных редких монстров"),
        ("# дополнительный особый сундук", "дополнительных особых сундуков: #"),
        ("# дополнительный особый сундук", "# дополнительных особых сундука(-ов)"),
        ("# дополнительная группа ", "# дополнительные группы "),
        ("на # секунду", "на # секунды"),
        ("на # секунды", "на # секунд"),
        ("на # секунды", "на # секунд(-ы)"),
        ("дополнительно # секунду", "дополнительно # секунды"),
        ("дополнительно # секунды", "дополнительно # секунд(-ы)"),
        ("выпускают дополнительную стрелу", "выпускают дополнительных стрел: #"),
        ("наложить дополнительное проклятие", "наложить дополнительных проклятий: #")
    ];

    public StatDefinition? MatchModAnyDomain(string skeleton, string? tradeCategory = null)
    {
        if (string.IsNullOrWhiteSpace(skeleton))
            return null;

        lock (_indexLock)
        {
            if (!_statsBySkeleton.TryGetValue(skeleton, out var list) || list.Count == 0)
                return null;

            foreach (var pref in new[] { "explicit", "implicit", "rune", "fractured", "desecrated", "enchant", "crafted", "skill", "sanctum", "pseudo" })
            {
                var groupCandidates = list.Where(s => string.Equals(s.Group, pref, StringComparison.OrdinalIgnoreCase)).ToList();
                if (groupCandidates.Count > 0)
                    return SelectTopCandidates(groupCandidates, tradeCategory, itemHint: null)[0];
            }
            return SelectTopCandidates(list, tradeCategory, itemHint: null)[0];
        }
    }

    private static IReadOnlyList<StatDefinition> SelectTopCandidates(
        IReadOnlyList<StatDefinition> candidates,
        string? tradeCategory,
        string? itemHint)
    {
        if (candidates.Count <= 1)
            return candidates;

        var cat = tradeCategory?.ToLowerInvariant() ?? string.Empty;
        var hasCategory = !string.IsNullOrWhiteSpace(cat);
        var hint = itemHint?.Trim() ?? string.Empty;
        var hasHint = !string.IsNullOrWhiteSpace(hint);
        var hintIsOverseer = hasHint && hint.Contains("Overseer Tablet", StringComparison.OrdinalIgnoreCase);
        var hintIsSandstorm = hasHint && hint.Contains("Sandstorm Visage", StringComparison.OrdinalIgnoreCase);
        var hintIsVestige = hasHint && hint.Contains("Vestige of Darkness", StringComparison.OrdinalIgnoreCase);

        var isWeapon = cat.StartsWith("weapon.", StringComparison.Ordinal);
        var isAttackWeapon = isWeapon && cat is not ("weapon.wand" or "weapon.staff" or "weapon.sceptre");
        var isArmourDefensePiece = cat.StartsWith("armour.", StringComparison.Ordinal) && cat != "armour.quiver";
        var isJewellery = cat.StartsWith("accessory.", StringComparison.Ordinal);
        var isJewel = cat == "jewel";
        var isCharm = cat == "flask.charm";
        var isFlask = cat.StartsWith("flask.", StringComparison.Ordinal) && !isCharm;
        var isTablet = cat == "map.tablet";
        var isMap = cat.StartsWith("map.", StringComparison.Ordinal);

        var scored = new List<(StatDefinition Def, int Score)>(candidates.Count);
        var bestScore = int.MinValue;
        StatDefinition best = candidates[0];

        foreach (var c in candidates)
        {
            var score = 0;

            switch (c.ScopeTag)
            {
                case StatScopeTag.LocalWeapon:
                    score += isAttackWeapon ? 200 : (hasCategory ? -500 : -20);
                    break;
                case StatScopeTag.LocalArmour:
                    score += isArmourDefensePiece ? 200 : (hasCategory ? -500 : -20);
                    break;
                case StatScopeTag.Local:
                    score += (isAttackWeapon || isArmourDefensePiece) ? 150 : (hasCategory ? -500 : -20);
                    break;
                case StatScopeTag.Jewel:
                    score += isJewel ? 200 : (hasCategory ? -400 : -10);
                    break;
                case StatScopeTag.Charm:
                    score += isCharm ? 200 : (hasCategory ? -400 : -10);
                    break;
                case StatScopeTag.Flask:
                    score += isFlask ? 200 : (hasCategory ? -400 : -10);
                    break;
                case StatScopeTag.Tablets:
                    score += isTablet ? 200 : (hasCategory ? -400 : -10);
                    break;
                case StatScopeTag.Weapons:
                    score += isWeapon ? 200 : (hasCategory ? -400 : -10);
                    break;
                case StatScopeTag.Armour:
                    score += isArmourDefensePiece ? 200 : (hasCategory ? -400 : -10);
                    break;
                case StatScopeTag.Jewellery:
                    score += isJewellery ? 200 : (hasCategory ? -400 : -10);
                    break;
                case StatScopeTag.GoldPiles:
                    score += (isMap || isTablet) ? 100 : (hasCategory ? -100 : -10);
                    break;
                case StatScopeTag.Global:
                    score += (isAttackWeapon || isArmourDefensePiece) ? -10 : 20;
                    break;
                case StatScopeTag.Focus:
                    score += cat == "armour.focus" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.Staff:
                    score += cat is "weapon.staff" or "weapon.warstaff" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.Wand:
                    score += cat == "weapon.wand" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.Sceptre:
                    score += cat == "weapon.sceptre" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.TwoHandMace:
                    score += cat == "weapon.twomace" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.Shield:
                    score += cat is "armour.shield" or "armour.buckler" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.BodyArmour:
                    score += cat == "armour.chest" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.BodyArmourRune:
                    score += (cat == "armour.chest" && c.Group.Equals("rune", StringComparison.OrdinalIgnoreCase)) ? 250 : (hasCategory ? -450 : -25);
                    break;
                case StatScopeTag.Gloves:
                    score += cat == "armour.gloves" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.Boots:
                    score += cat == "armour.boots" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.Amulet:
                    score += cat == "accessory.amulet" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.Belt:
                    score += cat == "accessory.belt" ? 250 : (hasCategory ? -450 : -15);
                    break;
                case StatScopeTag.OverseerTablet:
                    score += (isTablet && hintIsOverseer) ? 250 : (isTablet && !hasHint ? 0 : -450);
                    break;
                case StatScopeTag.MapOrTablet:
                    score += (isMap || isTablet) ? 200 : (hasCategory ? -400 : -15);
                    break;
                case StatScopeTag.UniqueSandstormVisage:
                    score += hintIsSandstorm ? 250 : (hasHint ? -450 : 0);
                    break;
                case StatScopeTag.UniqueVestigeOfDarkness:
                    score += hintIsVestige ? 250 : (hasHint ? -450 : 0);
                    break;
            }

            if (c.Id.Contains('|', StringComparison.Ordinal))
                score -= 50;

            scored.Add((c, score));
            if (score > bestScore)
            {
                bestScore = score;
                best = c;
            }
        }

        if (best.Id.Contains('|', StringComparison.Ordinal))
            return [best];

        var top = new List<StatDefinition> { best };
        foreach (var (def, score) in scored)
        {
            if (score == bestScore &&
                !def.Id.Contains('|', StringComparison.Ordinal) &&
                !top.Any(x => string.Equals(x.Id, def.Id, StringComparison.OrdinalIgnoreCase)))
            {
                top.Add(def);
            }
        }

        return top;
    }

    private static StatScopeTag ExtractScopeTag(string id, string text)
    {
        var trimmed = text.TrimEnd();

        // Untracked / untagged PoE 2 duplicate stat IDs (1:1 with Exiled Exchange 2 stats.ndjson "resolve" rules;
        // matched by ID suffix so both EN stats_en.json and RU stats_ru.json resolve identically).

        // #% more Spell Damage (Focus / Staff / Wand)
        if (id.EndsWith("stat_3217704906", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Focus;
        if (id.EndsWith("stat_2886964002", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Staff;
        if (id.EndsWith("stat_586295982", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Wand;

        // #% more Spell Fire Damage (Staff / Wand)
        if (id.EndsWith("stat_2819922232", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Staff;
        if (id.EndsWith("stat_1727490735", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Wand;

        // Weapon vs Non-Weapon untagged duplicates
        if (id.EndsWith("stat_2375316951", StringComparison.OrdinalIgnoreCase) || // #% increased Critical Hit Chance (local weapon)
            id.EndsWith("stat_210067635", StringComparison.OrdinalIgnoreCase) ||  // #% increased Attack Speed (Local)
            id.EndsWith("stat_691932474", StringComparison.OrdinalIgnoreCase) ||  // # to Accuracy Rating (Local)
            id.EndsWith("stat_1574531783", StringComparison.OrdinalIgnoreCase))   // Culling Strike (Local)
        {
            return StatScopeTag.LocalWeapon;
        }
        if (id.EndsWith("stat_2897413282", StringComparison.OrdinalIgnoreCase) || // # to all Attributes (Weapons)
            id.EndsWith("stat_2933846633", StringComparison.OrdinalIgnoreCase))   // Dazes on Hit (Weapons)
        {
            return StatScopeTag.Weapons;
        }

        // Local Armour / Evasion / ES / Block IDs (even when locale/test omits "(Local)")
        if (id.EndsWith("stat_4052037485", StringComparison.OrdinalIgnoreCase) || // # to maximum Energy Shield (Local)
            id.EndsWith("stat_53045048", StringComparison.OrdinalIgnoreCase) ||   // # to Evasion Rating (Local)
            id.EndsWith("stat_3484657501", StringComparison.OrdinalIgnoreCase) || // # to Armour (Local)
            id.EndsWith("stat_124859000", StringComparison.OrdinalIgnoreCase) ||  // #% increased Evasion Rating (Local)
            id.EndsWith("stat_1062208444", StringComparison.OrdinalIgnoreCase) || // #% increased Armour (Local)
            id.EndsWith("stat_2481353198", StringComparison.OrdinalIgnoreCase))   // #% increased Block chance (Local)
        {
            return StatScopeTag.LocalArmour;
        }

        // Spirit
        if (id.EndsWith("stat_2704225257", StringComparison.OrdinalIgnoreCase))   // # to Spirit (Body Armour rune)
            return StatScopeTag.BodyArmourRune;
        if (id.EndsWith("stat_3984865854", StringComparison.OrdinalIgnoreCase))   // #% increased Spirit (Sceptre local)
            return StatScopeTag.Sceptre;

        // Slot-specific equipment mods
        if (id.EndsWith("stat_2582079000", StringComparison.OrdinalIgnoreCase))   // Has # Charm Slot (Belt)
            return StatScopeTag.Belt;
        if (id.EndsWith("stat_1030153674", StringComparison.OrdinalIgnoreCase))   // Recover #% of maximum Mana on Kill (Shield)
            return StatScopeTag.Shield;
        if (id.EndsWith("stat_2261942307", StringComparison.OrdinalIgnoreCase))   // Unique rarity-only (Body Armour)
            return StatScopeTag.BodyArmour;
        if (id.EndsWith("stat_1602191394", StringComparison.OrdinalIgnoreCase))   // Unique rarity-only (Gloves)
            return StatScopeTag.Gloves;
        if (id.EndsWith("stat_2879778895", StringComparison.OrdinalIgnoreCase))   // Shrine buff every 10s (Two Hand Mace)
            return StatScopeTag.TwoHandMace;

        // Tablets / Maps / Overseer Tablet
        if (id.EndsWith("stat_775597083", StringComparison.OrdinalIgnoreCase) ||  // Azmeri Spirit (Overseer Tablet)
            id.EndsWith("stat_2162684861", StringComparison.OrdinalIgnoreCase) || // Essence (Overseer Tablet)
            id.EndsWith("stat_3042527515", StringComparison.OrdinalIgnoreCase) || // Shrine (Overseer Tablet)
            id.EndsWith("stat_3040603554", StringComparison.OrdinalIgnoreCase))   // Strongbox (Overseer Tablet)
        {
            return StatScopeTag.OverseerTablet;
        }
        if (id.EndsWith("stat_57434274", StringComparison.OrdinalIgnoreCase) ||   // #% increased Experience gain in Map
            id.EndsWith("stat_2306002879", StringComparison.OrdinalIgnoreCase))   // #% increased Rarity of Items found in Map
        {
            return StatScopeTag.MapOrTablet;
        }

        // Granted Skills & Unique-named duplicates
        if (id.Equals("skill.unique_breach_lightning_bolt", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Amulet;
        if (id.Equals("skill.blink", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.BodyArmour;
        if (id.Equals("skill.corpse_cloud_triggered", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Boots;
        if (id.EndsWith("stat_1464727508", StringComparison.OrdinalIgnoreCase))   // Enemies in your Presence are Blinded (Sandstorm Visage)
            return StatScopeTag.UniqueSandstormVisage;
        if (id.EndsWith("stat_2080373320", StringComparison.OrdinalIgnoreCase))   // Enemies in your Presence are Blinded (Vestige of Darkness)
            return StatScopeTag.UniqueVestigeOfDarkness;

        if (trimmed.EndsWith("(Local)", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("(На предмете)", StringComparison.OrdinalIgnoreCase))
        {
            return StatScopeTag.Local;
        }

        if (trimmed.EndsWith("(Jewel)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Самоцвет)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Jewel;
        if (trimmed.EndsWith("(Charm)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Оберег)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Charm;
        if (trimmed.EndsWith("(Flask)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Флакон)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Flask;
        if (trimmed.EndsWith("(Tablets)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(плитки)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Tablets;
        if (trimmed.EndsWith("(Weapons)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Оружие)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Weapons;
        if (trimmed.EndsWith("(Armour)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Доспехи)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Armour;
        if (trimmed.EndsWith("(Jewellery)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Бижутерия)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Jewellery;
        if (trimmed.EndsWith("(Global)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Общее)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.Global;
        if (trimmed.EndsWith("(Gold Piles)", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("(Кучи золота)", StringComparison.OrdinalIgnoreCase))
            return StatScopeTag.GoldPiles;

        return StatScopeTag.None;
    }

    private static readonly string[] StatScopeSuffixes =
    [
        "(Local)", "(На предмете)",
        "(Global)", "(Общее)",
        "(Enchant)", "(Улучшение)", "(Зачарование)",
        "(Armour)", "(Доспехи)",
        "(Weapons)", "(Оружие)",
        "(Jewellery)", "(Бижутерия)",
        "(Jewel)", "(Самоцвет)",
        "(Charm)", "(Оберег)",
        "(Flask)", "(Флакон)",
        "(Tablets)", "(плитки)",
        "(Gold Piles)", "(Кучи золота)"
    ];

    private static string StripStatScopeSuffix(string text)
    {
        var t = text.TrimEnd();
        foreach (var suffix in StatScopeSuffixes)
        {
            if (t.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return t[..^suffix.Length].TrimEnd();
        }
        return text;
    }

    public bool TryExtractKnownBaseType(string magicRawLine, ItemLanguage lang, out string baseType)
    {
        baseType = magicRawLine;
        if (string.IsNullOrWhiteSpace(magicRawLine))
            return false;

        lock (_indexLock)
        {
            var list = lang == ItemLanguage.Russian ? _knownRuBasesByLenDesc : _knownEnBasesByLenDesc;
            foreach (var candidate in list)
            {
                if (magicRawLine.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    baseType = candidate;
                    return true;
                }

                // Exact whole-word/segment containment for Magic items: "<Prefix> <BaseType> of <Suffix>"
                var idx = magicRawLine.IndexOf(candidate, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    var leftOk = idx == 0 || magicRawLine[idx - 1] == ' ';
                    var rightIdx = idx + candidate.Length;
                    var rightOk = rightIdx == magicRawLine.Length || magicRawLine[rightIdx] == ' ';
                    if (leftOk && rightOk)
                    {
                        baseType = candidate;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public bool TryTranslateToEnglishBase(string ruBase, out string enBase)
    {
        lock (_indexLock)
            return _ruToEnBase.TryGetValue(ruBase, out enBase!);
    }

    public bool TryTranslateToEnglishUnique(string ruName, out string enName)
    {
        lock (_indexLock)
            return _ruToEnUnique.TryGetValue(ruName, out enName!);
    }

    public StaticCurrencyEntry? GetCurrencyInfo(string currencyId)
    {
        lock (_indexLock)
            return _currencyById.TryGetValue(currencyId, out var c) ? c : null;
    }

    private static string DomainToGroup(ModDomain d) => d switch
    {
        ModDomain.Implicit => "implicit",
        ModDomain.Fractured => "fractured",
        ModDomain.Enchant => "enchant",
        ModDomain.Rune => "rune",
        ModDomain.Crafted => "crafted",
        ModDomain.Desecrated => "desecrated",
        ModDomain.Sanctum => "sanctum",
        ModDomain.Skill => "skill",
        ModDomain.Pseudo => "pseudo",
        _ => "explicit"
    };

    private static void AddToListMap<TKey>(Dictionary<TKey, List<StatDefinition>> map, TKey key, StatDefinition def)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<StatDefinition>(2);
            map[key] = list;
        }
        if (!list.Any(x => x.Id == def.Id))
            list.Add(def);
    }

    private static List<LeagueInfo> ParseLeagues(string json)
    {
        var result = new List<LeagueInfo>();
        if (string.IsNullOrWhiteSpace(json))
            return result;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("result", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var el in arr.EnumerateArray())
        {
            var id = el.TryGetProperty("id", out var i) ? i.GetString() : null;
            var text = el.TryGetProperty("text", out var t) ? t.GetString() : id;
            var realm = el.TryGetProperty("realm", out var r) ? (r.GetString() ?? "poe2") : "poe2";
            if (!string.IsNullOrWhiteSpace(id))
                result.Add(new LeagueInfo(id, text ?? id, realm));
        }
        return result;
    }

    private sealed record ItemEntryInfo(
        string Type,
        string? Name,
        bool IsUnique,
        string Sig,
        string? AnchorKey);

    private static (List<string> EnBases, List<string> RuBases, List<string> GemNames, Dictionary<string, string> RuToEnBase, Dictionary<string, string> RuToEnUnique)
        ParseItemsAndTranslations(string itemsEnJson, string itemsRuJson)
    {
        var enBaseSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ruBaseSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var gemNameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ruToEnBase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ruToEnUnique = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(itemsEnJson))
            return (new List<string>(), new List<string>(), new List<string>(), ruToEnBase, ruToEnUnique);

        using var enDoc = JsonDocument.Parse(itemsEnJson);
        JsonDocument? ruDoc = !string.IsNullOrWhiteSpace(itemsRuJson) ? JsonDocument.Parse(itemsRuJson) : null;

        try
        {
            var enCats = enDoc.RootElement.GetProperty("result");
            var hasRu = ruDoc != null && ruDoc.RootElement.TryGetProperty("result", out var ruCats) && ruCats.ValueKind == JsonValueKind.Array;

            var ruCatById = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            if (hasRu)
            {
                foreach (var rc in ruDoc!.RootElement.GetProperty("result").EnumerateArray())
                {
                    if (rc.TryGetProperty("id", out var rci) && rci.GetString() is { Length: > 0 } rcid)
                        ruCatById.TryAdd(rcid, rc);
                }
            }

            for (var c = 0; c < enCats.GetArrayLength(); c++)
            {
                var catObj = enCats[c];
                var catId = catObj.TryGetProperty("id", out var ci) ? (ci.GetString() ?? string.Empty) : string.Empty;
                var isGemCat = catId.Equals("gem", StringComparison.OrdinalIgnoreCase);
                var enList = ReadItemEntries(catObj.GetProperty("entries"), catId);

                foreach (var e in enList)
                {
                    if (!string.IsNullOrWhiteSpace(e.Type))
                    {
                        enBaseSet.Add(e.Type);
                        if (isGemCat)
                            gemNameSet.Add(e.Type);
                    }
                }

                if (!hasRu)
                    continue;

                JsonElement ruCatObj = default;
                var ruCatAvailable = false;
                if (!string.IsNullOrEmpty(catId) && ruCatById.TryGetValue(catId, out ruCatObj))
                {
                    ruCatAvailable = true;
                }
                else if (c < ruDoc!.RootElement.GetProperty("result").GetArrayLength())
                {
                    ruCatObj = ruDoc.RootElement.GetProperty("result")[c];
                    ruCatAvailable = true;
                }

                if (!ruCatAvailable || !ruCatObj.TryGetProperty("entries", out var ruEntriesEl))
                    continue;

                var ruList = ReadItemEntries(ruEntriesEl, catId);
                foreach (var r in ruList)
                {
                    if (!string.IsNullOrWhiteSpace(r.Type))
                        ruBaseSet.Add(r.Type);
                }

                // Separate Unique and Non-Unique entries so Unique items NEVER misalign onto Non-Unique bases!
                var enNonUniq = enList.Where(x => !x.IsUnique).ToList();
                var ruNonUniq = ruList.Where(x => !x.IsUnique).ToList();
                AlignItemGroup(enNonUniq, ruNonUniq, ruToEnBase, ruToEnUnique);

                var enUniq = enList.Where(x => x.IsUnique).ToList();
                var ruUniq = ruList.Where(x => x.IsUnique).ToList();
                AlignItemGroup(enUniq, ruUniq, ruToEnBase, ruToEnUnique);
            }
        }
        finally
        {
            ruDoc?.Dispose();
        }

        return (
            enBaseSet.OrderByDescending(x => x.Length).ToList(),
            ruBaseSet.OrderByDescending(x => x.Length).ToList(),
            gemNameSet.OrderByDescending(x => x.Length).ToList(),
            ruToEnBase,
            ruToEnUnique
        );
    }

    private static List<ItemEntryInfo> ReadItemEntries(JsonElement entriesArr, string catId)
    {
        var list = new List<ItemEntryInfo>(entriesArr.GetArrayLength());
        foreach (var ent in entriesArr.EnumerateArray())
        {
            var type = ent.TryGetProperty("type", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;
            var name = ent.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            var isUnique = !string.IsNullOrWhiteSpace(name) ||
                           (ent.TryGetProperty("flags", out var flEl) &&
                            flEl.ValueKind == JsonValueKind.Object &&
                            flEl.TryGetProperty("unique", out var uEl) &&
                            uEl.ValueKind == JsonValueKind.True);

            var (sig, anchor) = ClassifyItemEntrySignature(type, isUnique, catId);
            list.Add(new ItemEntryInfo(type, name, isUnique, sig, anchor));
        }
        return list;
    }

    private static (string Sig, string? AnchorKey) ClassifyItemEntrySignature(string type, bool isUnique, string catId)
    {
        if (string.IsNullOrWhiteSpace(type))
            return (isUnique ? "U" : "BASE", null);

        if (isUnique)
        {
            if (type.Contains("Runemastered", StringComparison.OrdinalIgnoreCase) ||
                type.Contains("Рунномастер", StringComparison.OrdinalIgnoreCase))
                return ("U:RM", null);
            if (type.Contains("Runeforged", StringComparison.OrdinalIgnoreCase) ||
                type.Contains("Руннокован", StringComparison.OrdinalIgnoreCase))
                return ("U:RF", null);
            return ("U", null);
        }

        if (catId.Equals("gem", StringComparison.OrdinalIgnoreCase))
        {
            var uncutAnchor = TryGetUncutGemAnchorKey(type);
            if (uncutAnchor != null)
                return (uncutAnchor, uncutAnchor);

            var romMatch = Regex.Match(type, @"\b(I{1,3}|IV)$");
            if (romMatch.Success)
                return ($"GEM:{romMatch.Groups[1].Value}", null);

            return ("GEM", null);
        }

        if (type.Contains("Runeforged", StringComparison.OrdinalIgnoreCase) ||
            type.Contains("Руннокован", StringComparison.OrdinalIgnoreCase))
            return ("RF", null);
        if (type.Contains("Runemastered", StringComparison.OrdinalIgnoreCase) ||
            type.Contains("Рунномастер", StringComparison.OrdinalIgnoreCase))
            return ("RM", null);
        if (type.Contains("Quiver", StringComparison.OrdinalIgnoreCase) ||
            type.Contains("Колчан", StringComparison.OrdinalIgnoreCase))
            return ("QUIV", null);

        return ("BASE", null);
    }

    private static string? TryGetUncutGemAnchorKey(string type)
    {
        string? kind = null;
        if (type.StartsWith("Uncut Spirit Gem", StringComparison.OrdinalIgnoreCase) ||
            type.StartsWith("Неогранённый камень духа", StringComparison.OrdinalIgnoreCase) ||
            type.StartsWith("Неограненный камень духа", StringComparison.OrdinalIgnoreCase))
        {
            kind = "SPIRIT";
        }
        else if (type.StartsWith("Uncut Skill Gem", StringComparison.OrdinalIgnoreCase) ||
                 type.StartsWith("Неогранённый камень умения", StringComparison.OrdinalIgnoreCase) ||
                 type.StartsWith("Неограненный камень умения", StringComparison.OrdinalIgnoreCase) ||
                 type.StartsWith("Неогранённый камень умений", StringComparison.OrdinalIgnoreCase) ||
                 type.StartsWith("Неограненный камень умений", StringComparison.OrdinalIgnoreCase))
        {
            kind = "SKILL";
        }
        else if (type.StartsWith("Uncut Support Gem", StringComparison.OrdinalIgnoreCase) ||
                 type.StartsWith("Неогранённый камень поддержки", StringComparison.OrdinalIgnoreCase) ||
                 type.StartsWith("Неограненный камень поддержки", StringComparison.OrdinalIgnoreCase))
        {
            kind = "SUPPORT";
        }

        if (kind == null)
            return null;

        var lvlMatch = Regex.Match(type, @"\((?:Level|уровень)\s+(\d+)\)", RegexOptions.IgnoreCase);
        var lvl = lvlMatch.Success ? lvlMatch.Groups[1].Value : "0";
        return $"UNCUT:{kind}:{lvl}";
    }

    private static void AlignItemGroup(
        List<ItemEntryInfo> enList,
        List<ItemEntryInfo> ruList,
        Dictionary<string, string> ruToEnBase,
        Dictionary<string, string> ruToEnUnique)
    {
        if (enList.Count == 0 || ruList.Count == 0)
            return;

        if (enList.Count == ruList.Count)
        {
            for (var i = 0; i < enList.Count; i++)
                PairItems(enList[i], ruList[i], ruToEnBase, ruToEnUnique);
            return;
        }

        // Find exact deterministic anchors (e.g. Uncut Skill/Spirit/Support Gems) in increasing order
        var ruAnchorIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var j = 0; j < ruList.Count; j++)
        {
            if (ruList[j].AnchorKey is { } ak && !ruAnchorIndex.ContainsKey(ak))
                ruAnchorIndex[ak] = j;
        }

        var anchors = new List<(int EnIdx, int RuIdx)>();
        var lastRu = -1;
        for (var i = 0; i < enList.Count; i++)
        {
            if (enList[i].AnchorKey is { } ak &&
                ruAnchorIndex.TryGetValue(ak, out var rIdx) &&
                rIdx > lastRu)
            {
                anchors.Add((i, rIdx));
                lastRu = rIdx;
            }
        }

        var enStart = 0;
        var ruStart = 0;
        foreach (var (enAnchor, ruAnchor) in anchors)
        {
            AlignSegment(enList, enStart, enAnchor - enStart, ruList, ruStart, ruAnchor - ruStart, ruToEnBase, ruToEnUnique);
            PairItems(enList[enAnchor], ruList[ruAnchor], ruToEnBase, ruToEnUnique);
            enStart = enAnchor + 1;
            ruStart = ruAnchor + 1;
        }

        AlignSegment(enList, enStart, enList.Count - enStart, ruList, ruStart, ruList.Count - ruStart, ruToEnBase, ruToEnUnique);
    }

    private static void AlignSegment(
        List<ItemEntryInfo> enList,
        int enOffset,
        int enCount,
        List<ItemEntryInfo> ruList,
        int ruOffset,
        int ruCount,
        Dictionary<string, string> ruToEnBase,
        Dictionary<string, string> ruToEnUnique)
    {
        if (enCount <= 0 || ruCount <= 0)
            return;

        if (enCount == ruCount)
        {
            for (var k = 0; k < enCount; k++)
                PairItems(enList[enOffset + k], ruList[ruOffset + k], ruToEnBase, ruToEnUnique);
            return;
        }

        // Trim matching structural signature prefix & suffix, but ONLY commit when validated by
        // multiple distinct structural transitions (e.g. BASE/RF/RM/QUIV/ROM) so uniform-signature
        // unequal segments never produce shifted false pairs.
        var prefix = 0;
        while (prefix < enCount && prefix < ruCount &&
               enList[enOffset + prefix].Sig == ruList[ruOffset + prefix].Sig)
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < (enCount - prefix) && suffix < (ruCount - prefix) &&
               enList[enOffset + enCount - 1 - suffix].Sig == ruList[ruOffset + ruCount - 1 - suffix].Sig)
        {
            suffix++;
        }

        if (CountSignatureTransitions(enList, enOffset, prefix) >= 2)
        {
            for (var k = 0; k < prefix; k++)
                PairItems(enList[enOffset + k], ruList[ruOffset + k], ruToEnBase, ruToEnUnique);
        }

        if (CountSignatureTransitions(enList, enOffset + enCount - suffix, suffix) >= 2)
        {
            for (var k = 0; k < suffix; k++)
            {
                var enIdx = enOffset + enCount - suffix + k;
                var ruIdx = ruOffset + ruCount - suffix + k;
                PairItems(enList[enIdx], ruList[ruIdx], ruToEnBase, ruToEnUnique);
            }
        }
    }

    private static int CountSignatureTransitions(List<ItemEntryInfo> list, int offset, int count)
    {
        if (count < 2)
            return 0;

        var transitions = 0;
        for (var i = 1; i < count; i++)
        {
            if (list[offset + i].Sig != list[offset + i - 1].Sig)
                transitions++;
        }
        return transitions;
    }

    private static void PairItems(
        ItemEntryInfo enItem,
        ItemEntryInfo ruItem,
        Dictionary<string, string> ruToEnBase,
        Dictionary<string, string> ruToEnUnique)
    {
        if (!string.IsNullOrWhiteSpace(ruItem.Type) && !string.IsNullOrWhiteSpace(enItem.Type))
            ruToEnBase.TryAdd(ruItem.Type, enItem.Type);

        if (!string.IsNullOrWhiteSpace(ruItem.Name) && !string.IsNullOrWhiteSpace(enItem.Name))
            ruToEnUnique.TryAdd(ruItem.Name, enItem.Name);
    }

    private static (Dictionary<string, StaticCurrencyEntry> ById, Dictionary<string, string> IdByText) ParseStaticCurrencies(string staticEnJson)
    {
        var map = new Dictionary<string, StaticCurrencyEntry>(StringComparer.OrdinalIgnoreCase);
        var idByText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(staticEnJson))
            return (map, idByText);

        using var doc = JsonDocument.Parse(staticEnJson);
        if (!doc.RootElement.TryGetProperty("result", out var cats) || cats.ValueKind != JsonValueKind.Array)
            return (map, idByText);

        foreach (var cat in cats.EnumerateArray())
        {
            var catLabel = cat.TryGetProperty("label", out var cl) ? (cl.GetString() ?? "Currency") : "Currency";
            if (!cat.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var ent in entries.EnumerateArray())
            {
                var id = ent.TryGetProperty("id", out var iEl) ? iEl.GetString() : null;
                var text = ent.TryGetProperty("text", out var tEl) ? tEl.GetString() : null;
                var img = ent.TryGetProperty("image", out var imEl) ? imEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(id) || id == "sep" || string.IsNullOrWhiteSpace(text))
                    continue;

                if (!string.IsNullOrEmpty(img) && img.StartsWith('/'))
                    img = "https://web.poecdn.com" + img;

                map.TryAdd(id, new StaticCurrencyEntry(id, text, catLabel, img));
                idByText.TryAdd(text, id);
            }
        }

        return (map, idByText);
    }
}
