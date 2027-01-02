using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Notifications;

/// <summary>business-rules#Comments, Mentions (#94): who can be mentioned, what is stored, who gets "mentioned you" and when.</summary>
[Collection(DatabaseCollection.Name)]
public class MentionTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero));

    private sealed class Factory(string cs, TimeProvider time) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton(time);
            });
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs, _time));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _author = null!, _watcher = null!, _carol = null!, _outsider = null!, _admin = null!;
    private Board _board = null!;
    private Guid _ticket;

    /// <summary>Author creates the ticket (and watches it); Watcher watches too; Carol is on the board but doesn't watch; Outsider is on no board; Admin is a Workspace Admin.</summary>
    private async Task SetUpAsync()
    {
        _author = await TestUsers.AddAsync(NewContext(), "author@example.test");
        _watcher = await TestUsers.AddAsync(NewContext(), "watcher@example.test");
        _carol = await TestUsers.AddAsync(NewContext(), "carol@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var user in new[] { _author, _watcher, _carol })
            _board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
        var todo = _board.Columns.Single(c => c.Name == "To Do").Id;
        _ticket = (await Json(await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets",
            new { columnId = todo, title = "Launch campaign" }))).GetProperty("id").GetGuid();
        await As(_watcher).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/watchers", new { userId = _watcher.Id });
    }

    private static string Mention(User user, string label = "someone") =>
        $"<span data-type=\"mention\" data-id=\"{user.Id}\" data-label=\"{label}\" class=\"x\">@{label}</span>";

    private Task<HttpResponseMessage> Comment(string body, User? by = null) =>
        As(by ?? _author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/comments", new { body });

    private Task<HttpResponseMessage> Edit(Guid id, string body, User? by = null) =>
        As(by ?? _author).PutAsJsonAsync($"/api/boards/{_board.Id}/comments/{id}", new { body });

    private List<PendingNotification> Pending(NotificationEvent e) =>
        NewContext().PendingNotifications.AsNoTracking().Where(p => p.Event == e).ToList();

    private async Task<int> Digest()
    {
        _time.Advance(NotificationDigestProcessor.Window);
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDigestProcessor>().ProcessDueAsync(CancellationToken.None);
    }

    private List<EmailMessage> MailsTo(User user) =>
        NewContext().EmailMessages.AsNoTracking().Where(m => m.DedupeKey.StartsWith("notify:") && m.To == user.Email).ToList();

    [Fact]
    public async Task A_mention_is_stored_with_the_current_name_and_only_for_people_who_can_be_on_the_board()
    {
        await SetUpAsync();

        var r = await Comment($"<p>Hi {Mention(_carol, "Not Carol")} and {Mention(_admin)} and {Mention(_outsider, "Out")}</p>");

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var body = (await Json(r)).GetProperty("body").GetString()!;
        Assert.Contains($"<span data-type=\"mention\" data-id=\"{_carol.Id}\">@{_carol.DisplayName}</span>", body);
        Assert.Contains($"<span data-type=\"mention\" data-id=\"{_admin.Id}\">@{_admin.DisplayName}</span>", body);
        Assert.DoesNotContain(_outsider.Id.ToString(), body); // on no board of this one: plain text
        Assert.Contains("@Out", body);
        Assert.DoesNotContain("class", body);
        Assert.DoesNotContain("data-label", body);
        Assert.Equal(new[] { _admin.Id, _carol.Id }.Order(), Pending(NotificationEvent.Mentioned).Select(p => p.RecipientId).Order());
    }

    [Fact]
    public async Task A_disabled_user_cant_be_mentioned()
    {
        await SetUpAsync();
        await using (var db = NewContext())
            await db.Users.Where(u => u.Id == _carol.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));

        var body = (await Json(await Comment($"<p>{Mention(_carol, "Carol")}</p>"))).GetProperty("body").GetString()!;

        Assert.Equal("<p>@Carol</p>", body);
        Assert.Empty(Pending(NotificationEvent.Mentioned));
    }

    [Fact]
    public async Task A_ticket_with_a_mention_keeps_an_email_and_five_minutes_of_its_own()
    {
        await SetUpAsync();
        var (todo, done) = (_board.Columns.Single(c => c.Name == "To Do").Id, _board.Columns.Single(c => c.Name == "Done").Id);
        var others = new List<Guid>();
        foreach (var title in new[] { "Newsletter", "Poster" })
        {
            others.Add((await Json(await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets", new { columnId = todo, title }))).GetProperty("id").GetGuid());
            await As(_watcher).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{others[^1]}/watchers", new { userId = _watcher.Id });
        }
        foreach (var ticket in others)
            await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}/move", new { columnId = done });
        _time.Advance(TimeSpan.FromMinutes(1));
        await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/move", new { columnId = done });
        await Comment($"<p>{Mention(_watcher)} can you check?</p>");

        _time.Advance(TimeSpan.FromMinutes(-1) + NotificationDigestProcessor.Window);
        using (var scope = Api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<NotificationDigestProcessor>().ProcessDueAsync(CancellationToken.None);
        var list = Assert.Single(MailsTo(_watcher));
        Assert.Equal("2 tickets updated", list.Subject);
        Assert.DoesNotContain("Launch campaign", list.TextBody); // still collecting

        await Digest();
        var own = Assert.Single(MailsTo(_watcher), m => m.Id != list.Id);
        Assert.Equal("SOC-001 Launch campaign", own.Subject);
        Assert.Contains("2 updates to SOC-001", own.TextBody); // with its other change, as before
        Assert.Contains("author moved it from To Do to Done", own.TextBody);
        Assert.Contains("author mentioned you", own.TextBody);
        Assert.Empty(NewContext().PendingNotifications);
    }

    [Fact]
    public async Task A_mention_switched_off_before_the_email_goes_doesnt_set_its_ticket_apart()
    {
        await SetUpAsync();
        var (todo, done) = (_board.Columns.Single(c => c.Name == "To Do").Id, _board.Columns.Single(c => c.Name == "Done").Id);
        var other = (await Json(await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets", new { columnId = todo, title = "Newsletter" }))).GetProperty("id").GetGuid();
        await As(_watcher).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{other}/watchers", new { userId = _watcher.Id });
        foreach (var ticket in new[] { _ticket, other })
            await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}/move", new { columnId = done });
        await Comment($"<p>{Mention(_watcher)} can you check?</p>");
        await As(_watcher).PutAsJsonAsync("/api/me/notifications/Mentioned", new { enabled = false });

        await Digest();

        var mail = Assert.Single(MailsTo(_watcher));
        Assert.Equal("2 tickets updated", mail.Subject);
        Assert.DoesNotContain("mentioned you", mail.TextBody);
        Assert.Empty(NewContext().PendingNotifications);
    }

    [Fact]
    public async Task Someone_mentioned_gets_mentioned_you_watching_or_not_and_a_watcher_not_also_commented()
    {
        await SetUpAsync();

        await Comment($"<p>{Mention(_carol)} {Mention(_watcher)} {Mention(_author)} please check</p>");

        // The author mentioning themselves gets nothing; the mentioned watcher only "mentioned you".
        Assert.Equal(new[] { _carol.Id, _watcher.Id }.Order(), Pending(NotificationEvent.Mentioned).Select(p => p.RecipientId).Order());
        Assert.Empty(Pending(NotificationEvent.Commented));

        Assert.Equal(2, await Digest());
        var carolMail = Assert.Single(MailsTo(_carol)); // doesn't watch
        Assert.Contains($"author mentioned you: “@{_carol.DisplayName} @{_watcher.DisplayName} @{_author.DisplayName} please check”", carolMail.TextBody);
        Assert.Contains("You get this because you were mentioned on SOC-001", carolMail.TextBody);
        Assert.Single(MailsTo(_watcher));
        Assert.Empty(MailsTo(_author));
    }

    [Fact]
    public async Task An_edit_notifies_only_people_newly_mentioned_and_nobody_twice()
    {
        await SetUpAsync();
        var id = (await Json(await Comment($"<p>{Mention(_carol)}</p>"))).GetProperty("id").GetGuid();
        Assert.Single(Pending(NotificationEvent.Mentioned));

        await Edit(id, $"<p>{Mention(_carol)} and {Mention(_admin)}</p>");
        await Edit(id, "<p>nobody</p>");
        await Edit(id, $"<p>{Mention(_carol)} {Mention(_admin)} again</p>"); // taken out and put back

        var mentioned = Pending(NotificationEvent.Mentioned);
        Assert.Equal(new[] { _admin.Id, _carol.Id }.Order(), mentioned.Select(p => p.RecipientId).Order());
        Assert.DoesNotContain(Pending(NotificationEvent.Commented), p => p.RecipientId == _carol.Id);
    }

    [Fact]
    public async Task Switching_mentions_off_stops_the_email_and_turning_it_on_later_sends_no_old_ones()
    {
        await SetUpAsync();
        await using (var db = NewContext())
        {
            db.Set<UserNotificationPreference>().Add(new UserNotificationPreference
            {
                UserId = _carol.Id, Event = NotificationEvent.Mentioned, Enabled = false,
            });
            await db.SaveChangesAsync();
        }
        var id = (await Json(await Comment($"<p>{Mention(_carol)}</p>"))).GetProperty("id").GetGuid();
        await Digest();
        Assert.Empty(MailsTo(_carol));

        await using (var db = NewContext())
            await db.Set<UserNotificationPreference>().Where(p => p.UserId == _carol.Id).ExecuteDeleteAsync();
        await Edit(id, $"<p>{Mention(_carol)} edited</p>");
        await Digest();

        Assert.Empty(MailsTo(_carol));
    }

    [Fact]
    public async Task A_watcher_who_switched_mentions_off_still_gets_the_comment()
    {
        await SetUpAsync();
        await using (var db = NewContext())
        {
            db.Set<UserNotificationPreference>().Add(new UserNotificationPreference
            {
                UserId = _watcher.Id, Event = NotificationEvent.Mentioned, Enabled = false,
            });
            await db.SaveChangesAsync();
        }

        await Comment($"<p>{Mention(_watcher)} please check</p>");

        Assert.Empty(Pending(NotificationEvent.Mentioned));
        Assert.Equal([_watcher.Id], Pending(NotificationEvent.Commented).Select(p => p.RecipientId));
        await Digest();
        Assert.Contains("author commented:", Assert.Single(MailsTo(_watcher)).TextBody);
    }

    [Fact]
    public async Task A_mention_and_an_assignment_in_one_email_say_both_in_the_footer()
    {
        await SetUpAsync();
        await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/assignees", new { userId = _carol.Id });
        await As(_carol).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/watchers/{_carol.Id}"); // assignees watch automatically
        await Comment($"<p>{Mention(_carol)}</p>");

        await Digest();

        Assert.Contains("You get this because you were mentioned on and assigned to SOC-001", Assert.Single(MailsTo(_carol)).TextBody);
    }

    [Fact]
    public async Task Someone_removed_from_the_board_before_the_digest_gets_nothing()
    {
        await SetUpAsync();
        await Comment($"<p>{Mention(_carol)}</p>");
        await using (var db = NewContext())
            await db.BoardMembers.Where(m => m.UserId == _carol.Id).ExecuteDeleteAsync();

        await Digest();

        Assert.Empty(MailsTo(_carol));
    }

    private List<InboxItem> Bell(User user) =>
        NewContext().InboxItems.AsNoTracking().Where(i => i.RecipientId == user.Id && i.CommentId != null).ToList();

    [Fact]
    public async Task A_deleted_comment_leaves_the_bell_and_the_mail_that_still_has_to_go_out()
    {
        await SetUpAsync();
        await Comment("<p>Keep this one</p>");
        var wrong = (await Json(await Comment($"<p>{Mention(_carol)} wrong ticket, confidential</p>"))).GetProperty("id").GetGuid();
        Assert.Single(Bell(_carol));
        Assert.Equal(2, Bell(_watcher).Count);

        Assert.Equal(HttpStatusCode.NoContent, (await As(_author).DeleteAsync($"/api/boards/{_board.Id}/comments/{wrong}")).StatusCode);

        Assert.Empty(Bell(_carol));
        Assert.Contains("Keep this one", Assert.Single(Bell(_watcher)).Text);
        Assert.Equal(1, await Digest());
        Assert.Empty(MailsTo(_carol));
        var mail = Assert.Single(MailsTo(_watcher));
        Assert.Contains("Keep this one", mail.TextBody);
        Assert.DoesNotContain("confidential", mail.TextBody);
    }

    [Fact]
    public async Task An_edited_comment_is_mailed_and_shown_with_its_new_text()
    {
        await SetUpAsync();
        var id = (await Json(await Comment($"<p>{Mention(_carol)} the budget is 5000</p>"))).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await Edit(id, $"<p>{Mention(_carol)} {Mention(_admin)} see the brief</p>")).StatusCode);

        foreach (var user in new[] { _carol, _admin })
            Assert.Equal($"mentioned you: “@{_carol.DisplayName} @{_admin.DisplayName} see the brief”", Assert.Single(Bell(user)).Text);
        Assert.StartsWith("commented: “", Assert.Single(Bell(_watcher)).Text);
        Assert.Equal(3, await Digest());
        foreach (var user in new[] { _carol, _watcher, _admin })
        {
            var mail = Assert.Single(MailsTo(user));
            Assert.Contains("see the brief", mail.TextBody);
            Assert.DoesNotContain("5000", mail.TextBody);
        }
    }

    [Fact]
    public async Task Someone_taken_out_of_a_comment_is_not_told_anymore()
    {
        await SetUpAsync();
        var id = (await Json(await Comment($"<p>{Mention(_carol)} {Mention(_admin)} salary list</p>"))).GetProperty("id").GetGuid();

        await Edit(id, $"<p>{Mention(_admin)} see the list</p>");

        Assert.Empty(Bell(_carol));
        Assert.Single(Bell(_admin));
        await Digest();
        Assert.Empty(MailsTo(_carol));
        Assert.Contains("see the list", Assert.Single(MailsTo(_admin)).TextBody);
        // Put back: a new mention.
        await Edit(id, $"<p>{Mention(_carol)} {Mention(_admin)} see the list</p>");
        Assert.Single(Bell(_carol));
        await Digest();
        Assert.Single(MailsTo(_carol));
        Assert.Single(MailsTo(_admin));
    }

    [Fact]
    public async Task Someone_mailed_already_is_not_mailed_again_when_the_mention_is_put_back()
    {
        await SetUpAsync();
        var id = (await Json(await Comment($"<p>{Mention(_carol)} first</p>"))).GetProperty("id").GetGuid();
        await Digest();
        await Edit(id, "<p>second</p>");
        Assert.Empty(Bell(_carol));
        await Edit(id, $"<p>{Mention(_carol)} third</p>");
        await Digest();
        Assert.Single(MailsTo(_carol));
    }

    [Fact]
    public async Task Correcting_a_typo_keeps_the_notice_of_someone_who_is_off_the_board_for_now()
    {
        await SetUpAsync();
        var id = (await Json(await Comment($"<p>{Mention(_carol)} frist</p>"))).GetProperty("id").GetGuid();
        await As(_admin).PostAsync($"/api/users/{_carol.Id}/disable", null);

        await Edit(id, $"<p>{Mention(_carol)} first</p>");
        await Edit(id, $"<p>{Mention(_carol)} first!</p>"); // still a mention (#240), so the author sends it again

        Assert.StartsWith("mentioned you", Assert.Single(Bell(_carol)).Text);
        Assert.Single(Pending(NotificationEvent.Mentioned));

        // An edit from before #240 made it plain text: that isn't taking it out either.
        await NewContext().Comments.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Body, $"<p>@{_carol.DisplayName} first!</p>"));
        await Edit(id, $"<p>@{_carol.DisplayName} first.</p>");
        Assert.Single(Bell(_carol));
        Assert.Single(Pending(NotificationEvent.Mentioned));
    }

    [Fact]
    public async Task A_watcher_taken_out_of_a_comment_still_hears_once_that_someone_commented()
    {
        await SetUpAsync();
        var id = (await Json(await Comment($"<p>{Mention(_watcher)} first</p>"))).GetProperty("id").GetGuid();

        await Edit(id, "<p>second</p>");
        var item = Assert.Single(Bell(_watcher));
        Assert.Equal((NotificationEvent.Commented, "commented: “second”"), (item.Event, item.Text));

        // Mentioned after all and taken out again: "commented" is there already.
        await Edit(id, $"<p>{Mention(_watcher)} third</p>");
        Assert.Equal(2, Bell(_watcher).Count);
        await Edit(id, "<p>fourth</p>");
        Assert.Equal("commented: “fourth”", Assert.Single(Bell(_watcher)).Text);
        await Digest();
        var mail = Assert.Single(MailsTo(_watcher)).TextBody;
        Assert.Contains("fourth", mail);
        Assert.DoesNotContain("mentioned you", mail);
        Assert.Equal(mail.IndexOf("commented", StringComparison.Ordinal), mail.LastIndexOf("commented", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_watcher_without_comment_emails_gets_none_after_being_taken_out()
    {
        await SetUpAsync();
        await using (var db = NewContext())
        {
            db.Set<UserNotificationPreference>().Add(new UserNotificationPreference { UserId = _watcher.Id, Event = NotificationEvent.Commented, Enabled = false });
            await db.SaveChangesAsync();
        }
        var id = (await Json(await Comment($"<p>{Mention(_watcher)} first</p>"))).GetProperty("id").GetGuid();
        await Edit(id, "<p>second</p>");
        await Digest();
        Assert.Empty(MailsTo(_watcher));
        Assert.Equal(NotificationEvent.Commented, Assert.Single(Bell(_watcher)).Event);
    }

    [Fact]
    public async Task Deleting_a_comment_leaves_other_notifications_and_older_ones_alone()
    {
        await SetUpAsync();
        var id = (await Json(await Comment("<p>First</p>"))).GetProperty("id").GetGuid();
        await using (var db = NewContext())
        {
            // From before #216: not linked to a comment.
            db.InboxItems.Add(new InboxItem { Id = Guid.NewGuid(), RecipientId = _watcher.Id, TicketId = _ticket, ActorId = _author.Id, Event = NotificationEvent.Commented, Text = "commented: “old”", CreatedAt = _time.GetUtcNow() });
            await db.SaveChangesAsync();
        }
        await As(_author).DeleteAsync($"/api/boards/{_board.Id}/comments/{id}");
        Assert.Equal("commented: “old”", Assert.Single(NewContext().InboxItems.Where(i => i.RecipientId == _watcher.Id && i.Event == NotificationEvent.Commented)).Text);
    }

    [Fact]
    public async Task A_comment_deleted_while_it_is_edited_gives_404_and_notifies_nobody()
    {
        await SetUpAsync();
        var id = (await Json(await Comment("<p>First</p>"))).GetProperty("id").GetGuid();
        for (var i = 0; i < 5; i++)
        {
            var edit = Edit(id, $"<p>{Mention(_carol)} again {i}</p>");
            var delete = As(_author).DeleteAsync($"/api/boards/{_board.Id}/comments/{id}");
            await Task.WhenAll(edit, delete);
            Assert.Contains((await edit).StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
            Assert.Equal(HttpStatusCode.NoContent, (await delete).StatusCode);
            Assert.Empty(Bell(_carol));
            Assert.Empty(Pending(NotificationEvent.Mentioned));
            id = (await Json(await Comment("<p>Next</p>"))).GetProperty("id").GetGuid();
        }
    }
}
