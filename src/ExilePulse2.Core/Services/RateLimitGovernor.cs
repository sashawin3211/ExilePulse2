using System.Net.Http.Headers;
using ExilePulse2.Core.Models;

namespace ExilePulse2.Core.Services;

public sealed class RateLimitGovernor
{
    private sealed class PolicyWindowSnapshot
    {
        public DateTimeOffset RecordedAtUtc { get; init; }
        public List<RateLimitRuleState> Rules { get; init; } = new();
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, PolicyWindowSnapshot> _policies = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _hardBlockedUntilUtc = DateTimeOffset.MinValue;

    public static List<RateLimitRuleState> ParseHeaderRules(string policyName, string? limitHeader, string? stateHeader)
    {
        var list = new List<RateLimitRuleState>();
        if (string.IsNullOrWhiteSpace(limitHeader) || string.IsNullOrWhiteSpace(stateHeader))
            return list;

        var limitParts = limitHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var stateParts = stateHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var count = Math.Min(limitParts.Length, stateParts.Length);

        for (var i = 0; i < count; i++)
        {
            var lp = limitParts[i].Split(':');
            var sp = stateParts[i].Split(':');
            if (lp.Length < 3 || sp.Length < 3)
                continue;

            if (int.TryParse(lp[0], out var maxHits) &&
                int.TryParse(lp[1], out var periodSec) &&
                int.TryParse(lp[2], out var penaltySec) &&
                int.TryParse(sp[0], out var curHits) &&
                int.TryParse(sp[2], out var activePenalty))
            {
                list.Add(new RateLimitRuleState(
                    policyName,
                    curHits,
                    maxHits,
                    periodSec,
                    penaltySec,
                    activePenalty));
            }
        }

        return list;
    }

    public void RecordResponse(HttpResponseMessage response, string defaultPolicyName = "trade-search")
    {
        if (response == null)
            return;

        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;

            if ((int)response.StatusCode == 429)
            {
                var retrySec = 10.0;
                if (response.Headers.RetryAfter?.Delta is { } delta)
                    retrySec = Math.Max(2.0, delta.TotalSeconds);
                else if (TryGetHeaderFirst(response.Headers, "Retry-After", out var ra) &&
                         double.TryParse(ra, out var raSec))
                {
                    retrySec = Math.Max(2.0, raSec);
                }
                _hardBlockedUntilUtc = now.AddSeconds(retrySec);
            }

            var policyName = TryGetHeaderFirst(response.Headers, "X-Rate-Limit-Policy", out var pol) && !string.IsNullOrWhiteSpace(pol)
                ? pol
                : defaultPolicyName;

            var ruleTypes = TryGetHeaderFirst(response.Headers, "X-Rate-Limit-Rules", out var rulesStr)
                ? rulesStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : ["Ip"];

            var parsedRules = new List<RateLimitRuleState>();
            foreach (var rt in ruleTypes)
            {
                if (TryGetHeaderFirst(response.Headers, $"X-Rate-Limit-{rt}", out var lim) &&
                    TryGetHeaderFirst(response.Headers, $"X-Rate-Limit-{rt}-State", out var st))
                {
                    parsedRules.AddRange(ParseHeaderRules(policyName, lim, st));
                }
            }

            if (parsedRules.Count > 0)
            {
                _policies[policyName] = new PolicyWindowSnapshot
                {
                    RecordedAtUtc = now,
                    Rules = parsedRules
                };

                foreach (var r in parsedRules)
                {
                    if (r.ActivePenaltyRemainingSeconds > 0)
                    {
                        var until = now.AddSeconds(r.ActivePenaltyRemainingSeconds);
                        if (until > _hardBlockedUntilUtc)
                            _hardBlockedUntilUtc = until;
                    }
                }
            }
        }
    }

    public RateLimitStatus EvaluateDelay(string policyName)
    {
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            if (now < _hardBlockedUntilUtc)
            {
                var rem = _hardBlockedUntilUtc - now;
                return new RateLimitStatus
                {
                    IsBlocked = true,
                    SuggestedWait = rem,
                    Summary = $"Лимит GGG Trade: пауза {rem.TotalSeconds:F0}с"
                };
            }

            if (!_policies.TryGetValue(policyName, out var snap))
                return new RateLimitStatus { IsBlocked = false, SuggestedWait = TimeSpan.Zero, Summary = "Лимиты OK" };

            var elapsedSec = (now - snap.RecordedAtUtc).TotalSeconds;
            TimeSpan maxWait = TimeSpan.Zero;
            var reason = "Лимиты OK";

            foreach (var r in snap.Rules)
            {
                // Window already expired since last header snapshot
                if (elapsedSec >= r.PeriodSeconds)
                    continue;

                if (r.ActivePenaltyRemainingSeconds > 0)
                {
                    var remPen = Math.Max(0.0, r.ActivePenaltyRemainingSeconds - elapsedSec);
                    if (remPen > maxWait.TotalSeconds)
                    {
                        maxWait = TimeSpan.FromSeconds(remPen);
                        reason = $"Лимит GGG ({r.PolicyName}): штраф {remPen:F0}с";
                    }
                }
                else if (r.CurrentHits >= r.MaxHits)
                {
                    // Wait until current short window clears instead of triggering a 60s+ IP timeout
                    var remWin = Math.Max(0.5, r.PeriodSeconds - elapsedSec + 0.25);
                    var cappedWait = Math.Min(remWin, Math.Max(1.5, r.PeriodSeconds));
                    if (cappedWait > maxWait.TotalSeconds)
                    {
                        maxWait = TimeSpan.FromSeconds(cappedWait);
                        reason = $"Защита от бана ({r.CurrentHits}/{r.MaxHits} за {r.PeriodSeconds}с): ждём {cappedWait:F1}с";
                    }
                }
                else if (r.MaxHits >= 4 && r.CurrentHits >= r.MaxHits - 1 && r.PeriodSeconds <= 15)
                {
                    // Gentle 900ms cushion right before ceiling of short window
                    if (maxWait < TimeSpan.FromMilliseconds(900))
                    {
                        maxWait = TimeSpan.FromMilliseconds(900);
                        reason = $"Плавный темп ({r.CurrentHits}/{r.MaxHits} за {r.PeriodSeconds}с)";
                    }
                }
            }

            return new RateLimitStatus
            {
                IsBlocked = maxWait.TotalSeconds >= 4.0,
                SuggestedWait = maxWait,
                Summary = reason
            };
        }
    }

    private static bool TryGetHeaderFirst(HttpResponseHeaders headers, string name, out string value)
    {
        if (headers.TryGetValues(name, out var vals))
        {
            value = vals.FirstOrDefault() ?? string.Empty;
            return !string.IsNullOrEmpty(value);
        }
        value = string.Empty;
        return false;
    }
}
