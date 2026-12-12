using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Notifications;

/// <summary>business-rules#Notifications: user choice → workspace default → on.</summary>
[Collection(DatabaseCollection.Name)]
public class NotificationPreferenceTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static JsonElement Row(JsonElement list, string name) =>
        list.EnumerateArray().Single(e => e.GetProperty("event").GetString() == name);

    private User _admin = null!, _ann = null!, _bob = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
    }

    private async Task<IReadOnlySet<Guid>> WhoWants(NotificationEvent e, params User[] users)
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationPreferenceService>()
            .WhoWantsAsync(users.Select(u => u.Id).ToList(), e, CancellationToken.None);
    }

    [Fact]
    public async Task Everything_is_on_until_someone_chooses_except_reminders_for_watched_tickets()
    {
        await SetUpAsync();

        var mine = await Json(await As(_ann).GetAsync("/api/me/notifications"));
        Assert.Equal(new[] { "Assigned", "StatusChanged", "DueDateChanged", "Commented", "DueTomorrow", "DueToday", "Overdue", "RemindersForWatched", "Mentioned" },
            mine.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray());
        Assert.All(mine.EnumerateArray(), e =>
        {
            Assert.Equal(JsonValueKind.Null, e.GetProperty("enabled").ValueKind);
            Assert.Equal(e.GetProperty("event").GetString() != "RemindersForWatched", e.GetProperty("default").GetBoolean());
        });
        Assert.Equal(new[] { _ann.Id, _bob.Id }.Order(), (await WhoWants(NotificationEvent.Commented, _ann, _bob)).Order());
        Assert.Empty(await WhoWants(NotificationEvent.RemindersForWatched, _ann, _bob));
    }

    [Fact]
    public async Task A_user_choice_wins_over_the_workspace_default_and_null_falls_back()
    {
        await SetUpAsync();

        var defaults = await As(_admin).PutAsJsonAsync("/api/settings/notifications/StatusChanged", new { enabled = false });
        Assert.Equal(HttpStatusCode.OK, defaults.StatusCode);
        Assert.False(Row(await Json(defaults), "StatusChanged").GetProperty("enabled").GetBoolean());
        await As(_ann).PutAsJsonAsync("/api/me/notifications/StatusChanged", new { enabled = true });
        await As(_bob).PutAsJsonAsync("/api/me/notifications/Commented", new { enabled = false });

        Assert.Equal([_ann.Id], await WhoWants(NotificationEvent.StatusChanged, _ann, _bob)); // Bob follows the default: off
        Assert.Equal([_ann.Id], await WhoWants(NotificationEvent.Commented, _ann, _bob)); // Bob turned it off himself
        var row = Row(await Json(await As(_bob).GetAsync("/api/me/notifications")), "StatusChanged");
        Assert.Equal(JsonValueKind.Null, row.GetProperty("enabled").ValueKind);
        Assert.False(row.GetProperty("default").GetBoolean());

        // Back to the default: Ann now follows the workspace (off).
        var reset = await As(_ann).DeleteAsync("/api/me/notifications/StatusChanged");
        Assert.Equal(JsonValueKind.Null, Row(await Json(reset), "StatusChanged").GetProperty("enabled").ValueKind);
        Assert.Empty(await WhoWants(NotificationEvent.StatusChanged, _ann, _bob));

        // The admin turns it on again: everyone without a choice follows.
        await As(_admin).PutAsJsonAsync("/api/settings/notifications/StatusChanged", new { enabled = true });
        Assert.Equal(2, (await WhoWants(NotificationEvent.StatusChanged, _ann, _bob)).Count);
    }

    [Fact]
    public async Task Choosing_twice_updates_the_same_row()
    {
        await SetUpAsync();

        await As(_ann).PutAsJsonAsync("/api/me/notifications/Assigned", new { enabled = false });
        var again = await As(_ann).PutAsJsonAsync("/api/me/notifications/Assigned", new { enabled = true });
        await As(_admin).PutAsJsonAsync("/api/settings/notifications/Assigned", new { enabled = false });
        await As(_admin).PutAsJsonAsync("/api/settings/notifications/Assigned", new { enabled = false });

        Assert.True(Row(await Json(again), "Assigned").GetProperty("enabled").GetBoolean());
        Assert.Single(NewContext().UserNotificationPreferences);
        Assert.Single(NewContext().NotificationDefaults);
    }

    [Fact]
    public async Task Only_admins_set_defaults_and_unknown_events_are_not_found()
    {
        await SetUpAsync();

        var forbidden = await As(_ann).PutAsJsonAsync("/api/settings/notifications/Assigned", new { enabled = false });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_ann).PutAsJsonAsync("/api/settings/notifications/Nope", new { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_ann).GetAsync("/api/settings/notifications")).StatusCode);

        foreach (var bad in new[] { "Nope", "1", "assigned", "Assigned,Commented", "Assigned%20" })
        {
            var r = await As(_ann).PutAsJsonAsync($"/api/me/notifications/{bad}", new { enabled = false });
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("NOTIFICATION_EVENT_NOT_FOUND", (await Json(r)).GetProperty("code").GetString());
        }
        var missing = await As(_admin).PutAsJsonAsync("/api/settings/notifications/Assigned", new { });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        // A body without the field never resets a choice: that is DELETE.
        await As(_ann).PutAsJsonAsync("/api/me/notifications/Assigned", new { enabled = false });
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_ann).PutAsJsonAsync("/api/me/notifications/Assigned", new { enable = true })).StatusCode);
        Assert.False(Assert.Single(NewContext().UserNotificationPreferences).Enabled);
        await As(_ann).DeleteAsync("/api/me/notifications/Assigned");
        Assert.Empty(NewContext().UserNotificationPreferences);
    }

    [Fact]
    public async Task Each_user_only_changes_their_own()
    {
        await SetUpAsync();

        await As(_ann).PutAsJsonAsync("/api/me/notifications/Commented", new { enabled = false });

        var bob = Row(await Json(await As(_bob).GetAsync("/api/me/notifications")), "Commented");
        Assert.Equal(JsonValueKind.Null, bob.GetProperty("enabled").ValueKind);
        Assert.Equal(_ann.Id, Assert.Single(NewContext().UserNotificationPreferences).UserId);
    }
}
