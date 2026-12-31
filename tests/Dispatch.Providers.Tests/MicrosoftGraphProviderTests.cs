using System.Net;
using System.Text;
using System.Text.Json;
using Dispatch.Core.Providers;
using MimeKit;

namespace Dispatch.Providers.Tests;

public class MicrosoftGraphProviderTests
{
    private const string Send = "https://graph.microsoft.com/v1.0/users/sender%40example.com/sendMail";

    /// <summary>Plays Microsoft: answers sign-in, then whatever <paramref name="graph"/> says, recording each call.</summary>
    private sealed class FakeMicrosoft(Func<HttpRequestMessage, (HttpStatusCode, string)>? graph = null) : HttpMessageHandler
    {
        public List<(string Method, string Url, string? Auth, string? Type, string? Range, byte[] Body)> Calls { get; } = [];
        public int SignIns { get; private set; }
        public (HttpStatusCode, string) SignIn { get; set; } = (HttpStatusCode.OK, """{"access_token":"tok","expires_in":3599}""");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = req.Content is null ? [] : await req.Content.ReadAsByteArrayAsync(ct);
            var url = req.RequestUri!.AbsoluteUri;
            (HttpStatusCode Status, string Body) answer;
            if (url.StartsWith("https://login.microsoftonline.com/"))
            {
                SignIns++;
                answer = SignIn;
            }
            else
            {
                Calls.Add((req.Method.Method, url, req.Headers.Authorization?.ToString(),
                    req.Content?.Headers.ContentType?.MediaType, req.Content?.Headers.ContentRange?.ToString(), body));
                answer = graph?.Invoke(req) ?? (HttpStatusCode.Accepted, "");
            }
            return new HttpResponseMessage(answer.Status) { Content = new StringContent(answer.Body) };
        }
    }

    // A fresh client id per test, because tokens are cached for the whole process.
    private static RelayConfig Config(string? senderMailbox = null, string tenant = "contoso.onmicrosoft.com") => new()
    {
        Provider = RelayProviderType.MicrosoftGraph,
        Settings = new Dictionary<string, string?>
        {
            ["TenantId"] = tenant, ["ClientId"] = Guid.NewGuid().ToString(), ["ClientSecret"] = "s3cret",
            ["SenderMailbox"] = senderMailbox, ["RecipientDomains"] = "dest.com, hidden.com, x.com",
        },
    };

    private static Task<RelayResult> SendAsync(HttpMessageHandler ms, RelayMessage m, RelayConfig? config = null) =>
        new MicrosoftGraphProvider(config ?? Config(), new HttpClient(ms)).SendAsync(m, default);

    private static MimeMessage SentMime(FakeMicrosoft ms)
    {
        var call = Assert.Single(ms.Calls);
        Assert.Equal("text/plain", call.Type);
        return MimeMessage.Load(new MemoryStream(Convert.FromBase64String(Encoding.ASCII.GetString(call.Body))));
    }

    private static RelayMessage WithAttachment(int bytes) => Build(b => b.Attachments.Add("scan.pdf", new byte[bytes], new ContentType("application", "pdf")));

    private static RelayMessage Build(Action<BodyBuilder> build)
    {
        var m = ProviderTestSupport.Message();
        var b = new BodyBuilder { TextBody = "body" };
        build(b);
        m.Message.Body = b.ToMessageBody();
        return m;
    }

    [Fact]
    public async Task Sends_the_original_mime_as_the_sender_mailbox()
    {
        var ms = new FakeMicrosoft();
        await SendAsync(ms, ProviderTestSupport.MessageWithAttachment());

        Assert.Equal(Send, ms.Calls[0].Url);
        Assert.Equal("Bearer tok", ms.Calls[0].Auth);
        var mime = SentMime(ms);
        Assert.Equal("rcpt@dest.com", mime.To.ToString());
        Assert.Single(mime.Attachments);
    }

    [Fact]
    public async Task Signs_in_once_for_many_messages_but_again_for_a_new_secret()
    {
        var ms = new FakeMicrosoft();
        var config = Config();
        await SendAsync(ms, ProviderTestSupport.Message(), config);
        await SendAsync(ms, ProviderTestSupport.Message(), config);
        Assert.Equal(1, ms.SignIns);

        var renewed = new RelayConfig { Provider = config.Provider, Settings = new Dictionary<string, string?>(config.Settings) { ["ClientSecret"] = "new" } };
        await SendAsync(ms, ProviderTestSupport.Message(), renewed);
        Assert.Equal(2, ms.SignIns);
    }

    [Fact]
    public async Task Blind_recipients_go_in_the_bcc_field_only()
    {
        var ms = new FakeMicrosoft();
        await SendAsync(ms, ProviderTestSupport.MessageWithCcBcc());

        var call = Assert.Single(ms.Calls);
        Assert.Equal("application/json", call.Type);
        var m = JsonDocument.Parse(call.Body).RootElement.GetProperty("message");
        string Addresses(string field) => string.Join(",", m.GetProperty(field).EnumerateArray()
            .Select(r => r.GetProperty("emailAddress").GetProperty("address").GetString()));
        Assert.Equal("to@dest.com", Addresses("toRecipients"));
        Assert.Equal("cc@dest.com", Addresses("ccRecipients"));
        Assert.Equal("bcc@hidden.com", Addresses("bccRecipients"));
    }

    [Fact]
    public async Task Recipients_with_no_visible_header_are_not_shown_to_each_other()
    {
        var ms = new FakeMicrosoft();
        var m = ProviderTestSupport.Message();
        m.Message.To.Clear();
        await SendAsync(ms, new RelayMessage { Message = m.Message, FromAddress = m.FromAddress, ToAddresses = ["a@x.com", "b@x.com"] });

        var sent = JsonDocument.Parse(ms.Calls[0].Body).RootElement.GetProperty("message");
        Assert.Equal(0, sent.GetProperty("toRecipients").GetArrayLength());
        Assert.Equal(2, sent.GetProperty("bccRecipients").GetArrayLength());
    }

    [Fact]
    public async Task Never_delivers_to_a_header_address_outside_the_envelope()
    {
        var ms = new FakeMicrosoft();
        var m = ProviderTestSupport.Message();
        m.Message.To.Add(MailboxAddress.Parse("already-served@dest.com"));
        m.Message.Bcc.Add(MailboxAddress.Parse("hidden@dest.com"));
        await SendAsync(ms, m);

        var mime = SentMime(ms);
        Assert.Equal("rcpt@dest.com", mime.To.ToString());
        Assert.Empty(mime.Bcc);
    }

    [Fact]
    public async Task Sender_mailbox_replaces_a_made_up_sender_and_keeps_it_visible()
    {
        var ms = new FakeMicrosoft();
        await SendAsync(ms, ProviderTestSupport.Message(), Config("alerts@example.com"));

        Assert.Contains("/users/alerts%40example.com/sendMail", ms.Calls[0].Url);
        var mime = SentMime(ms);
        var from = Assert.Single(mime.From.Mailboxes);
        Assert.Equal("alerts@example.com", from.Address);
        Assert.Equal("sender@example.com", from.Name);
        Assert.Equal("sender@example.com", Assert.Single(mime.ReplyTo.Mailboxes).Address);
    }

    [Fact]
    public async Task Large_message_is_sent_as_a_draft_with_the_attachment_uploaded_in_order()
    {
        const int size = 7_000_000;
        var ms = new FakeMicrosoft(req => req.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/messages") => (HttpStatusCode.Created, """{"id":"AAMk="}"""),
            var p when p.EndsWith("/createUploadSession") => (HttpStatusCode.Created, """{"uploadUrl":"https://outlook.office.com/upload?authtoken=x"}"""),
            var p when p.EndsWith("/upload") => (HttpStatusCode.OK, ""),
            _ => (HttpStatusCode.Accepted, ""),
        });
        await SendAsync(ms, WithAttachment(size));

        var puts = ms.Calls.Where(c => c.Method == "PUT").ToList();
        Assert.Equal(size, puts.Sum(p => p.Body.Length));
        Assert.Equal($"bytes 0-{MicrosoftGraphProvider.UploadChunkBytes - 1}/{size}", puts[0].Range);
        Assert.All(puts, p => Assert.Null(p.Auth));   // the upload URL must not be given our token
        Assert.EndsWith("/messages/AAMk%3D/send", ms.Calls[^1].Url);
        Assert.DoesNotContain(ms.Calls, c => c.Method == "DELETE");
    }

    [Fact]
    public async Task Medium_attachments_that_only_together_exceed_the_limit_are_posted_to_the_draft()
    {
        var ms = new FakeMicrosoft(req => req.RequestUri!.AbsolutePath.EndsWith("/messages")
            ? (HttpStatusCode.Created, """{"id":"d1"}""") : (HttpStatusCode.Accepted, ""));
        await SendAsync(ms, Build(b =>
        {
            b.Attachments.Add("a.bin", new byte[2_000_000]);
            b.Attachments.Add("b.bin", new byte[2_000_000]);
        }));

        Assert.Equal(2, ms.Calls.Count(c => c.Url.EndsWith("/attachments")));
        Assert.EndsWith("/send", ms.Calls[^1].Url);
    }

    [Fact]
    public async Task Failed_upload_removes_the_draft_and_is_retried()
    {
        var ms = new FakeMicrosoft(req => req.RequestUri!.AbsolutePath.EndsWith("/messages")
            ? (HttpStatusCode.Created, """{"id":"d1"}""")
            : (HttpStatusCode.ServiceUnavailable, ""));
        await Assert.ThrowsAsync<TransientRelayException>(() => SendAsync(ms, WithAttachment(4_000_000)));

        Assert.Equal("DELETE", ms.Calls[^1].Method);
        Assert.EndsWith("/messages/d1", ms.Calls[^1].Url);
    }

    [Fact]
    public async Task Large_message_without_the_extra_role_says_how_to_allow_it()
    {
        var ms = new FakeMicrosoft(_ => (HttpStatusCode.Forbidden, """{"error":{"code":"ErrorAccessDenied","message":"Access is denied."}}"""));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SendAsync(ms, WithAttachment(4_000_000)));
        Assert.Contains("-AllowLargeMessages", ex.Message);
    }

    [Fact]
    public async Task Json_send_keeps_inline_images_and_forwarded_messages()
    {
        var ms = new FakeMicrosoft();
        var m = ProviderTestSupport.MessageWithCcBcc();   // has a blind recipient, so it goes as JSON
        var b = new BodyBuilder { HtmlBody = "<img src=\"cid:logo\">" };
        b.LinkedResources.Add("logo.png", new byte[] { 1, 2 }).ContentId = "logo";
        b.Attachments.Add(new MessagePart { Message = ProviderTestSupport.Message().Message });
        m.Message.Body = b.ToMessageBody();
        await SendAsync(ms, m);

        var sent = JsonDocument.Parse(ms.Calls[0].Body).RootElement.GetProperty("message").GetProperty("attachments");
        Assert.Equal(2, sent.GetArrayLength());
        Assert.Equal("logo", sent[0].GetProperty("contentId").GetString());
        Assert.True(sent[0].GetProperty("isInline").GetBoolean());
        Assert.Equal("Hi.eml", sent[1].GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Throttling_and_outages_are_transient(HttpStatusCode status) =>
        await Assert.ThrowsAsync<TransientRelayException>(() => SendAsync(new FakeMicrosoft(_ => (status, "")), ProviderTestSupport.Message()));

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "isn't allowed to send as sender@example.com")]
    [InlineData(HttpStatusCode.NotFound, "sender@example.com isn't a mailbox")]
    public async Task Refusals_are_permanent_and_explained(HttpStatusCode status, string expected)
    {
        var ms = new FakeMicrosoft(_ => (status, """{"error":{"code":"X","message":"Y"}}"""));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SendAsync(ms, ProviderTestSupport.Message()));
        Assert.Contains(expected, ex.Message);
        Assert.Contains("X: Y", ex.Message);
    }

    [Fact]
    public async Task Rejected_token_is_replaced_once()
    {
        var calls = 0;
        var ms = new FakeMicrosoft(_ => (calls++ == 0 ? HttpStatusCode.Unauthorized : HttpStatusCode.Accepted, ""));
        await SendAsync(ms, ProviderTestSupport.Message());
        Assert.Equal(2, ms.SignIns);
        Assert.Equal(2, ms.Calls.Count);
    }

    [Fact]
    public async Task Expired_secret_is_explained_and_never_echoes_the_secret()
    {
        var ms = new FakeMicrosoft { SignIn = (HttpStatusCode.Unauthorized, """{"error":"invalid_client","error_description":"AADSTS7000222: expired"}""") };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SendAsync(ms, ProviderTestSupport.Message()));
        Assert.Contains("client secret has expired", ex.Message);
        Assert.DoesNotContain("s3cret", ex.Message);
        Assert.Empty(ms.Calls);
    }

    [Theory]
    [InlineData("evil.com/path")]
    [InlineData("a?b")]
    public async Task Tenant_cannot_change_the_sign_in_url(string tenant)
    {
        var ms = new FakeMicrosoft();
        await Assert.ThrowsAsync<InvalidOperationException>(() => SendAsync(ms, ProviderTestSupport.Message(), Config(tenant: tenant)));
        Assert.Equal(0, ms.SignIns);
    }

    [Fact]
    public async Task Outside_recipient_stops_the_message_before_anything_reaches_microsoft()
    {
        var ms = new FakeMicrosoft();
        var m = ProviderTestSupport.Message();
        var mixed = new RelayMessage { Message = m.Message, FromAddress = m.FromAddress, ToAddresses = ["rcpt@dest.com", "someone@gmail.com"] };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SendAsync(ms, mixed));
        Assert.Contains("someone@gmail.com is outside your own domains", ex.Message);
        Assert.Equal(0, ms.SignIns);
        Assert.Empty(ms.Calls);
    }
}
