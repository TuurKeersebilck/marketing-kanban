using System.Net;
using System.Text.Json;
using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Email;

[Collection(DatabaseCollection.Name)]
public class TestEmailEndpointTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs, FakeEmailSender sender) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton<IEmailSender>(sender);
            });
        }
    }

    private HttpClient Client(FakeEmailSender? sender = null) => CreateApi(cs => new Factory(cs, sender ?? new FakeEmailSender())).CreateClient();

    private static async Task<string?> Code(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    [Fact]
    public async Task An_admin_queues_a_test_mail_to_themselves()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var first = await Client().As(admin.Id).PostAsync("/api/settings/email/test", null);
        var second = await Client().As(admin.Id).PostAsync("/api/settings/email/test", null);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        var queued = await NewContext().EmailMessages.ToListAsync();
        Assert.Equal(2, queued.Count); // each click is its own mail
        Assert.All(queued, m => Assert.Equal("admin@example.test", m.To));
    }

    [Fact]
    public async Task A_member_cant()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");

        var response = await Client().As(member.Id).PostAsync("/api/settings/email/test", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(await NewContext().EmailMessages.AnyAsync());
    }

    [Fact]
    public async Task Without_smtp_settings_the_admin_is_told_so()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await Client(new FakeEmailSender { IsConfigured = false }).As(admin.Id).PostAsync("/api/settings/email/test", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("SMTP_NOT_CONFIGURED", await Code(response));
    }
}
