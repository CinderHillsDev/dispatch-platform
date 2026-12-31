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

    /// <summary>Microsoft 365 through the Graph API, signed in as an app the customer's admin approved. The value
    /// is explicit because 15 and 16 are taken by the direct-delivery providers on their own branch, and a relay
    /// row stores the number.</summary>
    MicrosoftGraph = 17,
}
