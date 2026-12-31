using System.Text.RegularExpressions;
using Dispatch.Core.Providers;
using Dispatch.Core.Routing;

namespace Dispatch.Core.Relays;

/// <summary>
/// Keeps relays that send through the customer's own mail service (their Microsoft 365 tenant or Google Workspace)
/// to internal mail. Routing skips such a relay when any recipient is outside its domains, and the provider checks
/// again just before sending, so neither a broad routing rule nor making it the catch-all can let outside mail out.
/// </summary>
public static partial class InternalRecipients
{
    /// <summary>The setting holding the customer's own domains, comma-separated. Exact names only: a subdomain has
    /// to be listed itself, and there are no wildcards.</summary>
    public const string Setting = "RecipientDomains";

    [GeneratedRegex(@"^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9-]{2,63}$", RegexOptions.IgnoreCase)]
    private static partial Regex DomainPattern();

    public static bool AppliesTo(RelayProviderType provider) =>
        provider is RelayProviderType.MicrosoftGraph or RelayProviderType.GoogleWorkspaceRelay;

    public static IReadOnlyList<string> Domains(IReadOnlyDictionary<string, string?> settings) =>
        (settings.GetValueOrDefault(Setting) ?? "")
            .Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.TrimStart('@')).Where(d => d.Length > 0).ToList();

    /// <summary>The first entry that isn't a plain domain name, or null when all are fine.</summary>
    public static string? FirstInvalid(IReadOnlyDictionary<string, string?> settings) =>
        Domains(settings).FirstOrDefault(d => !DomainPattern().IsMatch(d));

    /// <summary>The first recipient this relay may not send to, or null. No configured domains means none are allowed.</summary>
    public static string? FirstOutside(
        RelayProviderType provider, IReadOnlyDictionary<string, string?> settings, IEnumerable<string> recipients)
    {
        if (!AppliesTo(provider)) return null;
        var domains = Domains(settings);
        return recipients.FirstOrDefault(r => !domains.Contains(DomainMatcher.ExtractDomain(r), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Refuses the message (permanently) when any recipient is outside the relay's domains.</summary>
    public static void Enforce(RelayConfig config, RelayMessage message)
    {
        // With no envelope, providers fall back to the headers.
        var recipients = message.ToAddresses.Count > 0
            ? message.ToAddresses
            : message.Message.GetRecipients().Select(m => m.Address);
        if (FirstOutside(config.Provider, config.Settings, recipients) is not { } outside) return;

        throw new InvalidOperationException(
            $"Not sent: {outside} is outside your own domains ({string.Join(", ", Domains(config.Settings))}), and relay " +
            $"\"{config.Name}\" is for internal mail only. To send outside mail, add another relay and make it the catch-all.");
    }
}
