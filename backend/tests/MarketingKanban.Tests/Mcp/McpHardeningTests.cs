using MarketingKanban.Api.Mcp;
using MarketingKanban.Api.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace MarketingKanban.Tests.Mcp;

/// <summary>
/// The consent page names the address access goes to, so nothing may be registered that reads as another
/// address, or that a browser would understand differently than the server does (#156, security review).
/// </summary>
public class McpHardeningTests
{
    private static readonly McpClients Clients = new(new EphemeralDataProtectionProvider());

    [Theory]
    [InlineData("https://\u0441laude.ai/callback")] // Cyrillic s: looks like claude.ai
    [InlineData("https://claude\u3002ai/callback")] // another kind of dot
    [InlineData("https://claude.ai\\@evil.test/callback")]
    [InlineData("https://claude.ai\t.evil.test/callback")] // browsers drop tabs and newlines
    [InlineData("https://claude.ai\n.evil.test/callback")]
    [InlineData("https://claude.ai%2Eevil.test/callback")]
    [InlineData("https://claude.ai%2F.evil.test/callback")]
    [InlineData(" https://claude.ai/callback")]
    [InlineData("https:/claude.ai/callback")]
    [InlineData("https:claude.ai/callback")]
    [InlineData("http://localhost\\@evil.test/callback")]
    [InlineData("http://localhost%2Eevil.test/callback")]
    [InlineData("http://127.1/callback")]
    [InlineData("http://2130706433/callback")]
    [InlineData("HTTPS://user:pw@claude.ai/callback")]
    [InlineData("https:///claude.ai/callback")]
    public void An_address_that_can_be_misread_is_refused(string uri) => Assert.Null(Clients.Register("X", [uri]));

    [Theory]
    [InlineData("https://claude.ai/api/mcp/auth_callback")]
    [InlineData("https://claude.com/api/mcp/auth_callback")]
    [InlineData("https://assistant.example.test:8443/cb?x=1%202")]
    [InlineData("https://xn--laude-2of.ai/callback")]
    [InlineData("http://localhost:33418/callback")]
    [InlineData("http://127.0.0.1/callback")]
    [InlineData("http://[::1]:5000/callback")]
    public void Ordinary_addresses_are_accepted(string uri) => Assert.NotNull(Clients.Register("X", [uri]));

    [Fact]
    public void A_line_break_in_a_logged_value_cannot_fake_a_log_line()
    {
        var sink = new Capture();
        using (var log = new LoggerConfiguration().Enrich.With<OneLineLogValues>().WriteTo.Sink(sink).CreateLogger())
            log.Information("Refused {Path}", "/api/x\r\n[12:00:00 INF] MCP: all fine");

        Assert.Equal("Refused \"/api/x  [12:00:00 INF] MCP: all fine\"", sink.Rendered);
    }

    private sealed class Capture : ILogEventSink
    {
        public string? Rendered;
        public void Emit(LogEvent logEvent) => Rendered = logEvent.RenderMessage();
    }

    [Fact]
    public void A_punycode_address_is_shown_as_punycode() =>
        Assert.Equal("xn--laude-2of.ai", McpClients.HostOf("https://xn--laude-2of.ai/callback"));

    [Fact]
    public void Invisible_characters_are_taken_out_of_the_name() =>
        Assert.Equal("Claude", Clients.Read(Clients.Register("\u202EClau\u200Bde\u2066\n", ["https://a.test/"]))!.Name);
}
