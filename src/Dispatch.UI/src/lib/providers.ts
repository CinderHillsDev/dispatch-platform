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
    { name: "EhloName", secret: false, required: false, label: "Server name (EHLO, optional)", placeholder: "example.com", help: "The name Dispatch gives when it connects. Blank uses this server's IP address." },
  ],
  MicrosoftGraph: [
    { name: "TenantId", secret: false, required: true, label: "Tenant ID", placeholder: "00000000-0000-0000-0000-000000000000" },
    { name: "ClientId", secret: false, required: true, label: "Client ID", placeholder: "00000000-0000-0000-0000-000000000000" },
    { name: "ClientSecret", secret: true, required: true, label: "Client secret", help: "The secret's Value, not its Secret ID." },
    {
      name: "SenderMailbox", secret: false, required: false,
      label: "Send everything from this mailbox (optional)",
      placeholder: "alerts@example.com",
      help: "Microsoft only sends as real mailboxes. If your devices use made-up sender addresses, enter one mailbox here: mail goes out from it, and the original sender is kept as the display name and reply address.",
    },
  ],
  GoogleWorkspaceRelay: [
    { name: "EhloName", secret: false, required: true, label: "Your domain", placeholder: "example.com" },
    { name: "Username", secret: false, required: false, label: "Username (only if Google requires sign-in)", placeholder: "alerts@example.com" },
    { name: "Password", secret: true, required: false, label: "App password (only if Google requires sign-in)" },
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
};

// Picker entries that are a ready-made setup of another provider rather than a provider of their own.
const PROVIDER_TEMPLATES: Record<string, { provider: string; settings: Record<string, string> }> = {
  GoogleWorkspaceRelay: { provider: "Smtp", settings: { Host: "smtp-relay.gmail.com", Port: "587", TlsMode: "StartTls" } },
};

// What to save for a picker entry: the real provider name and its full settings.
export function toRelaySettings(choice: string, values: Record<string, string>): { provider: string; settings: Record<string, string> } {
  const t = PROVIDER_TEMPLATES[choice];
  return t ? { provider: t.provider, settings: { ...t.settings, ...values } } : { provider: choice, settings: values };
}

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
  MicrosoftGraph: { bg: "#0F6CBD", mark: "365" },
  GoogleWorkspaceRelay: { bg: "#188038", mark: "GW" },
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
  Smtp: { bg: "#64748B", mark: "@" },
  Local: { bg: "#475569", mark: "DEV" },
};

// Per-provider "where do I get this?" help links, shown in the add-relay wizard.
export const PROVIDER_DOCS: Record<string, string> = {
  GoogleWorkspaceRelay: "https://knowledge.workspace.google.com/admin/gmail/advanced/route-outgoing-smtp-relay-messages-through-google",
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

// Display order for provider pickers (the organization's own mail service first, then paid providers; Local/SMTP last).
export const PROVIDER_ORDER = [
  "MicrosoftGraph", "GoogleWorkspaceRelay",
  "Mailgun", "SendGrid", "AmazonSes", "Postmark", "Resend", "SparkPost", "Bird", "Smtp2Go", "Maileroo", "Emailit", "Telnyx", "AzureCommunication", "Smtp", "Local",
];

// Friendly labels for the provider picker (enum name -> display name).
export const PROVIDER_LABELS: Record<string, string> = {
  MicrosoftGraph: "Microsoft 365 (your tenant)",
  GoogleWorkspaceRelay: "Google Workspace (your domain)",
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
  Smtp: "Generic SMTP host",
  Local: "Local (developer capture - no external delivery)",
};
