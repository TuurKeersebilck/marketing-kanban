using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Invites;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Users;

/// <summary>business-rules#Erasing someone (#240).</summary>
[Collection(DatabaseCollection.Name)]
public class UserErasureTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private const string OldName = "Zelda Oldname", Name = "Zelda Newname", Email = "zelda@example.test";
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));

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

    /// <summary>A second later every time, so history lines have an order.</summary>
    private HttpClient As(User user)
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        return Api.CreateClient().As(user.Id);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    /// <summary>Fails with the server's answer, not with a missing property later on.</summary>
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> request)
    {
        var r = await request;
        Assert.True(r.IsSuccessStatusCode, $"{r.RequestMessage!.Method} {r.RequestMessage.RequestUri}: {r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return r.StatusCode == HttpStatusCode.NoContent ? default : await Json(r);
    }

    private User _admin = null!, _bob = null!, _zelda = null!;
    private Guid _board, _column;
    private string Url => $"/api/boards/{_board}";

    private async Task SetUpAsync(string name = Name)
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _zelda = await TestUsers.AddAsync(NewContext(), Email);
        await RenameAsync(name);
        await NewContext().Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAt, _time.GetUtcNow().AddDays(-1))); // not the real clock's
        var board = await Ok(As(_admin).PostAsJsonAsync("/api/boards", new { name = "Social", prefix = "SOC" }));
        _board = board.GetProperty("id").GetGuid();
        _column = board.GetProperty("columns").EnumerateArray().First(c => c.GetProperty("name").GetString() == "To Do").GetProperty("id").GetGuid();
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/invites", new { email = _bob.Email, role = "Admin" }));
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/invites", new { email = _zelda.Email, role = "Admin" }));
    }

    private Task RenameAsync(string name) =>
        NewContext().Users.Where(u => u.Id == _zelda.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, name));
    private async Task<Guid> AddTicketAsync(User by, string title = "Plan") =>
        (await Ok(As(by).PostAsJsonAsync($"{Url}/tickets", new { columnId = _column, title }))).GetProperty("id").GetGuid();
    private async Task<Guid> AddCommentAsync(User by, Guid ticket, string body) =>
        (await Ok(As(by).PostAsJsonAsync($"{Url}/tickets/{ticket}/comments", new { body }))).GetProperty("id").GetGuid();
    private static string Mention(User user) => $"<span data-type=\"mention\" data-id=\"{user.Id}\">@someone</span>";

    private Task DisableAsync() => Ok(As(_admin).PostAsync($"/api/users/{_zelda.Id}/disable", null));
    private Task<HttpResponseMessage> EraseAsync(User? by = null, Guid? who = null) => As(by ?? _admin).PostAsync($"/api/users/{who ?? _zelda.Id}/erase", null);

    /// <summary>Every place in the database where this is in the text, as Table.Column: also ones added after this test was written.</summary>
    private async Task<List<string>> PlacesOfAsync(string text)
    {
        var db = NewContext();
        var columns = await db.Database.SqlQuery<string>($"""
            SELECT quote_ident(c.table_name) || '.' || quote_ident(c.column_name) AS "Value" FROM information_schema.columns c
            JOIN information_schema.tables t ON t.table_name = c.table_name AND t.table_schema = c.table_schema AND t.table_type = 'BASE TABLE'
            WHERE c.table_schema = 'public' AND c.data_type IN ('text', 'character varying', 'ARRAY', 'json', 'jsonb')
            """).ToListAsync();
        Assert.True(columns.Count > 40, "The columns weren't found.");
        var found = new List<string>();
        foreach (var column in columns)
        {
            var (table, name) = (column.Split('.')[0], column.Split('.')[1]);
#pragma warning disable EF1002 // names from the database itself
            if ((await db.Database.SqlQueryRaw<int>($"SELECT count(*)::int AS \"Value\" FROM {table} WHERE {name}::text ILIKE '%' || {{0}} || '%'", text).ToListAsync())[0] > 0)
#pragma warning restore EF1002
                found.Add(column.Replace("\"", ""));
        }
        return found;
    }

    /// <summary>Everything in the app that writes someone's name or address down somewhere.</summary>
    private async Task<(Guid Ticket, Guid Comment, Guid DeletedComment)> LeaveTracesAsync()
    {
        var ticket = await AddTicketAsync(_zelda);
        foreach (var path in new[] { "assignees", "watchers" })
            await Ok(As(_bob).PostAsJsonAsync($"{Url}/tickets/{ticket}/{path}", new { userId = _zelda.Id }));
        await Ok(As(_bob).DeleteAsync($"{Url}/tickets/{ticket}/assignees/{_zelda.Id}"));
        await Ok(As(_bob).PostAsJsonAsync($"{Url}/tickets/{ticket}/assignees", new { userId = _zelda.Id }));
        await Ok(As(_bob).PutAsJsonAsync($"{Url}/tickets/{ticket}/reporter", new { userId = _bob.Id }));
        await Ok(As(_bob).PutAsJsonAsync($"{Url}/tickets/{ticket}/reporter", new { userId = _zelda.Id }));

        var comment = await AddCommentAsync(_bob, ticket, $"<p>{Mention(_zelda)} and {Mention(_admin)}, look</p>");
        var deleted = await AddCommentAsync(_bob, ticket, $"<p>{Mention(_zelda)} was here</p>");
        await Ok(As(_bob).DeleteAsync($"{Url}/comments/{deleted}"));
        var hers = await AddCommentAsync(_zelda, ticket, "<p>Mine</p>");
        await Ok(As(_bob).DeleteAsync($"{Url}/comments/{hers}"));
        var deletion = await NewContext().Deletions.SingleAsync(d => d.ItemId == hers);
        await Ok(As(_bob).PostAsJsonAsync($"{Url}/deletions/{deletion.Id}/restore", new { }));

        var label = (await Ok(As(_zelda).PostAsJsonAsync($"{Url}/labels", new { name = "Launch", color = "Blue" }))).GetProperty("id").GetGuid();
        await Ok(As(_zelda).DeleteAsync($"{Url}/labels/{label}"));
        await DeleteForGoodAsync(As(_bob), label);

        object Recurring(params Guid[] assignees) => new
        {
            title = "Report", columnId = _column, frequency = "Daily", interval = 1, startDate = "2027-01-04", assigneeIds = assignees, labelIds = Array.Empty<Guid>(),
        };
        var recurring = (await Ok(As(_bob).PostAsJsonAsync($"{Url}/recurring", Recurring(_bob.Id)))).GetProperty("id").GetGuid();
        await Ok(As(_bob).PutAsJsonAsync($"{Url}/recurring/{recurring}", Recurring(_zelda.Id, _bob.Id)));
        await Ok(As(_bob).PutAsJsonAsync($"{Url}/recurring/{recurring}", Recurring(_zelda.Id)));

        await Ok(As(_admin).PutAsJsonAsync($"{Url}/members/{_zelda.Id}", new { role = "Member" }));
        await Ok(As(_admin).PutAsJsonAsync($"{Url}/members/{_zelda.Id}", new { role = "Admin" }));
        await Ok(As(_zelda).PostAsJsonAsync($"{Url}/invites", new { email = "guest@example.test", role = "Member" }));
        var token = SecureTokenOf(await NewContext().EmailMessages.SingleAsync(m => m.To == "guest@example.test"));
        await Ok(Api.CreateClient().PostAsJsonAsync("/api/invites/accept", new { token, displayName = "Guest", password = TestUsers.Password }));
        await NewContext().EmailMessages.ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Sent).SetProperty(m => m.HtmlBody, "").SetProperty(m => m.TextBody, ""));

        // Without a screen of their own to make them here.
        var db = NewContext();
        db.UserAvatars.Add(new UserAvatar { UserId = _zelda.Id, Content = [1], ContentType = "image/png" });
        db.UserLogins.Add(new IdentityUserLogin<Guid> { LoginProvider = "Google", ProviderKey = "zelda-at-google", ProviderDisplayName = "Google", UserId = _zelda.Id });
        db.PasswordResetTokens.Add(new PasswordResetToken { Id = Guid.NewGuid(), UserId = _zelda.Id, TokenHash = "h", ExpiresAt = _time.GetUtcNow(), CreatedAt = _time.GetUtcNow() });
        db.UserNotificationPreferences.Add(new UserNotificationPreference { UserId = _zelda.Id, Event = NotificationEvent.Commented, Enabled = true });
        db.FeedbackReports.Add(new FeedbackReport { Id = Guid.NewGuid(), Type = FeedbackType.Problem, Summary = "It is slow", ReporterId = _zelda.Id, CreatedAt = _time.GetUtcNow(), AppVersion = "0.13.0" });
        db.Invites.Add(new Invite
        {
            Id = Guid.NewGuid(), Email = "Zelda@Example.test", NormalizedEmail = _zelda.NormalizedEmail!, InvitedByUserId = _admin.Id, TokenHash = "t",
            ExpiresAt = _time.GetUtcNow(), CreatedAt = _time.GetUtcNow(), AcceptedAt = _time.GetUtcNow(),
        });
        db.EmailMessages.Add(new EmailMessage { Id = Guid.NewGuid(), DedupeKey = "queued", To = "Zelda@Example.test", Subject = "Hello", HtmlBody = "x", TextBody = "x", CreatedAt = _time.GetUtcNow(), NextAttemptAt = _time.GetUtcNow() });
        await db.Users.Where(u => u.Id == _zelda.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.HasAvatar, true));
        await db.SaveChangesAsync();
        return (ticket, comment, deleted);
    }

    private async Task<int> CleanUpAsync()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<InviteService>().CleanupAsync(default);
    }

    private static string SecureTokenOf(EmailMessage mail) => mail.TextBody.Split("/invite#")[1].Split([' ', '\r', '\n'])[0];

    [Fact]
    public async Task Nothing_in_the_database_says_who_it_was()
    {
        await SetUpAsync(OldName);
        await LeaveTracesAsync();
        await RenameAsync(Name); // the history still has the old name
        await AddCommentAsync(_bob, await AddTicketAsync(_bob), $"<p>{Mention(_zelda)}</p>");
        // The test only means something when they are there first.
        var before = await PlacesOfAsync(OldName);
        Assert.Equal(["BoardActivity.Name", "BoardActivity.NewValue", "BoardActivity.OldValue", "Comments.Body", "Comments.BodyText", "Deletions.Name", "EmailMessages.Subject",
            "TicketActivity.NewValue", "TicketActivity.OldValue"], before.Except(["InboxItems.Text", "PendingNotifications.Text"]).Order());
        await DisableAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await EraseAsync()).StatusCode);

        // The subject of an invitation from before a new name can't be told from another person's: it goes after 30 days.
        Assert.Equal(["EmailMessages.Subject"], await PlacesOfAsync(OldName));
        Assert.Empty(await PlacesOfAsync(Name));
        Assert.Empty(await PlacesOfAsync(Email));
        Assert.Empty(await PlacesOfAsync("zelda-at-google"));
        var db = NewContext();
        var user = await db.Users.SingleAsync(u => u.Id == _zelda.Id);
        Assert.Equal((User.ErasedName, null, null, null, false, true), (user.DisplayName, user.Email, user.UserName, user.PasswordHash, user.HasAvatar, user.IsDisabled));
        Assert.NotNull(user.ErasedAt);
        Assert.False(await db.UserAvatars.AnyAsync(a => a.UserId == user.Id) || await db.UserLogins.AnyAsync(l => l.UserId == user.Id)
            || await db.PasswordResetTokens.AnyAsync(t => t.UserId == user.Id) || await db.UserNotificationPreferences.AnyAsync(p => p.UserId == user.Id)
            || await db.InboxItems.AnyAsync(i => i.RecipientId == user.Id) || await db.PendingNotifications.AnyAsync(n => n.RecipientId == user.Id));
    }

    [Fact]
    public async Task An_invitation_they_sent_loses_their_name_in_the_list_of_sent_mail()
    {
        await SetUpAsync("Zoë 🎉 Newname");
        await LeaveTracesAsync();
        await DisableAsync();

        await Ok(EraseAsync());

        Assert.Equal("Deleted user invited you to Marketing Kanban", (await NewContext().EmailMessages.SingleAsync(m => m.To == "guest@example.test")).Subject);
    }

    [Fact]
    public async Task What_they_made_stays_under_another_name()
    {
        await SetUpAsync();
        var (ticket, comment, _) = await LeaveTracesAsync();
        await DisableAsync();

        await Ok(EraseAsync());

        var t = await Ok(As(_bob).GetAsync($"{Url}/tickets/{ticket}"));
        Assert.Equal("Plan", t.GetProperty("title").GetString());
        Assert.Equal(User.ErasedName, t.GetProperty("createdBy").GetProperty("displayName").GetString());
        var reporter = t.GetProperty("reporter");
        Assert.Equal((User.ErasedName, false), (reporter.GetProperty("displayName").GetString(), reporter.GetProperty("isDisabled").GetBoolean())); // not "Deleted user (disabled)"
        Assert.Empty(t.GetProperty("assignees").EnumerateArray());
        Assert.DoesNotContain(t.GetProperty("watchers").EnumerateArray(), w => w.GetProperty("id").GetGuid() == _zelda.Id);
        var comments = (await Ok(As(_bob).GetAsync($"{Url}/tickets/{ticket}/comments"))).EnumerateArray().ToList();
        Assert.Contains(comments, c => c.GetProperty("body").GetString() == "<p>Mine</p>" && c.GetProperty("author").GetProperty("displayName").GetString() == User.ErasedName);
        // The mention of someone else is untouched.
        Assert.Equal($"<p><span data-type=\"mention\" data-id=\"{_zelda.Id}\">@Deleted user</span> and <span data-type=\"mention\" data-id=\"{_admin.Id}\">@admin</span>, look</p>",
            comments.Single(c => c.GetProperty("id").GetGuid() == comment).GetProperty("body").GetString());
        Assert.Equal("@Deleted user and @admin, look", (await NewContext().Comments.SingleAsync(c => c.Id == comment)).BodyText); // what search looks in
        Assert.Equal("mentioned you: “@Deleted user and @admin , look”",
            (await NewContext().InboxItems.SingleAsync(i => i.CommentId == comment && i.RecipientId == _admin.Id)).Text);

        var history = (await Ok(As(_bob).GetAsync($"{Url}/activity"))).EnumerateArray().ToList();
        string? Last(string detail, string value) => history.First(a => a.GetProperty("detail").GetString() == detail).GetProperty(value).GetString();
        Assert.Equal(("bob, Deleted user", "Deleted user"), (Last("Assignees", "oldValue"), Last("Assignees", "newValue")));
        Assert.Contains(history, a => a.GetProperty("action").GetString() == "Joined" && a.GetProperty("oldValue").GetString() == User.ErasedName && a.GetProperty("newValue").GetString() == "Member");
        Assert.Equal(["Deleted", "Deleted user"], history.Where(a => a.GetProperty("subject").GetString() == "Member").Take(1)
            .SelectMany(a => new[] { a.GetProperty("action").GetString(), a.GetProperty("name").GetString() }));
    }

    [Fact]
    public async Task An_erased_person_cant_be_found_or_used_anymore()
    {
        await SetUpAsync();
        var (ticket, _, _) = await LeaveTracesAsync();
        await DisableAsync();
        await Ok(EraseAsync());

        Assert.DoesNotContain((await Ok(As(_admin).GetAsync("/api/users"))).EnumerateArray(), u => u.GetProperty("id").GetGuid() == _zelda.Id);
        Assert.Empty((await Ok(As(_admin).GetAsync("/api/users/lookup?q=deleted"))).EnumerateArray());
        foreach (var list in new[] { "members", "assignable-users", "activity/people" })
            Assert.DoesNotContain(_zelda.Id.ToString(), await As(_admin).GetStringAsync($"{Url}/{list}"));
        Assert.False((await As(_bob).PostAsJsonAsync($"{Url}/tickets/{ticket}/assignees", new { userId = _zelda.Id })).IsSuccessStatusCode);
        foreach (var change in new[] { "enable", "disable", "erase" })
            Assert.Equal("USER_NOT_FOUND", await Code(await As(_admin).PostAsync($"/api/users/{_zelda.Id}/{change}", null)));
        Assert.Equal("USER_NOT_FOUND", await Code(await As(_admin).PutAsJsonAsync($"/api/users/{_zelda.Id}/role", new { role = "Admin" })));
    }

    [Fact]
    public async Task The_same_address_can_be_invited_again_as_a_new_person()
    {
        await SetUpAsync();
        await DisableAsync();
        await Ok(EraseAsync());

        var result = await Ok(As(_admin).PostAsJsonAsync($"{Url}/invites", new { email = Email, role = "Member" }));
        Assert.Equal("Invited", result.GetProperty("outcome").GetString());
        var token = SecureTokenOf(await NewContext().EmailMessages.SingleAsync(m => m.To == Email));
        await Ok(Api.CreateClient().PostAsJsonAsync("/api/invites/accept", new { token, displayName = Name, password = TestUsers.Password }));

        Assert.NotEqual(_zelda.Id, (await NewContext().Users.SingleAsync(u => u.Email == Email)).Id);
        // Erasing two people gives no trouble with the unique address.
        await Ok(As(_admin).PostAsync($"/api/users/{_bob.Id}/disable", null));
        await Ok(EraseAsync(who: _bob.Id));
    }

    [Fact]
    public async Task Only_a_workspace_admin_and_only_someone_who_is_disabled()
    {
        await SetUpAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await EraseAsync(_bob)).StatusCode);
        Assert.Equal("USER_NOT_DISABLED", await Code(await EraseAsync()));
        Assert.Equal("USER_NOT_DISABLED", await Code(await EraseAsync(who: _admin.Id))); // yourself: you can't be disabled
        Assert.Equal("USER_NOT_FOUND", await Code(await EraseAsync(who: Guid.NewGuid())));
        Assert.Equal(Name, (await NewContext().Users.SingleAsync(u => u.Id == _zelda.Id)).DisplayName);
    }

    [Fact]
    public async Task Enabling_someone_while_they_are_erased_doesnt_bring_them_back()
    {
        await SetUpAsync();
        await DisableAsync();

        var response = await WhileWaitingAsync(db => db.Users.Where(u => u.Id == _zelda.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, u => u.DisplayName)),
            () => As(_admin).PostAsync($"/api/users/{_zelda.Id}/enable", null),
            db => db.Users.Where(u => u.Id == _zelda.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.ErasedAt, _time.GetUtcNow()).SetProperty(u => u.ConcurrencyStamp, "new")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.True((await NewContext().Users.SingleAsync(u => u.Id == _zelda.Id)).IsDisabled);
    }

    /// <summary>Someone who can't be mentioned anymore stays a mention in a comment they were already in, or their name couldn't be found.</summary>
    [Fact]
    public async Task A_comment_that_was_edited_after_they_left_loses_the_name_too()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync(_bob);
        var comment = await AddCommentAsync(_bob, ticket, $"<p>{Mention(_zelda)} lok</p>");
        await DisableAsync();
        string Body(string text) => $"<p>{Mention(_zelda)} {text}</p>";
        var edited = await Ok(As(_bob).PutAsJsonAsync($"{Url}/comments/{comment}", new { body = Body("look") }));
        Assert.Equal($"<p><span data-type=\"mention\" data-id=\"{_zelda.Id}\">@{Name}</span> look</p>", edited.GetProperty("body").GetString());
        Assert.Equal(1, await NewContext().InboxItems.CountAsync(i => i.RecipientId == _zelda.Id)); // told once, not again

        await Ok(EraseAsync());

        Assert.Empty(await PlacesOfAsync(Name));
        edited = await Ok(As(_bob).PutAsJsonAsync($"{Url}/comments/{comment}", new { body = Body("look!") })); // a page from before still has the name
        Assert.Equal($"<p><span data-type=\"mention\" data-id=\"{_zelda.Id}\">@Deleted user</span> look!</p>", edited.GetProperty("body").GetString());
    }

    private Task LockAddressAsync(AppDbContext db, string email)
    {
        var key = "invite:" + email.ToUpperInvariant();
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))");
    }

    /// <summary>Accepting an invitation writes down who sent it, under the lock of its address and not of the board.</summary>
    [Fact]
    public async Task An_invitation_of_theirs_that_is_being_accepted_is_waited_for()
    {
        await SetUpAsync();
        await Ok(As(_zelda).PostAsJsonAsync($"{Url}/invites", new { email = "guest@example.test", role = "Member" }));
        await DisableAsync();

        var response = await WhileWaitingAsync(db => LockAddressAsync(db, "guest@example.test"), () => EraseAsync(), db =>
        {
            db.BoardActivity.Add(new BoardActivity
            {
                Id = Guid.NewGuid(), BoardId = _board, Subject = BoardSubject.Member, Action = BoardAction.Joined, Name = "Guest", OldValue = Name,
                OldPeople = [_zelda.Id], NewValue = "Member", CreatedAt = _time.GetUtcNow(),
            });
            return db.SaveChangesAsync();
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(User.ErasedName, (await NewContext().BoardActivity.SingleAsync(a => a.Name == "Guest")).OldValue);
    }

    /// <summary>The other way around: accepting waits for the erase, and then reads who sent it.</summary>
    [Fact]
    public async Task An_invitation_of_theirs_accepted_right_after_has_the_new_name()
    {
        await SetUpAsync();
        await Ok(As(_zelda).PostAsJsonAsync($"{Url}/invites", new { email = "guest@example.test", role = "Member" }));
        var token = SecureTokenOf(await NewContext().EmailMessages.SingleAsync(m => m.To == "guest@example.test"));

        var response = await WhileWaitingAsync(db => LockAddressAsync(db, "guest@example.test"),
            () => Api.CreateClient().PostAsJsonAsync("/api/invites/accept", new { token, displayName = "Guest", password = TestUsers.Password }),
            db => db.Users.Where(u => u.Id == _zelda.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, User.ErasedName)));

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(User.ErasedName, (await NewContext().BoardActivity.SingleAsync(a => a.Name == "Guest")).OldValue);
    }

    [Fact]
    public async Task An_invitation_that_still_has_to_go_out_doesnt_say_who_sent_it()
    {
        await SetUpAsync("Zelda & Co");
        await Ok(As(_zelda).PostAsJsonAsync($"{Url}/invites", new { email = "guest@example.test", role = "Member" }));
        await DisableAsync();

        await Ok(EraseAsync());

        var mail = await NewContext().EmailMessages.SingleAsync(m => m.To == "guest@example.test");
        Assert.Equal((EmailStatus.Pending, "Deleted user invited you to Marketing Kanban"), (mail.Status, mail.Subject));
        Assert.Contains("Deleted user invited you to join Marketing Kanban.", mail.TextBody);
        Assert.Contains("Deleted user invited you to join Marketing Kanban.", mail.HtmlBody);
        Assert.DoesNotContain("Zelda", mail.Subject + mail.TextBody + mail.HtmlBody);
        Assert.Contains("/invite#", mail.HtmlBody); // the link still works
    }

    /// <summary>Someone else had this name before this account was made.</summary>
    [Fact]
    public async Task A_line_from_before_the_account_existed_isnt_about_them()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync(_bob);
        var made = (await NewContext().Users.SingleAsync(u => u.Id == _zelda.Id)).CreatedAt;
        var db = NewContext();
        foreach (var (at, step) in new[] { (made.AddMinutes(-1), 1), (made.AddMinutes(1), 2) })
        {
            db.TicketActivity.Add(new TicketActivity { Id = Guid.NewGuid(), Step = step, TicketId = ticket, BoardId = _board, Type = TicketActivityType.AssigneeAdded, NewValue = Name, CreatedAt = at });
            db.BoardActivity.Add(new BoardActivity { Id = Guid.NewGuid(), Step = step, BoardId = _board, Subject = BoardSubject.Member, Action = BoardAction.Added, Name = Name, NewValue = "Member", CreatedAt = at });
            db.BoardActivity.Add(new BoardActivity { Id = Guid.NewGuid(), Step = step, BoardId = _board, Subject = BoardSubject.RecurringTicket, Action = BoardAction.Changed, Detail = BoardDetail.Assignees, Name = "Weekly", OldValue = Name, CreatedAt = at });
        }
        await db.SaveChangesAsync();
        await db.Users.Where(u => u.Id == _zelda.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAt, made));
        await using (var migrating = NewContext())
        {
            var migrator = migrating.GetService<IMigrator>();
            await migrator.MigrateAsync("LegalTexts");
            await migrator.MigrateAsync();
        }
        Assert.Equal([null, _zelda.Id], await NewContext().TicketActivity.Where(a => a.Type == TicketActivityType.AssigneeAdded).OrderBy(a => a.Step).Select(a => a.NewPersonId).ToListAsync());
        await DisableAsync();

        await Ok(EraseAsync());

        Assert.Equal([Name, User.ErasedName], await NewContext().TicketActivity.Where(a => a.Type == TicketActivityType.AssigneeAdded).OrderBy(a => a.Step).Select(a => a.NewValue).ToListAsync());
        Assert.Equal([Name, User.ErasedName], await NewContext().BoardActivity.Where(a => a.Name == "Weekly").OrderBy(a => a.Step).Select(a => a.OldValue).ToListAsync());
        Assert.Equal(1, await NewContext().BoardActivity.CountAsync(a => a.Subject == BoardSubject.Member && a.Name == Name));
    }

    [Fact]
    public async Task The_cleanup_leaves_an_invitation_that_is_sent_again_at_that_moment()
    {
        await SetUpAsync();
        await Ok(As(_admin).PostAsJsonAsync("/api/invites", new { email = "never@example.test", workspaceRole = "Member" }));
        _time.Advance(TimeSpan.FromDays(60));

        var removed = await WhileWaitingAsync(db => LockAddressAsync(db, "never@example.test"), CleanUpAsync,
            db => db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, _time.GetUtcNow().AddDays(7))));

        Assert.Equal(0, removed);
        Assert.Equal(1, await NewContext().Invites.CountAsync());
    }

    [Fact]
    public async Task A_mention_in_a_comment_as_long_as_it_may_be_doesnt_stop_it()
    {
        await SetUpAsync("Zo");
        var ticket = await AddTicketAsync(_bob);
        var mention = $"<p><span data-type=\"mention\" data-id=\"{_zelda.Id}\">@Zo</span>";
        var body = mention + new string('x', Comment.MaxBodyLength - mention.Length - 4) + "</p>";
        var comment = await AddCommentAsync(_bob, ticket, body);
        await DisableAsync();

        await Ok(EraseAsync());

        Assert.Equal(body.Replace("@Zo<", "@?<"), (await NewContext().Comments.SingleAsync(c => c.Id == comment)).Body);
    }

    /// <summary>Lines from before #240: the migration finds whose name it is when only one person has it, and erasing goes by the name for the rest.</summary>
    [Fact]
    public async Task History_from_before_the_update_loses_the_name_too()
    {
        await SetUpAsync();
        await LeaveTracesAsync();
        await using (var db = NewContext())
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("LegalTexts");
            await migrator.MigrateAsync();
        }
        var lines = await NewContext().TicketActivity.Where(a => a.OldValue == Name || a.NewValue == Name).ToListAsync();
        Assert.NotEmpty(lines);
        Assert.All(lines, a => Assert.Equal(_zelda.Id, a.OldValue == Name ? a.OldPersonId : a.NewPersonId));
        Assert.All(await NewContext().BoardActivity.Where(a => a.Subject == BoardSubject.Member && a.Name == Name).ToListAsync(), a => Assert.Equal(_zelda.Id, a.PersonId));

        // As if two people were called that at the time. A longer name with theirs in it is someone else's.
        await NewContext().TicketActivity.ExecuteUpdateAsync(s => s.SetProperty(a => a.OldPersonId, (Guid?)null).SetProperty(a => a.NewPersonId, (Guid?)null));
        await NewContext().BoardActivity.ExecuteUpdateAsync(s => s.SetProperty(a => a.PersonId, (Guid?)null));
        var other = NewContext();
        other.BoardActivity.Add(new BoardActivity
        {
            Id = Guid.NewGuid(), BoardId = _board, Subject = BoardSubject.RecurringTicket, Action = BoardAction.Changed, Detail = BoardDetail.Assignees, Name = "Other",
            OldValue = $"Anna {Name}, {Name}, {Name}-Smith", CreatedAt = _time.GetUtcNow(),
        });
        await other.SaveChangesAsync();
        await DisableAsync();

        await Ok(EraseAsync());

        Assert.Equal($"Anna {Name}, Deleted user, {Name}-Smith", (await NewContext().BoardActivity.SingleAsync(a => a.Name == "Other")).OldValue);
        Assert.Equal(["BoardActivity.OldValue"], await PlacesOfAsync(Name)); // those longer names
        Assert.False(await NewContext().BoardActivity.AnyAsync(a => a.Name != "Other" && a.OldValue!.Contains(Name)));
    }

    [Fact]
    public async Task The_migration_leaves_a_name_two_people_have_alone()
    {
        await SetUpAsync();
        await LeaveTracesAsync();
        await using var db = NewContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("LegalTexts");
        await db.Database.ExecuteSqlAsync($"""UPDATE "Users" SET "DisplayName" = {Name} WHERE "Id" = {_bob.Id}""");
        await migrator.MigrateAsync();

        Assert.False(await NewContext().TicketActivity.AnyAsync(a => a.OldPersonId == _zelda.Id || a.NewPersonId == _zelda.Id));
    }

    [Fact]
    public async Task Invitations_nobody_accepted_go_30_days_after_they_expired()
    {
        await SetUpAsync();
        await Ok(As(_admin).PostAsJsonAsync("/api/invites", new { email = "never@example.test", workspaceRole = "Member" }));
        await Ok(As(_admin).PostAsJsonAsync("/api/invites", new { email = "joined@example.test", workspaceRole = "Member" }));
        await NewContext().Invites.Where(i => i.Email == "joined@example.test").ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, _time.GetUtcNow()));
        var expired = (await NewContext().Invites.SingleAsync(i => i.Email == "never@example.test")).ExpiresAt;
        _time.SetUtcNow(expired + TimeSpan.FromDays(30));
        Assert.Equal(0, await CleanUpAsync()); // not yet: it can still be sent again
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await CleanUpAsync());
        Assert.Equal("joined@example.test", (await NewContext().Invites.SingleAsync()).Email);
    }
}
