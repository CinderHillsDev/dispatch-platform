// Credential field schema per provider, mirrored from RelayProviderSchema (Core). Shared by the Relays
// page and the first-run wizard so the credential forms stay in sync. `options` renders a dropdown (e.g.
// regions) instead of a free-text box; `placeholder` is an optional input hint.
export interface ProviderField { name: string; secret: boolean; required: boolean; options?: string[]; placeholder?: string; label?: string; help?: string }

// Common AWS region codes for Amazon SES (the SES region is an AWS region, not a US/EU choice).
const AWS_REGIONS = [
  "us-east-1", "us-east-2", "us-west-1", "us-west-2",
  "eu-west-1", "eu-west-2", "eu-central-1", "eu-north-1",
  "ap-south-1", "ap-southeast-1", "ap-southeast-2", "ap-northeast-1", "ca-central-1", "sa-east-1",
];

export const PROVIDER_FIELDS: Record<string, ProviderField[]> = {
  Local: [],
  Smtp: [
    { name: "Host", secret: false, required: true, placeholder: "smtp.example.com" },
    { name: "Port", secret: false, required: false, placeholder: "587" },
    { name: "Username", secret: false, required: false },
    { name: "Password", secret: true, required: false },
    { name: "TlsMode", secret: false, required: false, options: ["Auto", "StartTls", "SslOnConnect", "None"] },
  ],
  Mailgun: [
    { name: "ApiKey", secret: true, required: true },
    { name: "Domain", secret: false, required: true, placeholder: "mg.example.com" },
    { name: "Region", secret: false, required: false, options: ["US", "EU"] },
  ],
  SendGrid: [{ name: "ApiKey", secret: true, required: true }],
  AzureCommunication: [
    { name: "ConnectionString", secret: true, required: true },
    {
      name: "MailFrom", secret: false, required: true,
      label: "MailFrom address(es)",
      placeholder: "DoNotReply@your-domain.azurecomm.net, alerts@your-domain.azurecomm.net",
      help: "Comma-separated MailFrom addresses configured on your ACS resource. Mail must be sent from one of these exact addresses (ACS has no domain wildcard) - anything else is rejected before it reaches Azure. The first is used when a message has no From.",
    },
  ],
  AmazonSes: [
    { name: "AccessKeyId", secret: false, required: true },
    { name: "SecretAccessKey", secret: true, required: true },
    { name: "Region", secret: false, required: true, options: AWS_REGIONS },
  ],
  Postmark: [
    { name: "ApiKey", secret: true, required: true },
    { name: "MessageStream", secret: false, required: false, placeholder: "outbound" },
  ],
  Resend: [{ name: "ApiKey", secret: true, required: true }],
  SparkPost: [
    { name: "ApiKey", secret: true, required: true },
    { name: "Region", secret: false, required: false, options: ["US", "EU"] },
  ],
  Smtp2Go: [{ name: "ApiKey", secret: true, required: true }],
  Maileroo: [{ name: "ApiKey", secret: true, required: true, label: "Sending Key" }],
  Emailit: [{ name: "ApiKey", secret: true, required: true, placeholder: "secret_..." }],
  Telnyx: [{ name: "ApiKey", secret: true, required: true, placeholder: "Telnyx API key" }],
  Bird: [
    { name: "ApiKey", secret: true, required: true },
    { name: "WorkspaceId", secret: false, required: true },
    { name: "ChannelId", secret: false, required: true, placeholder: "your email channel id" },
  ],
  // Direct MX delivery - no relay account, no credentials. Google's inbound endpoint is fixed and shared by
  // every Workspace domain, so there's nothing to fill in.
  GoogleWorkspace: [],
  // Microsoft 365's inbound endpoint is tenant-specific, so (unlike Google) the hostname must be typed in.
  Microsoft365: [
    {
      name: "Host", secret: false, required: true,
      label: "Inbound mail hostname",
      placeholder: "yourtenant-com.mail.protection.outlook.com",
      help: "The domain's MX record, shown in the Microsoft 365 admin center under Settings → Domains → (your domain) → DNS records. Usually ends in .mail.protection.outlook.com; newer domains may use .mx.microsoft.",
    },
  ],
};

const DIRECT_NOTE = "Only delivers to domains hosted there, so use it with a routing rule for that domain, not as " +
  "the catch-all. Mail also addressed to other domains skips the rule. This server needs outbound port 25, a public IP with " +
  "reverse DNS, and your sending domain's SPF record must include that IP.";

// Caveats shown wherever a provider is chosen or edited.
export const PROVIDER_NOTES: Record<string, string> = {
  GoogleWorkspace: DIRECT_NOTE,
  Microsoft365: DIRECT_NOTE + " Sending from one of the tenant's own domains can be refused (550 5.7.68, Reject Direct Send) " +
    "until its admin adds an inbound connector for this server's IP.",
};

// Azure requires the test From to be one of the resource's configured MailFrom addresses (ACS has no
// domain-level wildcard). Returns the relay's configured MailFrom addresses as test-From choices, de-duplicated and
// order-preserved so the first is the natural default. Mirrors backend ProviderTestService.AzureMailFromSuggestions.
export function azureMailFromSuggestions(allowedSenders: string | undefined | null): string[] {
  if (!allowedSenders) return [];
  const out: string[] = [];
  for (const raw of allowedSenders.split(/[,;\n\r]+/)) {
    const e = raw.trim();
    if (!e) continue;
    if (!out.some((x) => x.toLowerCase() === e.toLowerCase())) out.push(e);
  }
  return out;
}

// Brand-colored monogram per provider (self-contained, no external/trademarked logo assets) for the
// provider cards. `fg` overrides the text color on light backgrounds.
export const PROVIDER_BRAND: Record<string, { bg: string; fg?: string; mark: string }> = {
  Mailgun: { bg: "#C02126", mark: "MG" },
  SendGrid: { bg: "#1A82E2", mark: "SG" },
  AmazonSes: { bg: "#FF9900", fg: "#1a1a1a", mark: "SES" },
  Postmark: { bg: "#FFDD33", fg: "#1a1a1a", mark: "PM" },
  Resend: { bg: "#111827", mark: "RS" },
  SparkPost: { bg: "#FA6423", mark: "SP" },
  Bird: { bg: "#2A21E5", mark: "BD" },
  Smtp2Go: { bg: "#00A4E4", mark: "S2" },
  Maileroo: { bg: "#4F46E5", mark: "ML" },
  Emailit: { bg: "#5FF5A5", fg: "#1a1a1a", mark: "EI" },
  Telnyx: { bg: "#6B4EFF", mark: "TX" },
  AzureCommunication: { bg: "#0078D4", mark: "AZ" },
  GoogleWorkspace: { bg: "#4285F4", mark: "GW" },
  Microsoft365: { bg: "#7719AA", mark: "365" },
  Smtp: { bg: "#64748B", mark: "@" },
  Local: { bg: "#475569", mark: "DEV" },
};

// Per-provider "where do I get this?" help links, shown in the add-relay wizard.
export const PROVIDER_DOCS: Record<string, string> = {
  Mailgun: "https://documentation.mailgun.com/docs/mailgun/api-reference/intro/",
  SendGrid: "https://app.sendgrid.com/settings/api_keys",
  AmazonSes: "https://docs.aws.amazon.com/ses/latest/dg/send-email-smtp.html",
  Postmark: "https://postmarkapp.com/support/article/1008-what-are-the-account-and-server-api-tokens",
  Resend: "https://resend.com/api-keys",
  SparkPost: "https://app.sparkpost.com/account/api-keys",
  Smtp2Go: "https://app.smtp2go.com/settings/api-keys",
  Maileroo: "https://maileroo.com/docs/email-api/introduction",
  Bird: "https://docs.bird.com/api/channels-api",
  Emailit: "https://emailit.com/docs/api-reference/",
  Telnyx: "https://developers.telnyx.com/docs/api-reference/email/send-email",
  AzureCommunication: "https://learn.microsoft.com/azure/communication-services/quickstarts/email/send-email",
};

// Display order for provider pickers (real deliverable providers first; direct-MX options ahead of the
// generic/manual smart-host fallback; Local last).
export const PROVIDER_ORDER = [
  "Mailgun", "SendGrid", "AmazonSes", "Postmark", "Resend", "SparkPost", "Bird", "Smtp2Go", "Maileroo", "Emailit", "Telnyx", "AzureCommunication",
  "GoogleWorkspace", "Microsoft365", "Smtp", "Local",
];

// Friendly labels for the provider picker (enum name -> display name).
export const PROVIDER_LABELS: Record<string, string> = {
  Mailgun: "Mailgun",
  SendGrid: "SendGrid",
  AmazonSes: "Amazon SES",
  Postmark: "Postmark",
  Resend: "Resend",
  SparkPost: "SparkPost",
  Bird: "Bird",
  Smtp2Go: "SMTP2GO",
  Maileroo: "Maileroo",
  Emailit: "Emailit",
  Telnyx: "Telnyx",
  AzureCommunication: "Azure Communication Services",
  // Deliberately worded to not be confused with the SMTP_PRESETS "Gmail / Google Workspace" / "Microsoft 365"
  // entries in Relays.tsx, which relay through a real, authenticated mailbox rather than deliver directly.
  GoogleWorkspace: "Google Workspace (direct delivery, no account needed)",
  Microsoft365: "Microsoft 365 (direct delivery, no account needed)",
  Smtp: "Generic SMTP host",
  Local: "Local (developer capture - no external delivery)",
};
