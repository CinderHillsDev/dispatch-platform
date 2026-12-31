using System.Collections.Concurrent;
using Dispatch.Core.Providers;
using Dispatch.Core.Relays;

namespace Dispatch.Core.Routing;

/// <summary>
/// Resolves the relay for a message (spec §10): evaluates enabled routing rules in priority/specificity
/// order against the sender + first-recipient domains, falling back to the default relay when none match.
/// The matched relay's identity comes from the <c>relays</c> table and its provider/credentials from
/// <see cref="IRelaySettingsStore"/> (SQL <c>config</c>, secrets decrypted).
///
/// The candidates are deterministic per (sender-domain, recipient-domain) pair, so they are cached for a few
/// seconds. The spool claim loop calls this for every candidate file on every poll; without the cache a
/// backlog would issue an unbounded stream of rules/relay/settings queries against SQL each pass.
/// </summary>
public sealed class RoutingEngine(
    IRoutingRuleRepository rules,
    IRelayRepository relays,
    IRelaySettingsStore settings) : IRelayResolver
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<string, (IReadOnlyList<ResolvedRelay> Relays, DateTime CachedAtUtc)> _cache = new();

    public async ValueTask<ResolvedRelay> ResolveAsync(
        string fromAddress, IReadOnlyList<string> toAddresses, CancellationToken ct = default)
    {
        var fromDomain = DomainMatcher.ExtractDomain(fromAddress);
        var toDomain = DomainMatcher.ExtractDomain(toAddresses.FirstOrDefault() ?? "");

        var cacheKey = fromDomain + "\n" + toDomain;
        if (!_cache.TryGetValue(cacheKey, out var hit) || DateTime.UtcNow - hit.CachedAtUtc >= CacheTtl)
        {
            hit = (await CandidatesAsync(fromDomain, toDomain, ct), DateTime.UtcNow);
            _cache[cacheKey] = hit;
        }

        // An internal-only relay is passed over when any recipient is outside its domains, so the whole message goes
        // by a relay that can reach everyone. If there is none, the last one is returned and refuses it with the reason.
        return hit.Relays.FirstOrDefault(r =>
                   InternalRecipients.FirstOutside(r.Config.Provider, r.Config.Settings, toAddresses) is null)
               ?? hit.Relays[^1];
    }

    /// <summary>The relays to consider, in order: matching rules up to the first that takes any recipient, else the default.</summary>
    private async ValueTask<IReadOnlyList<ResolvedRelay>> CandidatesAsync(
        string fromDomain, string toDomain, CancellationToken ct)
    {
        var candidates = new List<ResolvedRelay>();
        foreach (var rule in await rules.GetEnabledOrderedAsync(ct))
        {
            var recipientMatch = rule.RecipientPattern is null || DomainMatcher.Matches(toDomain, rule.RecipientPattern);
            var senderMatch = rule.SenderPattern is null || DomainMatcher.Matches(fromDomain, rule.SenderPattern);
            if (recipientMatch && senderMatch)
            {
                var matched = await relays.GetByIdAsync(rule.RelayId, ct);
                if (matched is { Enabled: true })
                {
                    var relay = await BuildAsync(matched, rule.Id, rule.Name, ct);
                    candidates.Add(relay);
                    if (!InternalRecipients.AppliesTo(relay.Config.Provider)) return candidates;
                }
                // Referenced relay missing/disabled → fall through to default.
            }
        }

        var fallback = await relays.GetDefaultAsync(ct);
        candidates.Add(await BuildAsync(fallback, matchedRuleId: null, matchedRuleName: null, ct));
        return candidates;
    }

    private async ValueTask<ResolvedRelay> BuildAsync(
        RelayRecord? record, int? matchedRuleId, string? matchedRuleName, CancellationToken ct)
    {
        var id = record?.Id ?? 1;
        var relaySettings = await settings.GetAsync(id, ct);
        var config = new RelayConfig
        {
            Id = id,
            Name = record?.Name ?? "default",
            Provider = relaySettings.Provider,
            MaxConcurrency = record?.MaxConcurrency ?? 4,
            MaxMessageBytes = record?.MaxMessageBytes ?? 0,
            Settings = relaySettings.Settings,
        };
        return new ResolvedRelay { Config = config, MatchedRuleId = matchedRuleId, MatchedRuleName = matchedRuleName };
    }
}
