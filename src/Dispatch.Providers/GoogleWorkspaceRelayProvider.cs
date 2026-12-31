using Dispatch.Core.Providers;
using Dispatch.Core.Relays;

namespace Dispatch.Providers;

/// <summary>
/// Internal mail through the customer's own Google Workspace, using Google's SMTP relay service on port 587 with
/// TLS required. Settings: RecipientDomains, and Username/Password only if the admin chose sign-in over approving
/// this server's IP address.
/// </summary>
public sealed class GoogleWorkspaceRelayProvider(RelayConfig config) : IRelayProvider
{
    public string Name => "GoogleWorkspaceRelay";

    public Task<RelayResult> SendAsync(RelayMessage message, CancellationToken ct)
    {
        InternalRecipients.Enforce(config, message);
        return new SmtpProvider(SmtpConfig(config)).SendAsync(message, ct);
    }

    internal static RelayConfig SmtpConfig(RelayConfig config) => new()
    {
        Id = config.Id,
        Name = config.Name,
        Provider = RelayProviderType.Smtp,
        Settings = new Dictionary<string, string?>
        {
            ["Host"] = "smtp-relay.gmail.com",
            ["Port"] = "587",
            ["TlsMode"] = "StartTls",
            // Google asks servers to identify themselves by name; the customer's domain also tells it whose mail this is.
            ["EhloName"] = InternalRecipients.Domains(config.Settings).FirstOrDefault(),
            ["Username"] = config.Settings.GetValueOrDefault("Username"),
            ["Password"] = config.Settings.GetValueOrDefault("Password"),
        },
    };
}
