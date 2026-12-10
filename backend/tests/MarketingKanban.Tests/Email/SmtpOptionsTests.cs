using MarketingKanban.Infrastructure.Email;
using Microsoft.Extensions.Configuration;

namespace MarketingKanban.Tests.Email;

public class SmtpOptionsTests
{
    private static SmtpOptions From(params (string Key, string Value)[] values) =>
        SmtpOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build());

    [Fact]
    public void Without_host_or_sender_it_is_not_configured()
    {
        Assert.False(From().IsConfigured);
        Assert.False(From(("SMTP_HOST", "smtp.example.test")).IsConfigured);
        Assert.True(From(("SMTP_HOST", "smtp.example.test"), ("SMTP_FROM", "a@example.test")).IsConfigured);
    }

    [Theory]
    [InlineData("in-v3.mailjet.com", false)]
    [InlineData("localhost", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    public void Plain_text_smtp_is_only_allowed_against_localhost(string host, bool allowed)
    {
        var options = From(("SMTP_HOST", host), ("SMTP_FROM", "a@example.test"), ("SMTP_SECURITY", "none"));

        Assert.Equal(allowed, options.IsConfigured);
    }
}
