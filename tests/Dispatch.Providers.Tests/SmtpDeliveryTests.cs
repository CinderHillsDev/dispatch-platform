using System.Net;
using System.Net.Sockets;
using System.Text;
using Dispatch.Core.Providers;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Dispatch.Providers.Tests;

// Drives the shared SMTP transport against a scripted loopback server, answering the way Google and Microsoft's
// inbound servers do: accept their own recipients, refuse everyone else's.
public class SmtpDeliveryTests
{
    private static RelayMessage Message(params string[] to)
    {
        var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse("header-from@my.co"));
        mime.To.Add(MailboxAddress.Parse("header-to@acme.com"));
        mime.Subject = "hi";
        mime.Body = new TextPart("plain") { Text = "body" };
        return new RelayMessage { Message = mime, FromAddress = "bounce@my.co", ToAddresses = to };
    }

    private static async Task<(Exception? Error, RelayResult? Result, List<string> Commands)> Send(
        RelayMessage message, Func<string, string> onRcpt, SecureSocketOptions tls = SecureSocketOptions.None)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var commands = new List<string>();
        var server = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(tcp.GetStream(), Encoding.ASCII);
            await using var writer = new StreamWriter(tcp.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 test");
            while (await reader.ReadLineAsync() is { } line)
            {
                commands.Add(line);
                if (line.StartsWith("RCPT")) await writer.WriteLineAsync(onRcpt(line));
                else if (line == "DATA")
                {
                    await writer.WriteLineAsync("354 go");
                    while (await reader.ReadLineAsync() is { } body && body != ".") { }
                    await writer.WriteLineAsync("250 2.0.0 queued");
                }
                else if (line == "QUIT") { await writer.WriteLineAsync("221 bye"); return; }
                else await writer.WriteLineAsync("250 ok");
            }
        });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Exception? error = null;
        RelayResult? result = null;
        try
        {
            result = await SmtpDelivery.SendAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port,
                tls, user: null, pass: null, message, cts.Token);
        }
        catch (Exception ex) { error = ex; }
        try { await server.WaitAsync(cts.Token); } catch (IOException) { /* client hung up */ }
        return (error, result, commands);
    }

    [Fact]
    public async Task Delivers_to_the_envelope_and_reports_the_server_response()
    {
        var (error, result, commands) = await Send(Message("a@acme.com", "bcc@acme.com"), _ => "250 ok");

        Assert.Null(error);
        Assert.Contains("queued", result!.ProviderDetail);
        Assert.Contains(commands, c => c.StartsWith("MAIL FROM:<bounce@my.co>"));
        Assert.Contains(commands, c => c.StartsWith("RCPT TO:<bcc@acme.com>"));
        Assert.DoesNotContain(commands, c => c.Contains("header-to"));
    }

    [Fact]
    public async Task One_refused_recipient_fails_the_whole_message_permanently()
    {
        var (error, _, commands) = await Send(Message("a@acme.com", "b@gmail.com"),
            rcpt => rcpt.Contains("gmail.com") ? "550 5.7.1 relay denied" : "250 ok");

        Assert.IsType<SmtpCommandException>(error);   // not transient: no pointless retries
        Assert.DoesNotContain("DATA", commands);      // and nobody received a partial copy
    }

    [Fact]
    public async Task A_temporary_refusal_is_retried()
    {
        var (error, _, _) = await Send(Message("a@acme.com"), _ => "451 4.3.0 try again");
        Assert.IsType<TransientRelayException>(error);
    }

    [Fact]
    public async Task Never_falls_back_to_plaintext_when_starttls_is_required()
    {
        var (error, _, commands) = await Send(Message("a@acme.com"), _ => "250 ok", SecureSocketOptions.StartTls);

        Assert.NotNull(error);
        Assert.DoesNotContain(commands, c => c.StartsWith("MAIL"));
    }
}
