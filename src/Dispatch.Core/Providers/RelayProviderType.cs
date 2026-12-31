namespace Dispatch.Core.Providers;

/// <summary>Upstream relay provider types (spec §8).</summary>
public enum RelayProviderType
{
    /// <summary>No provider chosen yet - the out-of-the-box default. Dispatch refuses to relay until a
    /// provider is configured, so mail is never silently delivered or discarded.</summary>
    Unconfigured = 0,

    /// <summary>Local / developer mode: never delivers externally; captures mail to spool/captured/ for
    /// inspection and logs it as delivered (spec §8.5).</summary>
    Local,
    Smtp,
    Mailgun,
    SendGrid,
    AzureCommunication,
    AmazonSes,
    Postmark,
    Resend,
    SparkPost,
    Smtp2Go,
    Maileroo,
    Bird,
    Emailit,

    /// <summary>Telnyx Email API (https://api.telnyx.com/v2/email_messages). Appended last on purpose: the
    /// enum's numeric value is what a relay row stores, so inserting it among the existing members would
    /// silently re-point every configured relay at a different provider.</summary>
    Telnyx,

    /// <summary>Direct, unauthenticated delivery to Google Workspace's unified inbound mail endpoint
    /// (smtp.google.com). Every Workspace domain shares this same endpoint, so there is nothing per-domain
    /// to configure - only use it for domains actually hosted on Google Workspace.</summary>
    GoogleWorkspace,

    /// <summary>Direct, unauthenticated delivery to a Microsoft 365 tenant's inbound mail endpoint
    /// (&lt;tenant&gt;.mail.protection.outlook.com). Unlike Google Workspace this is tenant-specific, so the
    /// hostname must be typed in.</summary>
    Microsoft365,
}

public static class RelayProviderTypeExtensions
{
    /// <summary>True for providers that hand mail straight to the recipient domain's own inbound server. Unlike
    /// a smart host, such a server refuses recipients at any domain it doesn't host.</summary>
    public static bool IsDirectDelivery(this RelayProviderType provider) =>
        provider is RelayProviderType.GoogleWorkspace or RelayProviderType.Microsoft365;
}
