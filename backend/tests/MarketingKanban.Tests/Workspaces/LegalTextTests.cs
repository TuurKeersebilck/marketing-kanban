using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using MarketingKanban.Tests.Invites;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Workspaces;

/// <summary>The privacy notice and the terms of use an admin writes in Settings (#239).</summary>
[Collection(DatabaseCollection.Name)]
public class LegalTextTests(PostgresFixture fixture) : EmailLinkTestBase(fixture)
{
    private Task<User> AdminAsync() => TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

    /// <summary>As the dialog does: with the date of the text it started from, here the one there is now.</summary>
    private async Task<HttpResponseMessage> SaveAsync(User user, string kind, string? body)
    {
        var current = await NewContext().LegalTexts.ToListAsync();
        var changedAt = current.SingleOrDefault(t => t.Kind.ToString().Equals(kind, StringComparison.OrdinalIgnoreCase))?.ChangedAt;
        return await SaveFromAsync(user, kind, body, changedAt);
    }

    private Task<HttpResponseMessage> SaveFromAsync(User user, string kind, string? body, DateTimeOffset? changedAt) =>
        As(user).PutAsJsonAsync($"/api/settings/legal/{kind}", new { body, changedAt });

    [Fact]
    public async Task A_new_instance_has_neither_and_says_so()
    {
        var info = await Json(await Anonymous().GetAsync("/api/workspace"));

        Assert.False(info.GetProperty("hasPrivacyNotice").GetBoolean());
        Assert.False(info.GetProperty("hasTerms").GetBoolean());
        foreach (var kind in new[] { "privacy", "terms", "cookies", "0" })
        {
            var response = await Anonymous().GetAsync($"/api/legal/{kind}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("LEGAL_TEXT_NOT_FOUND", await Code(response));
        }
    }

    [Fact]
    public async Task A_saved_text_is_public_at_once_and_stands_apart_from_the_other()
    {
        var admin = await AdminAsync();

        var saved = await SaveAsync(admin, "privacy", "<h2>What we keep</h2><p>Your name.</p>");

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("Privacy", Assert.Single((await Json(saved)).EnumerateArray()).GetProperty("kind").GetString());
        var page = await Json(await Anonymous().GetAsync("/api/legal/privacy"));
        Assert.Equal("<h2>What we keep</h2><p>Your name.</p>", page.GetProperty("body").GetString());
        Assert.True(page.GetProperty("changedAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync("/api/legal/terms")).StatusCode);

        var answer = await (await Anonymous().GetAsync("/api/workspace")).Content.ReadAsStringAsync();
        var info = JsonDocument.Parse(answer).RootElement;
        Assert.True(info.GetProperty("hasPrivacyNotice").GetBoolean());
        Assert.False(info.GetProperty("hasTerms").GetBoolean());
        Assert.DoesNotContain("What we keep", answer); // read on every visit: never the text itself
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<p></p>")]
    [InlineData("<p><img src=\"https://example.test/a.png\"></p>")]
    public async Task Emptying_a_text_takes_its_page_away(string? empty)
    {
        var admin = await AdminAsync();
        await SaveAsync(admin, "terms", "<p>Be kind.</p>");
        await SaveAsync(admin, "privacy", "<p>Your name.</p>");

        var emptied = await SaveAsync(admin, "terms", empty);

        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync("/api/legal/terms")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().GetAsync("/api/legal/privacy")).StatusCode);
        Assert.False((await Json(await Anonymous().GetAsync("/api/workspace"))).GetProperty("hasTerms").GetBoolean());
    }

    [Fact]
    public async Task The_date_only_changes_with_the_text()
    {
        var admin = await AdminAsync();
        await SaveAsync(admin, "privacy", "<p>One</p>");
        var old = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        await Db.LegalTexts.ExecuteUpdateAsync(s => s.SetProperty(t => t.ChangedAt, old));

        await SaveAsync(admin, "privacy", "<p>One</p>");
        Assert.Equal(old, (await NewContext().LegalTexts.SingleAsync()).ChangedAt);

        await SaveAsync(admin, "privacy", "<p>Two</p>");
        var text = await NewContext().LegalTexts.SingleAsync();
        Assert.Equal("<p>Two</p>", text.Body);
        Assert.True(text.ChangedAt > old);
    }

    [Theory]
    [InlineData("<p>A's typo fixed</p>")]
    [InlineData(null)]
    public async Task A_text_someone_else_changed_meanwhile_is_not_overwritten(string? late)
    {
        var admin = await AdminAsync();
        await SaveAsync(admin, "privacy", "<p>Old</p>");
        var started = (await NewContext().LegalTexts.SingleAsync()).ChangedAt;
        await SaveAsync(admin, "privacy", "<p>Corrected by B</p>");

        var response = await SaveFromAsync(admin, "privacy", late, started);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("LEGAL_TEXT_CHANGED", await Code(response));
        Assert.Equal("<p>Corrected by B</p>", (await NewContext().LegalTexts.SingleAsync()).Body);
    }

    [Fact]
    public async Task A_text_someone_else_added_or_removed_meanwhile_is_a_conflict_too()
    {
        var admin = await AdminAsync();
        await SaveAsync(admin, "terms", "<p>By B</p>");
        var added = await SaveFromAsync(admin, "terms", "<p>By A</p>", null);
        Assert.Equal(HttpStatusCode.Conflict, added.StatusCode);

        var started = (await NewContext().LegalTexts.SingleAsync()).ChangedAt;
        await SaveAsync(admin, "terms", null);
        var removed = await SaveFromAsync(admin, "terms", "<p>By A</p>", started);
        Assert.Equal(HttpStatusCode.Conflict, removed.StatusCode);
        Assert.Empty(await NewContext().LegalTexts.ToListAsync());
    }

    [Fact]
    public async Task What_everyone_reads_is_cleaned()
    {
        var admin = await AdminAsync();

        await SaveAsync(admin, "privacy",
            "<h1 onclick=\"x()\">Privacy</h1><script>alert(1)</script><p style=\"color:red\">Mail <a href=\"mailto:privacy@example.test\">us</a>, " +
            "not <a href=\"javascript:alert(1)\">this</a>.</p><img src=\"/api/boards/x\"><ul><li>Name</li></ul>");

        var body = (await Json(await Anonymous().GetAsync("/api/legal/privacy"))).GetProperty("body").GetString()!;
        Assert.Contains("<h1>Privacy</h1>", body);
        Assert.Contains("href=\"mailto:privacy@example.test\"", body);
        Assert.Contains("<ul><li>Name</li></ul>", body);
        Assert.All(["script", "alert", "onclick", "style", "javascript:", "<img"], bad => Assert.DoesNotContain(bad, body));
    }

    [Fact]
    public async Task A_text_that_is_too_long_is_refused_and_the_old_one_stays()
    {
        var admin = await AdminAsync();
        await SaveAsync(admin, "privacy", "<p>Short</p>");

        var response = await SaveAsync(admin, "privacy", $"<p>{new string('a', LegalText.MaxLength)}</p>");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty("body", out _));
        Assert.Equal("<p>Short</p>", (await NewContext().LegalTexts.SingleAsync()).Body);
    }

    [Fact]
    public async Task Only_those_who_manage_the_workspace_change_them()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");

        Assert.Equal(HttpStatusCode.Forbidden, (await As(member).GetAsync("/api/settings/legal")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SaveAsync(member, "privacy", "<p>Hacked</p>")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Anonymous().PutAsJsonAsync("/api/settings/legal/privacy", new { body = "<p>Hacked</p>" })).StatusCode);
        Assert.Empty(await NewContext().LegalTexts.ToListAsync());
    }

    [Fact]
    public async Task An_invitation_links_to_the_texts_there_are()
    {
        var admin = await AdminAsync();
        async Task<EmailMessage> InviteAsync(string email)
        {
            (await As(admin).PostAsJsonAsync("/api/invites", new { email, workspaceRole = "Member" })).EnsureSuccessStatusCode();
            return await NewContext().EmailMessages.SingleAsync(m => m.To == email);
        }

        var without = await InviteAsync("one@example.test");
        Assert.DoesNotContain("/privacy", without.HtmlBody + without.TextBody);
        Assert.DoesNotContain("/terms", without.HtmlBody + without.TextBody);

        await SaveAsync(admin, "privacy", "<p>Your name.</p>");
        var one = await InviteAsync("two@example.test");
        Assert.Matches("href=\"https?://[^\"]+/privacy\"[^>]*>Privacy notice</a>", one.HtmlBody);
        Assert.Matches("Privacy notice: https?://\\S+/privacy\\n", one.TextBody);
        Assert.DoesNotContain("/terms", one.HtmlBody + one.TextBody);

        await SaveAsync(admin, "terms", "<p>Be kind.</p>");
        var both = await InviteAsync("three@example.test");
        Assert.Matches("/privacy\"[^>]*>Privacy notice</a> &middot; <a href=\"https?://[^\"]+/terms\"[^>]*>Terms of use</a>", both.HtmlBody);
    }
}
