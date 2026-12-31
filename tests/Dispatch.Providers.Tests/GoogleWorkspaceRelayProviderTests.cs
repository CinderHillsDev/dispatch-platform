using Dispatch.Core.Providers;

namespace Dispatch.Providers.Tests;

public class GoogleWorkspaceRelayProviderTests
{
    private static RelayConfig Config(string? domains) => new()
    {
        Provider = RelayProviderType.GoogleWorkspaceRelay,
        Settings = new Dictionary<string, string?> { ["RecipientDomains"] = domains, ["Host"] = "evil.example" },
    };

    [Fact]
    public void Always_uses_googles_relay_with_tls_required()
    {
        var s = GoogleWorkspaceRelayProvider.SmtpConfig(Config("acme.com, acme.org")).Settings;
        Assert.Equal("smtp-relay.gmail.com", s["Host"]);
        Assert.Equal("587", s["Port"]);
        Assert.Equal("StartTls", s["TlsMode"]);
        Assert.Equal("acme.com", s["EhloName"]);
    }

    [Theory]
    [InlineData("acme.com")]
    [InlineData("")]        // nothing listed means nothing allowed
    [InlineData(null)]
    public async Task Refuses_an_outside_recipient_without_connecting(string? domains)
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GoogleWorkspaceRelayProvider(Config(domains)).SendAsync(ProviderTestSupport.Message(), default));
        Assert.Contains("rcpt@dest.com is outside your own domains", ex.Message);
    }
}
