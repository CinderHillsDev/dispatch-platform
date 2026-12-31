using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dispatch.Core.Providers;
using Dispatch.Core.Relays;
using MimeKit;

namespace Dispatch.Providers;

/// <summary>
/// Internal mail (RecipientDomains only) through the customer's own Microsoft 365 tenant with the Graph API, signed in as an app their admin
/// approved (OAuth client credentials). Needs only outbound HTTPS. Settings: TenantId, ClientId, ClientSecret,
/// RecipientDomains, and optionally SenderMailbox, which sends everything from one mailbox for devices whose From isn't a real one.
///
/// Graph takes recipients from the message, not from an SMTP envelope, so the message is always made to match the
/// envelope first. Three ways to send, in order of preference:
/// <list type="number">
/// <item>the original MIME, which keeps everything (one request, about 4 MB once base64-encoded);</item>
/// <item>JSON, when there are blind recipients: Graph documents Bcc for JSON but says nothing of it for MIME;</item>
/// <item>a draft with uploaded attachments when it doesn't fit in one request. This also needs Mail.ReadWrite.</item>
/// </list>
/// A 202 means Microsoft accepted the message, not that it reached an inbox.
/// </summary>
public sealed partial class MicrosoftGraphProvider(RelayConfig config, HttpClient http) : IRelayProvider
{
    private const string Graph = "https://graph.microsoft.com/v1.0";

    /// <summary>Graph's documented request limit is "around 4 MB"; stay just under it.</summary>
    internal const int MaxRequestBytes = 3_900_000;

    /// <summary>Attachments of 3 MB or more must go through an upload session.</summary>
    internal const int UploadSessionThreshold = 3_000_000;

    /// <summary>Upload slice, under Graph's 4 MB ceiling per PUT.</summary>
    internal const int UploadChunkBytes = 3_276_800;

    // Providers are built per message, so the token has to outlive the instance. The key includes a hash of the
    // secret so that a replaced secret is actually tried instead of hiding behind the old token.
    private static readonly ConcurrentDictionary<string, (string Token, DateTimeOffset RefreshAt)> Tokens = new();

    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Name => "MicrosoftGraph";

    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$")]
    private static partial Regex TenantPattern();

    public async Task<RelayResult> SendAsync(RelayMessage message, CancellationToken ct)
    {
        InternalRecipients.Enforce(config, message);

        var senderMailbox = ProviderHttp.Setting(config, "SenderMailbox")?.Trim();
        var mailbox = string.IsNullOrEmpty(senderMailbox) ? ProviderHttp.From(message) : senderMailbox;
        if (string.IsNullOrWhiteSpace(mailbox))
            throw new InvalidOperationException("Microsoft 365: the message has no sender address.");

        var recipients = Recipients(message);
        var mime = await PrepareAsync(message.Message, mailbox, recipients, ct);
        var user = $"{Graph}/users/{Uri.EscapeDataString(mailbox)}";

        if (recipients.Bcc.Count == 0)
        {
            using var raw = new MemoryStream();
            var format = FormatOptions.Default.Clone();
            format.NewLineFormat = NewLineFormat.Dos;
            await mime.WriteToAsync(format, raw, ct);
            if ((raw.Length + 2) / 3 * 4 <= MaxRequestBytes)
            {
                var encoded = Convert.ToBase64String(raw.GetBuffer(), 0, (int)raw.Length);
                await CallAsync(HttpMethod.Post, $"{user}/sendMail",
                    () => new StringContent(encoded, Encoding.ASCII, "text/plain"), mailbox, ct);
                return Accepted(mime, mailbox);
            }
        }

        var body = JsonMessage(mime, recipients);
        var attachments = Attachments(mime);
        if (attachments.Sum(a => (long)a.Content.Length) / 3 * 4 <= MaxRequestBytes)
        {
            var single = new Dictionary<string, object?>(body) { ["attachments"] = attachments.Select(JsonAttachment).ToList() };
            var json = JsonSerializer.SerializeToUtf8Bytes(new { message = single }, Compact);
            if (json.Length <= MaxRequestBytes)
            {
                await CallAsync(HttpMethod.Post, $"{user}/sendMail", () => JsonContent(json), mailbox, ct);
                return Accepted(mime, mailbox);
            }
        }

        await SendAsDraftAsync(user, body, attachments, mailbox, ct);
        return Accepted(mime, mailbox);
    }

    private static RelayResult Accepted(MimeMessage mime, string mailbox) =>
        RelayResult.Success(mime.MessageId, $"HTTP 202 - accepted by Microsoft 365, sent as {mailbox}");

    // ---- Message shaping -------------------------------------------------------------------

    /// <summary>As <see cref="ProviderHttp.SplitRecipients"/>, except that several recipients with none of them
    /// visible stay blind instead of being shown to each other.</summary>
    private static ProviderHttp.RecipientSet Recipients(RelayMessage m)
    {
        var set = ProviderHttp.SplitRecipients(m);
        var visible = m.Message.To.Mailboxes.Concat(m.Message.Cc.Mailboxes)
            .Any(v => set.To.Contains(v.Address, StringComparer.OrdinalIgnoreCase)
                   || set.Cc.Contains(v.Address, StringComparer.OrdinalIgnoreCase));
        return !visible && set.To.Count > 1 ? new ProviderHttp.RecipientSet([], [], set.To) : set;
    }

    /// <summary>A copy whose To/Cc name exactly the envelope recipients that may be seen, with no Bcc header, and
    /// whose From is <paramref name="mailbox"/>.</summary>
    private static async Task<MimeMessage> PrepareAsync(
        MimeMessage original, string mailbox, ProviderHttp.RecipientSet recipients, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await original.WriteToAsync(ms, ct);
        ms.Position = 0;
        var mime = await MimeMessage.LoadAsync(ms, ct);

        Restrict(mime.To, recipients.To);
        Restrict(mime.Cc, recipients.Cc);
        mime.Bcc.Clear();

        var from = mime.From.Mailboxes.FirstOrDefault();
        if (from is null || !string.Equals(from.Address, mailbox, StringComparison.OrdinalIgnoreCase))
        {
            // Keep the original sender recognisable, and replies going where they would have gone.
            if (from is not null && mime.ReplyTo.Count == 0) mime.ReplyTo.Add(from);
            var name = string.IsNullOrWhiteSpace(from?.Name) ? from?.Address : from.Name;
            mime.From.Clear();
            mime.From.Add(new MailboxAddress(name, mailbox));
        }
        mime.Sender = null;
        return mime;
    }

    private static void Restrict(InternetAddressList list, IReadOnlyList<string> allowed)
    {
        var current = list.Mailboxes.ToList();
        if (current.Select(a => a.Address).SequenceEqual(allowed, StringComparer.OrdinalIgnoreCase)) return;
        list.Clear();
        foreach (var address in allowed)
            list.Add(current.FirstOrDefault(a => string.Equals(a.Address, address, StringComparison.OrdinalIgnoreCase))
                     ?? MailboxAddress.Parse(address));
    }

    private static Dictionary<string, object?> JsonMessage(MimeMessage mime, ProviderHttp.RecipientSet recipients)
    {
        static object Address(MailboxAddress a) => new { emailAddress = new { address = a.Address, name = a.Name ?? "" } };
        return new Dictionary<string, object?>
        {
            ["subject"] = mime.Subject ?? "",
            ["body"] = mime.HtmlBody is { } html
                ? new { contentType = "html", content = html }
                : new { contentType = "text", content = mime.TextBody ?? "" },
            ["from"] = Address(mime.From.Mailboxes.First()),
            ["toRecipients"] = mime.To.Mailboxes.Select(Address).ToList(),
            ["ccRecipients"] = mime.Cc.Mailboxes.Select(Address).ToList(),
            ["bccRecipients"] = recipients.Bcc.Select(a => new { emailAddress = new { address = a } }).ToList(),
            ["replyTo"] = mime.ReplyTo.Mailboxes.Select(Address).ToList(),
        };
    }

    private sealed record GraphAttachment(string Name, string ContentType, byte[] Content, string? ContentId, bool Inline);

    /// <summary>Everything that isn't the readable body: attachments, inline images, forwarded messages and
    /// calendar parts.</summary>
    private static List<GraphAttachment> Attachments(MimeMessage mime)
    {
        var list = new List<GraphAttachment>();
        foreach (var part in mime.BodyParts)
        {
            if (part is TextPart { IsAttachment: false } text && (text.IsPlain || text.IsHtml)) continue;
            using var ms = new MemoryStream();
            string? name;
            switch (part)
            {
                case MessagePart { Message: { } inner }:
                    inner.WriteTo(ms);
                    name = part.ContentDisposition?.FileName ?? $"{inner.Subject ?? "message"}.eml";
                    break;
                case MimePart { Content: { } content } file:
                    content.DecodeTo(ms);
                    name = file.FileName;
                    break;
                default:
                    continue;
            }
            list.Add(new GraphAttachment(name ?? "attachment", part.ContentType.MimeType, ms.ToArray(),
                part.ContentId, !part.IsAttachment && part.ContentId is not null));
        }
        return list;
    }

    private static Dictionary<string, object?> JsonAttachment(GraphAttachment a)
    {
        var json = new Dictionary<string, object?>
        {
            ["@odata.type"] = "#microsoft.graph.fileAttachment",
            ["name"] = a.Name,
            ["contentType"] = a.ContentType,
            ["contentBytes"] = Convert.ToBase64String(a.Content),
            ["isInline"] = a.Inline,
        };
        if (a.ContentId is not null) json["contentId"] = a.ContentId;
        return json;
    }

    // ---- Messages too big for one request --------------------------------------------------

    private async Task SendAsDraftAsync(string user, Dictionary<string, object?> body,
        List<GraphAttachment> attachments, string mailbox, CancellationToken ct)
    {
        var bodyJson = JsonSerializer.SerializeToUtf8Bytes(body, Compact);
        var created = await CallAsync(HttpMethod.Post, $"{user}/messages", () => JsonContent(bodyJson), mailbox, ct, draft: true);
        var draft = $"{user}/messages/{Uri.EscapeDataString(ReadString(created, "id"))}";
        try
        {
            foreach (var a in attachments)
            {
                if (a.Content.Length < UploadSessionThreshold)
                {
                    // 3 MB is exactly 4 MB in base64, so the upper end of this range is what Graph documents.
                    var json = JsonSerializer.SerializeToUtf8Bytes(JsonAttachment(a), Compact);
                    await CallAsync(HttpMethod.Post, $"{draft}/attachments", () => JsonContent(json), mailbox, ct, draft: true);
                }
                else
                {
                    await UploadAsync(draft, a, mailbox, ct);
                }
            }
            await CallAsync(HttpMethod.Post, $"{draft}/send", () => null, mailbox, ct, draft: true);
        }
        catch
        {
            // A retry starts over with a new draft, so don't leave this one behind in the mailbox.
            try { await CallAsync(HttpMethod.Delete, draft, () => null, mailbox, CancellationToken.None, draft: true); }
            catch { /* best effort: the original failure is the one worth reporting */ }
            throw;
        }
    }

    private async Task UploadAsync(string draft, GraphAttachment a, string mailbox, CancellationToken ct)
    {
        var item = new Dictionary<string, object?>
        {
            ["attachmentType"] = "file", ["name"] = a.Name, ["size"] = a.Content.Length,
            ["contentType"] = a.ContentType, ["isInline"] = a.Inline,
        };
        if (a.ContentId is not null) item["contentId"] = a.ContentId;
        var request = JsonSerializer.SerializeToUtf8Bytes(new { AttachmentItem = item }, Compact);
        var session = await CallAsync(HttpMethod.Post, $"{draft}/attachments/createUploadSession",
            () => JsonContent(request), mailbox, ct, draft: true);
        var uploadUrl = ReadString(session, "uploadUrl");

        for (var start = 0; start < a.Content.Length; start += UploadChunkBytes)
        {
            var length = Math.Min(UploadChunkBytes, a.Content.Length - start);
            // The upload URL carries its own authorisation; Graph says not to send the bearer token to it.
            using var put = new HttpRequestMessage(HttpMethod.Put, uploadUrl) { Content = new ByteArrayContent(a.Content, start, length) };
            put.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            put.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, start + length - 1, a.Content.Length);
            var (status, response) = await TransportAsync(put, ct);
            if ((int)status is < 200 or > 299) throw Failure(status, response, mailbox, draft: true);
        }
    }

    // ---- HTTP ------------------------------------------------------------------------------

    private async Task<string> CallAsync(HttpMethod method, string url, Func<HttpContent?> content, string mailbox,
        CancellationToken ct, bool draft = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            var (key, token) = await TokenAsync(ct);
            using var req = new HttpRequestMessage(method, url) { Content = content() };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var (status, body) = await TransportAsync(req, ct);
            if ((int)status is >= 200 and <= 299) return body;

            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) Tokens.TryRemove(key, out _);
            if (status == HttpStatusCode.Unauthorized && attempt == 0) continue;
            throw Failure(status, body, mailbox, draft);
        }
    }

    private async Task<(string Key, string Token)> TokenAsync(CancellationToken ct)
    {
        var tenant = ProviderHttp.Require(config, "Microsoft 365", "TenantId").Trim();
        var client = ProviderHttp.Require(config, "Microsoft 365", "ClientId").Trim();
        var secret = ProviderHttp.Require(config, "Microsoft 365", "ClientSecret").Trim();
        // The tenant becomes part of the sign-in URL.
        if (!TenantPattern().IsMatch(tenant))
            throw new InvalidOperationException("Microsoft 365: the tenant ID must be the ID or a domain name of your tenant.");

        var key = $"{tenant}|{client}|{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)))}";
        if (Tokens.TryGetValue(key, out var cached) && DateTimeOffset.UtcNow < cached.RefreshAt) return (key, cached.Token);

        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = client,
                ["client_secret"] = secret,
                ["scope"] = "https://graph.microsoft.com/.default",
                ["grant_type"] = "client_credentials",
            }),
        };
        var (status, body) = await TransportAsync(req, ct);
        if (status != HttpStatusCode.OK)
        {
            if (IsTransient(status)) throw new TransientRelayException($"Microsoft 365 sign-in is unavailable ({(int)status}).");
            throw new InvalidOperationException(SignInFailure(status, body));
        }

        var token = ReadString(body, "access_token");
        var seconds = 3600;
        using (var doc = JsonDocument.Parse(body))
            if (doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s)) seconds = s;
        Tokens[key] = (token, DateTimeOffset.UtcNow.AddSeconds(Math.Max(0, seconds - 300)));
        return (key, token);
    }

    private async Task<(HttpStatusCode Status, string Body)> TransportAsync(HttpRequestMessage req, CancellationToken ct)
    {
        try
        {
            using var res = await http.SendAsync(req, ct);
            return (res.StatusCode, await res.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new TransientRelayException($"Microsoft 365 request failed: {ex.Message}", ex);
        }
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)status >= 500;

    private static string ReadString(string json, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(property, out var v) && v.GetString() is { Length: > 0 } s) return s;
        }
        catch (JsonException) { /* reported below */ }
        throw new TransientRelayException($"Microsoft 365 returned an unexpected response (no '{property}').");
    }

    // ---- Refusals in plain words -----------------------------------------------------------

    private static string SignInFailure(HttpStatusCode status, string body)
    {
        var why = body switch
        {
            _ when body.Contains("AADSTS7000222") => "the client secret has expired. Create a new one and save it on this relay.",
            _ when body.Contains("AADSTS7000215") => "the client secret is wrong. Use the secret's Value, not its Secret ID.",
            _ when body.Contains("AADSTS700016") => "no app with this client ID exists in this tenant. Check the client ID and tenant ID.",
            _ when body.Contains("AADSTS90002") || body.Contains("AADSTS900023") => "the tenant was not found. Check the tenant ID.",
            _ => "Microsoft refused the app's sign-in.",
        };
        return $"Microsoft 365 sign-in failed: {why} ({(int)status}: {body})";
    }

    private static Exception Failure(HttpStatusCode status, string body, string mailbox, bool draft)
    {
        string code = "", detail = body;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var error = doc.RootElement.GetProperty("error");
            code = error.GetProperty("code").GetString() ?? "";
            detail = $"{code}: {error.GetProperty("message").GetString()}";
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { /* not Graph's error shape */ }

        if (IsTransient(status)) return new TransientRelayException($"Microsoft 365 {(int)status}: {detail}");

        var why = status switch
        {
            HttpStatusCode.Forbidden when draft =>
                $"messages over about 3 MB also need the Mail.ReadWrite role for {mailbox}. " +
                "Run the setup script again with -AllowLargeMessages. Access changes can take up to 2 hours.",
            HttpStatusCode.Forbidden =>
                $"the app isn't allowed to send as {mailbox}. Add that mailbox with the setup script. " +
                "Access changes can take up to 2 hours.",
            HttpStatusCode.NotFound =>
                $"{mailbox} isn't a mailbox in this tenant. Use the mailbox's sign-in name rather than an alias, " +
                "or set 'Send everything from this mailbox' on the relay.",
            HttpStatusCode.RequestEntityTooLarge => "the message is too large.",
            _ => "the message was refused.",
        };
        return new InvalidOperationException($"Microsoft 365: {why} ({(int)status} {detail})");
    }

    private static HttpContent JsonContent(byte[] json)
    {
        var content = new ByteArrayContent(json);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }
}
