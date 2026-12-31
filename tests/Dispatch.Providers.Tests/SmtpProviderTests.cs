using System.Net;
using System.Net.Sockets;
using System.Text;
using Dispatch.Core.Providers;
using Dispatch.Providers;
using MailKit.Net.Smtp;
using MailKit.Security;

namespace Dispatch.Providers.Tests;

// SmtpProvider needs a live SMTP server to exercise SendAsync, but its two pure decision functions -
// TLS-mode parsing and transient/permanent error classification - are unit-testable and security/retry relevant.
public class SmtpProviderTests
{
    [Theory]
    [InlineData("none", SecureSocketOptions.None)]
    [InlineData("None", SecureSocketOptions.None)]
    [InlineData("starttls", SecureSocketOptions.StartTls)]
    [InlineData("ssl", SecureSocketOptions.SslOnConnect)]
    [InlineData("sslonconnect", SecureSocketOptions.SslOnConnect)]
    [InlineData("starttlswhenavailable", SecureSocketOptions.StartTlsWhenAvailable)]
    [InlineData("auto", SecureSocketOptions.Auto)]
    [InlineData("", SecureSocketOptions.Auto)]
    [InlineData(null, SecureSocketOptions.Auto)]
    [InlineData("garbage", SecureSocketOptions.Auto)]   // unknown → Auto, never throws
    public void ParseTls_maps_modes(string? mode, SecureSocketOptions expected) =>
        Assert.Equal(expected, SmtpProvider.ParseTls(mode));

    [Fact]
    public void IsTransient_true_for_4xx_protocol_socket_io_timeout()
    {
        Assert.True(SmtpProvider.IsTransient(new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, (SmtpStatusCode)451, "busy")));
        Assert.True(SmtpProvider.IsTransient(new SmtpProtocolException("proto")));
        Assert.True(SmtpProvider.IsTransient(new SocketException()));
        Assert.True(SmtpProvider.IsTransient(new IOException("io")));
        Assert.True(SmtpProvider.IsTransient(new TimeoutException()));
    }

    [Fact]
    public void IsTransient_false_for_5xx_and_unrelated()
    {
        Assert.False(SmtpProvider.IsTransient(new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, (SmtpStatusCode)550, "rejected")));
        Assert.False(SmtpProvider.IsTransient(new InvalidOperationException("config")));
    }

    [Fact]
    public async Task Announces_the_configured_ehlo_name()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            await tcp.GetStream().WriteAsync("220 test\r\n"u8.ToArray());
            using var reader = new StreamReader(tcp.GetStream(), Encoding.ASCII);
            return await reader.ReadLineAsync();   // then hang up: only the greeting matters here
        });
        var config = new RelayConfig
        {
            Provider = RelayProviderType.Smtp,
            Settings = new Dictionary<string, string?>
            {
                ["Host"] = "127.0.0.1", ["Port"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(),
                ["TlsMode"] = "None", ["EhloName"] = "example.com",
            },
        };
        await Assert.ThrowsAsync<TransientRelayException>(() => new SmtpProvider(config).SendAsync(ProviderTestSupport.Message(), default));
        Assert.Equal("EHLO example.com", await server);
    }
}
