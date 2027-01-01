using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Imports;

/// <summary>A new board from a Trello export (#255, business-rules#Import from Trello). Made-up content, in the shape of a real export.</summary>
[Collection(DatabaseCollection.Name)]
public class TrelloImportTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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
    private User _ann = null!, _bob = null!;

    private async Task PeopleAsync()
    {
        _ann = await TestUsers.AddAsync(Db, "ann@example.test", WorkspaceRole.Admin);
        _bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var db = NewContext();
        await db.Workspaces.ExecuteUpdateAsync(s => s.SetProperty(w => w.TimeZone, "Europe/Brussels"));
    }

    private static object Card(string id, string list, double pos, int number, string name = "Card", string desc = "", bool closed = false, string? due = null,
        bool dueComplete = false, bool isTemplate = false, string[]? idLabels = null, string[]? idMembers = null, object[]? attachments = null, object[]? customFieldItems = null) =>
        new { id, idList = list, pos, idShort = number, name, desc, closed, due, dueComplete, isTemplate, subscribed = (bool?)null, idLabels = idLabels ?? [], idMembers = idMembers ?? [], attachments = attachments ?? [], customFieldItems = customFieldItems ?? [] };

    private static object Said(string id, string card, string member, string text, string date = "2026-03-02T10:15:00.000Z", string type = "commentCard") =>
        new { id, type, date, idMemberCreator = member, memberCreator = new { id = member, fullName = member == "m4" ? "Dan, who left" : "Name with the comment" }, data = new { text, card = new { id = card, idShort = 1 } } };

    private static Dictionary<string, object> Export() => new()
    {
        ["id"] = "b1", ["name"] = "Spring campaign", ["closed"] = false, ["prefs"] = new { background = "blue" },
        // Not in order in the file: the position counts.
        ["lists"] = new object[]
        {
            new { id = "done", name = "Done", closed = false, pos = 400.5 }, new { id = "ideas", name = "Ideas", closed = false, pos = 300 },
            new { id = "todo", name = "To do", closed = false, pos = 100 }, new { id = "doing", name = "Doing", closed = false, pos = 200 },
            new { id = "old", name = "Old list", closed = true, pos = 50 },
        },
        ["cards"] = new[]
        {
            Card("c2", "todo", 20, 1, "Second in the list, made first", idMembers: ["m1", "m2"], idLabels: ["l1", "l2", "l3"], due: "2026-05-01T22:30:00.000Z"),
            Card("c1", "todo", 10.25, 5, "First in the list", "Make **it** good\nsecond line\n\n- one\n- two\n\n#### Small heading\n\n![photo](https://trello.com/x.png) ~~old~~ <b>typed</b>",
                attachments: [new { name = "brief.pdf", url = "https://trello.com/1/cards/c1/brief.pdf", isUpload = true }, new { name = "Our site", url = "https://example.test/", isUpload = false }]),
            Card("c3", "doing", 10, 2, "Ticked off", due: "2026-02-01T09:00:00.000Z", dueComplete: true, customFieldItems: [new { id = "x" }]),
            Card("c4", "done", 10, 3, "Finished", due: "2026-02-01T09:00:00.000Z", dueComplete: true),
            Card("c5", "todo", 30, 4, "Archived itself", closed: true),
            Card("c6", "old", 10, 6, "In an archived list"),
            Card("c7", "todo", 40, 7, "Template", isTemplate: true),
            Card("c8", "ideas", 10, 8, "An idea"),
        },
        ["labels"] = new object[]
        {
            new { id = "l1", name = "Print", color = "green" }, new { id = "l2", name = "", color = "sky_dark" }, new { id = "l3", name = "PRINT", color = "red" },
            new { id = "l4", name = "", color = "pink" }, new { id = "l5", name = "Unused", color = (string?)null },
        },
        ["members"] = new[] { new { id = "m1", fullName = "Robert B.", username = "bob99" }, new { id = "m2", fullName = "Carol C.", username = "carol" }, new { id = "m3", fullName = "Never there", username = "n" } },
        ["checklists"] = new[]
        {
            new { id = "k1", idCard = "c1", name = "Steps", pos = 1, checkItems = new[] { new { name = "Later", state = "incomplete", pos = 2 }, new { name = "1. **First**", state = "complete", pos = 1 } } },
        },
        ["actions"] = new[]
        {
            Said("a1", "c1", "m1", "Looks *good*"), Said("a2", "c1", "m2", "From someone without an account", "2026-03-01T08:00:00.000Z"),
            Said("a3", "c7", "m1", "On the template"), Said("a4", "gone", "m1", "On a card that was deleted"),
            Said("a5", "c5", "m1", "On an archived card", "2999-01-01T00:00:00.000Z"),
            Said("a6", "c1", "m5", "Not a comment", type: "updateCard"),
            // Someone who isn't on the Trello board any more: not among its members.
            Said("a7", "c1", "m4", "Bye", "2026-02-01T08:00:00.000Z"),
        },
    };

    private static readonly (string, string)[] Columns = [("todo", "Unstarted"), ("doing", "Started"), ("ideas", "Backlog"), ("done", "Done")];

    private static MultipartFormDataContent Form(object export, object? options = null)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(export as byte[] ?? JsonSerializer.SerializeToUtf8Bytes(export)), "file", "board.json" } };
        if (options is not null)
            form.Add(new StringContent(options as string ?? JsonSerializer.Serialize(options)), "options");
        return form;
    }

    private object Options(string prefix = "SPR", (string, string)[]? columns = null, (string, Guid)[]? members = null) => new
    {
        name = "Spring", prefix, columns = (columns ?? Columns).Select(c => new { listId = c.Item1, category = c.Item2 }),
        members = (members ?? [("m1", _bob.Id)]).Select(m => new { memberId = m.Item1, userId = m.Item2 }),
    };

    private Task<HttpResponseMessage> Post(object export, object? options = null, User? by = null) =>
        Api.CreateClient().As((by ?? _ann).Id).PostAsync(options is null ? "/api/boards/import/trello/preview" : "/api/boards/import/trello", Form(export, options));

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode status = HttpStatusCode.OK)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == status, $"{(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private async Task<Guid> Imported(object export, object? options = null) =>
        (await Json(await Post(export, options ?? Options()), HttpStatusCode.Created)).GetProperty("board").GetProperty("id").GetGuid();

    private async Task Refused(string code, object export, object? options = null, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        Assert.Equal(code, (await Json(await Post(export, options), status)).GetProperty("code").GetString());
        Assert.False(await NewContext().Boards.AnyAsync());
    }

    private static string Numbers(JsonElement notes) => string.Join(" ", notes.EnumerateObject().Select(n => $"{n.Name}={n.Value}"));

    private Task<List<Ticket>> TicketsAsync() => NewContext().Tickets.AsSplitQuery().Include(t => t.Column).Include(t => t.Assignees).Include(t => t.Watchers)
        .Include(t => t.Labels).ThenInclude(l => l.Label).Include(t => t.Comments).OrderBy(t => t.Number).ToListAsync();

    [Fact]
    public async Task The_preview_says_what_comes_along_and_saves_nothing()
    {
        await PeopleAsync();
        var preview = await Json(await Post(Export()));

        Assert.Equal("Spring campaign", preview.GetProperty("name").GetString());
        Assert.Equal("To do:2:Unstarted:0, Doing:1:Started:1, Ideas:1:Backlog:0, Done:1:Done:1", string.Join(", ", preview.GetProperty("lists").EnumerateArray()
            .Select(l => $"{l.GetProperty("name")}:{l.GetProperty("cards")}:{l.GetProperty("suggested")}:{l.GetProperty("dueDatesDone")}")));
        Assert.Equal("Carol C.:1:1, Dan, who left:0:1, Robert B.:1:2", string.Join(", ", preview.GetProperty("members").EnumerateArray()
            .Select(m => $"{m.GetProperty("name")}:{m.GetProperty("cards")}:{m.GetProperty("comments")}")));
        Assert.Equal((5, 2, 4, 4), (preview.GetProperty("tickets").GetInt32(), preview.GetProperty("archived").GetInt32(),
            preview.GetProperty("comments").GetInt32(), preview.GetProperty("labels").GetInt32()));
        Assert.Equal("fromArchivedLists=1 templates=1 shortenedTitles=0 labelsLeftOut=0 files=1 withCustomFields=1 dueDatesDone=1 olderCommentsMissing=False",
            Numbers(preview.GetProperty("notes")));
        Assert.False(await NewContext().Boards.AnyAsync());
    }

    [Fact]
    public async Task Lists_cards_labels_people_and_dates_come_along_in_their_order()
    {
        await PeopleAsync();
        var board = await Imported(Export());

        var columns = await NewContext().Columns.Where(c => c.BoardId == board).OrderBy(c => c.Position).ToListAsync();
        Assert.Equal("Ideas:Backlog, To do:Unstarted, Doing:Started, Done:Done", string.Join(", ", columns.Select(c => $"{c.Name}:{c.Category}")));
        var tickets = await TicketsAsync();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], tickets.Select(t => t.Number));
        Assert.Equal(7, (await NewContext().Boards.SingleAsync()).TicketCounter);
        Assert.Equal("Second in the list, made first|Ticked off|Finished|Archived itself|First in the list|In an archived list|An idea", string.Join("|", tickets.Select(t => t.Title)));
        Assert.Equal("First in the list|Second in the list, made first|Archived itself",
            string.Join("|", tickets.Where(t => t.Column.Name == "To do").OrderBy(t => t.Position, StringComparer.Ordinal).Select(t => t.Title)));

        var second = tickets[0];
        Assert.Equal(new DateOnly(2026, 5, 2), second.DueDate); // 22:30 UTC is the next day in Brussels
        Assert.Equal([_bob.Id], second.Assignees.Select(a => a.UserId)); // nobody was chosen for the other
        Assert.Equal([_bob.Id], second.Watchers.Select(w => w.UserId)); // and not whoever imports, on every ticket
        Assert.Equal("Print:Green, PRINT (red):Red, Sky dark:Teal", string.Join(", ", second.Labels.Select(l => l.Label).OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(l => $"{l.Name}:{l.Color}")));
        Assert.Equal(["PRINT (red)", "Print", "Sky dark", "Unused"], (await NewContext().Labels.Select(l => l.Name).ToListAsync()).Order(StringComparer.Ordinal));
        Assert.Null(tickets[1].DueDate); // ticked as done, but it isn't here
        Assert.Null(tickets[1].CompletedAt);
        Assert.Equal(new DateOnly(2026, 2, 1), tickets[2].DueDate);
        Assert.NotNull(tickets[2].CompletedAt);
        Assert.Equal(["Archived itself", "In an archived list"], tickets.Where(t => t.IsArchived).Select(t => t.Title));
        Assert.All(tickets, t => Assert.Equal(t.IsArchived, t.ArchivedAt is not null));
        Assert.Equal("Ideas", tickets[5].Column.Name);
    }

    [Fact]
    public async Task A_description_keeps_its_markup_checklists_and_the_names_of_files()
    {
        await PeopleAsync();
        await Imported(Export());

        var ticket = (await TicketsAsync()).Single(t => t.Title == "First in the list");
        var html = ticket.Description!;
        Assert.Contains("<strong>it</strong> good<br>", html);
        Assert.Contains("<li>one</li>", html);
        Assert.Contains("<h3>Small heading</h3>", html);
        Assert.Contains("<a href=\"https://trello.com/x.png\" rel=\"noopener noreferrer\" target=\"_blank\">photo</a> <s>old</s> &lt;b&gt;typed&lt;/b&gt;", html);
        Assert.Contains("<h3>Steps</h3><ul data-type=\"taskList\"><li data-type=\"taskItem\" data-checked=\"true\">", html);
        Assert.Contains("<p>1. **First**</p>", html); // a list inside a line: as it was typed
        Assert.True(html.IndexOf("First**", StringComparison.Ordinal) < html.IndexOf("Later", StringComparison.Ordinal));
        Assert.Equal((2, 1), (ticket.ChecklistTotal, ticket.ChecklistDone));
        Assert.Contains("<li><p>brief.pdf</p></li>", html);
        Assert.Contains("<a href=\"https://example.test/\" rel=\"noopener noreferrer\" target=\"_blank\">Our site</a>", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("Small heading", ticket.DescriptionText); // found by search
    }

    [Fact]
    public async Task Comments_keep_their_date_and_say_where_they_came_from()
    {
        await PeopleAsync();
        var dan = await TestUsers.AddAsync(Db, "dan@example.test");
        await Imported(Export(), Options(members: [("m1", _bob.Id), ("m4", dan.Id)]));

        var comments = (await TicketsAsync()).SelectMany(t => t.Comments).OrderBy(c => c.CreatedAt).ToList();
        Assert.Equal(4, comments.Count);
        Assert.Equal(dan.Id, comments[0].AuthorId);
        comments.RemoveAt(0);
        Assert.Equal((_ann.Id, "<p><em>From Trello, written by someone else</em></p><p>From someone without an account</p>"), (comments[0].AuthorId, comments[0].Body.Trim()));
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero), comments[0].CreatedAt);
        Assert.Equal((_bob.Id, "<p><em>From Trello</em></p><p>Looks <em>good</em></p>"), (comments[1].AuthorId, comments[1].Body.Trim()));
        Assert.Contains("Looks good", comments[1].BodyText);
        Assert.True(comments[2].CreatedAt <= DateTimeOffset.UtcNow); // not in 2999
        Assert.DoesNotContain("Carol", string.Join(" ", comments.Select(c => c.Body))); // no name without a person (#240)
    }

    [Fact]
    public async Task People_get_on_the_board_and_hear_only_that()
    {
        await PeopleAsync();
        var board = await Imported(Export());

        var db = NewContext();
        Assert.Equal([(_ann.Id, BoardRole.Admin), (_bob.Id, BoardRole.Member)],
            (await db.BoardMembers.Where(m => m.BoardId == board).ToListAsync()).Select(m => (m.UserId, m.Role)).OrderBy(m => m.UserId != _ann.Id));
        Assert.Equal(["You were added to Spring"], await db.EmailMessages.Select(m => m.Subject).ToListAsync());
        Assert.False(await db.PendingNotifications.AnyAsync() || await db.InboxItems.AnyAsync());
        // One line on the Activity tab, and each ticket still has its own.
        Assert.Equal([BoardAction.Added, BoardAction.Imported], (await db.BoardActivity.ToListAsync()).Select(a => a.Action).Order());
        Assert.Equal("7", (await db.BoardActivity.SingleAsync(a => a.Action == BoardAction.Imported)).NewValue);
        Assert.Equal(7, await db.TicketActivity.CountAsync(a => a.FromBoardChange && a.Type == TicketActivityType.Created));
        // The next ticket goes on where the import stopped.
        var todo = await db.Columns.SingleAsync(c => c.Name == "To do");
        var next = await Json(await Api.CreateClient().As(_bob.Id).PostAsJsonAsync($"/api/boards/{board}/tickets", new { columnId = todo.Id, title = "New" }), HttpStatusCode.Created);
        Assert.Equal(8, next.GetProperty("number").GetInt32());
        Assert.Equal("New", (await TicketsAsync()).Where(t => t.Column.Name == "To do").OrderBy(t => t.Position, StringComparer.Ordinal).Last().Title);
    }

    [Fact]
    public async Task A_board_always_gets_a_backlog_and_a_done()
    {
        await PeopleAsync();
        await Imported(Export(), Options(columns: [("todo", "Unstarted"), ("doing", "Started"), ("ideas", "Unstarted"), ("done", "Started")]));
        Assert.Equal("Backlog:Backlog, To do:Unstarted, Doing:Started, Ideas:Unstarted, Done:Started, Done:Done",
            string.Join(", ", (await NewContext().Columns.OrderBy(c => c.Position).ToListAsync()).Select(c => $"{c.Name}:{c.Category}")));
        Assert.Equal("Backlog", (await TicketsAsync()).Single(t => t.Title == "In an archived list").Column.Name);
    }

    [Fact]
    public async Task What_is_too_long_is_shortened_and_said()
    {
        await PeopleAsync();
        var export = Export();
        var title = string.Concat(Enumerable.Repeat("Long 😀 ", 40)) + "end";
        export["cards"] = new[]
        {
            Card("c1", "todo", 1, 1, title, "Short"), Card("c2", "todo", 2, 2, "Big", new string('&', 60_000)),
            Card("c3", "todo", 3, 3, "Deep", string.Concat(Enumerable.Repeat("> ", 5_000)) + "x"),
        };
        export["labels"] = Enumerable.Range(1, 130).Select(i => new { id = $"n{i}", name = $"{i} {new string('x', 40)}", color = "blue" }).ToArray();
        export["actions"] = new[] { Said("a1", "c1", "m1", new string('<', 9_000)) };

        var result = await Json(await Post(export, Options()), HttpStatusCode.Created);

        Assert.Equal(2, result.GetProperty("shortenedTexts").GetInt32());
        Assert.Equal("fromArchivedLists=0 templates=0 shortenedTitles=1 labelsLeftOut=30 files=0 withCustomFields=0 dueDatesDone=0 olderCommentsMissing=False", Numbers(result.GetProperty("notes")));
        var tickets = await TicketsAsync();
        Assert.InRange(tickets[0].Title.Length, 190, Ticket.MaxTitleLength);
        Assert.EndsWith("…", tickets[0].Title);
        Assert.StartsWith($"<p>{title}</p><p>Short</p>", tickets[0].Description);
        Assert.InRange(tickets[1].Description!.Length, 90_000, Ticket.MaxDescriptionLength);
        Assert.EndsWith("&amp;…</p>", tickets[1].Description);
        Assert.Contains("x", tickets[2].DescriptionText);
        Assert.InRange(tickets[0].Comments.Single().Body.Length, 9_000, Comment.MaxBodyLength);
        Assert.Equal((100, 30), (await NewContext().Labels.CountAsync(), (await NewContext().Labels.ToListAsync()).Max(l => l.Name.Length)));
    }

    [Fact]
    public async Task Links_around_an_image_or_an_address_keep_their_destination()
    {
        await PeopleAsync();
        var export = Export();
        export["cards"] = new[]
        {
            Card("c1", "todo", 1, 1, "Banner", "[![banner](https://img.example/b.png)](https://campaign.example/a) [![](https://img.example/c.png)](https://campaign.example/b)"),
            Card("c2", "todo", 2, 2, "Pasted", "[https://long.example/page](https://long.example/page \"smartCard-inline\")"),
        };
        export["checklists"] = export["actions"] = Array.Empty<object>();
        await Imported(export);

        string Link(string to, string text) => $"<a href=\"{to}\" rel=\"noopener noreferrer\" target=\"_blank\">{text}</a>";
        var tickets = (await TicketsAsync()).OrderBy(t => t.Number).ToList();
        Assert.Equal($"<p>{Link("https://campaign.example/a", "banner")} {Link("https://campaign.example/b", "https://img.example/c.png")}</p>", tickets[0].Description);
        Assert.Equal($"<p>{Link("https://long.example/page", "https://long.example/page")}</p>", tickets[1].Description);
    }

    /// <summary>In Markdown such a line defines a link and shows nothing, also when no link uses it.</summary>
    [Fact]
    public async Task A_line_that_starts_with_brackets_and_a_colon_isnt_lost()
    {
        await PeopleAsync();
        var export = Export();
        export["cards"] = new[]
        {
            Card("c1", "todo", 1, 1, "Lines", "> [FYI]: postponed\n\n- [Who]: Bob\n\n[Status]: approved\n[Status]: really\n\nNo [Status] yet\n\nIt's [here][1], [empty](https://empty.example)\n\n[1]: https://here.example\n\n`[code]: x`"),
            Card("c2", "todo", 2, 2, "No text", "[](https://nothing.example)"),
            Card("c3", "todo", 3, 3, "Again and again", string.Concat(Enumerable.Repeat("[a]: b\n===\n", 1_000))),
            Card("c4", "todo", 4, 4, "Code", "```Dear all,\nhello\n```\n\n```js\nrun()\n```\n\n```alone\n```"),
        };
        export["checklists"] = Array.Empty<object>();
        export["actions"] = new[] { Said("a1", "c1", "m1", "[Status]: approved") };
        await Imported(export);

        var tickets = await TicketsAsync();
        Assert.Equal("From Trello [Status]: approved", tickets[0].Comments.Single().BodyText);
        Assert.Equal("[FYI]: postponed [Who]: Bob [Status]: approved [Status]: really No [Status] yet It's here, empty [code]: x", tickets[0].DescriptionText);
        Assert.Contains("<a href=\"https://here.example\"", tickets[0].Description);
        Assert.Equal("https://nothing.example", tickets[1].DescriptionText);
        Assert.Equal(1_000, tickets[2].DescriptionText!.Split("[a]: b").Length - 1);
        Assert.Equal("<pre><code>Dear all,\nhello\n</code></pre>\n<pre><code>run()\n</code></pre>\n<pre><code>alone\n</code></pre>", tickets[3].Description!.Trim());
    }

    [Fact]
    public async Task A_heading_in_a_comment_is_a_bold_line_of_its_own()
    {
        await PeopleAsync();
        var export = Export();
        export["actions"] = new[] { Said("a1", "c1", "m1", "# Decision\n#### Go ahead\nToday, not <h1>later</h1>") };
        await Imported(export);

        var comment = (await TicketsAsync()).SelectMany(t => t.Comments).Single();
        Assert.Equal("<p><em>From Trello</em></p><p><strong>Decision</strong></p><p><strong>Go ahead</strong></p><p>Today, not &lt;h1&gt;later&lt;/h1&gt;</p>",
            comment.Body.Replace("\n", ""));
        Assert.Equal("From Trello Decision Go ahead Today, not <h1>later</h1>", comment.BodyText);
    }

    [Fact]
    public async Task Text_that_only_fits_without_its_markup_keeps_its_lines_and_is_counted()
    {
        await PeopleAsync();
        var export = Export();
        var items = string.Join("\r\n", Enumerable.Repeat("- [a](https://a.example)", 340));
        export["cards"] = new[] { Card("c1", "todo", 1, 1, "Deep", string.Concat(Enumerable.Repeat("> ", 5_000)) + "x\ny") };
        export["checklists"] = Array.Empty<object>();
        export["actions"] = new[] { Said("a1", "c1", "m1", items) };
        var result = await Json(await Post(export, Options()), HttpStatusCode.Created);

        Assert.Equal(1, result.GetProperty("shortenedTexts").GetInt32());
        var ticket = (await TicketsAsync()).Single();
        Assert.EndsWith("x<br>y</p>", ticket.Description);
        var comment = ticket.Comments.Single().Body;
        Assert.EndsWith("- [a](https://a.example)<br>- [a](https://a.example)</p>", comment); // all of it
        Assert.Equal(339, comment.Split("<br>").Length - 1);
    }

    [Fact]
    public async Task Accents_and_emoji_take_no_more_room_than_they_need()
    {
        await PeopleAsync();
        var export = Export();
        export["checklists"] = Array.Empty<object>();
        export["actions"] = new[]
        {
            Said("a1", "c1", "m1", string.Join("\n", Enumerable.Repeat("- [éé🚀](https://a.example)", 300)), "2026-03-02T10:15:00.000Z"),
            Said("a2", "c1", "m1", string.Concat(Enumerable.Repeat("é\u00a0<", 3_000)), "2026-03-03T10:15:00.000Z"), // these do take more
        };
        await Imported(export);

        var comments = (await TicketsAsync()).SelectMany(t => t.Comments).OrderBy(c => c.CreatedAt).Select(c => c.Body).ToList();
        Assert.Equal(300, comments[0].Split("éé🚀").Length - 1);
        Assert.InRange(comments[1].Length, Comment.MaxBodyLength - 20, Comment.MaxBodyLength);
    }

    /// <summary>The database refuses a text with such a character in it.</summary>
    [Fact]
    public async Task Characters_that_cant_be_shown_are_left_out()
    {
        await PeopleAsync();
        const string bad = "a\u0000\u0001\u001bb";
        var export = Export();
        export["name"] = bad;
        export["lists"] = new[] { new { id = "todo", name = bad, closed = false, pos = 1 } };
        export["labels"] = new[] { new { id = "l1", name = bad, color = "green" } };
        export["cards"] = new[] { Card("c1", "todo", 1, 1, bad, bad + "\n\nc\td", idLabels: ["l1"]) };
        export["checklists"] = new[] { new { id = "k1", idCard = "c1", name = bad, pos = 1, checkItems = new[] { new { name = bad, state = "complete", pos = 1 } } } };
        export["actions"] = new[] { Said("a1", "c1", "m1", bad) };
        Assert.Equal("ab", (await Json(await Post(export))).GetProperty("name").GetString());
        await Imported(export, Options(columns: [("todo", "Unstarted")]));

        var ticket = (await TicketsAsync()).Single();
        Assert.Equal(("ab", "ab", "ab", "From Trello ab"), (ticket.Title, ticket.Column.Name, ticket.Labels.Single().Label.Name, ticket.Comments.Single().BodyText));
        Assert.StartsWith("<p>ab</p>", ticket.Description);
        Assert.Equal("ab c d ab ab", ticket.DescriptionText!.Replace('\t', ' '));
    }

    [Fact]
    public async Task A_colour_nobody_knows_doesnt_stop_an_import()
    {
        await PeopleAsync();
        var export = Export();
        export["labels"] = new[]
        {
            new { id = "r", name = "A", color = "red" }, new { id = "x", name = "A", color = "green_" + new string('x', 60) },
            new { id = "b", name = "A", color = "black_dark" }, new { id = "n", name = "A", color = new string('y', 60) },
        };
        await Imported(export);

        Assert.Equal(["A", "A (black dark)", "A (green)", "A (no colour)"], (await NewContext().Labels.Select(l => l.Name).ToListAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Html_and_scripts_are_text_or_gone()
    {
        await PeopleAsync();
        var bad = "<script>alert(1)</script><img src=x onerror=alert(1)> [x](javascript:alert(1))";
        var export = Export();
        export["name"] = bad;
        export["cards"] = new[] { Card("c1", "todo", 1, 1, bad, bad, attachments: [new { name = bad, url = "javascript:alert(1)", isUpload = false }]) };
        export["checklists"] = new[] { new { id = "k1", idCard = "c1", name = bad, pos = 1, checkItems = new[] { new { name = bad, state = "complete", pos = 1 } } } };
        export["actions"] = new[] { Said("a1", "c1", "m1", bad), Said("a2", "c1", "m1", $"<span data-type=\"mention\" data-id=\"{_bob.Id}\">@Bob</span>") };
        await Imported(export);

        var ticket = (await TicketsAsync()).Single();
        Assert.Equal(bad, ticket.Title); // a title is text, and shown as text
        foreach (var html in ticket.Comments.Select(c => c.Body).Append(ticket.Description!))
            foreach (var tag in new[] { "<script", "<img", "href=\"javascript", "<span data-type=\"mention" })
                Assert.DoesNotContain(tag, html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", ticket.Description);
    }

    [Fact]
    public async Task Files_that_arent_a_trello_export_are_refused_and_nothing_is_saved()
    {
        await PeopleAsync();
        foreach (var file in new[] { "", "not json", "[]", "null", "{}", "{\"name\":\"x\",\"lists\":[]}", "{\"name\":5,\"lists\":[],\"cards\":[]}", "{\"name\":\"x\",\"lists\":{},\"cards\":[]}" })
        {
            await Refused("IMPORT_NOT_TRELLO", Encoding.UTF8.GetBytes(file));
            await Refused("IMPORT_NOT_TRELLO", Encoding.UTF8.GetBytes(file), Options());
        }
        var huge = Export();
        huge["cards"] = Enumerable.Range(0, 10_001).Select(i => new { id = $"c{i}" }).ToArray();
        await Refused("IMPORT_TOO_LARGE", huge);
        await Refused("FILE_TOO_LARGE", new byte[25 * 1024 * 1024 + 1]);
        var noFile = await Api.CreateClient().As(_ann.Id).PostAsync("/api/boards/import/trello/preview", new MultipartFormDataContent { { new StringContent("x"), "other" } });
        Assert.Equal("VALIDATION_FAILED", (await Json(noFile, HttpStatusCode.BadRequest)).GetProperty("code").GetString());
    }

    /// <summary>Empty and double entries, and everything that can be missing: Trello's own exports differ from year to year.</summary>
    [Fact]
    public async Task Gaps_in_the_file_dont_stop_an_import()
    {
        await PeopleAsync();
        await Imported(Encoding.UTF8.GetBytes("""
            {"name":" ","lists":[null,{"id":"todo","pos":null,"closed":null},{"id":"todo","name":"Again"},{"name":"No id"}],
             "cards":[null,{"id":"c1"},{"id":"c1","name":"Again"},{"id":"c2","idList":"todo","name":"  ","desc":null,"due":"soon","closed":null,"idMembers":[null,"m9"],"idLabels":[null,"l9"],"attachments":[null,{}]}],
             "checklists":[{"id":"k1","idCard":"c2","checkItems":[null,{}]},{"id":"k2"}],"labels":null,"actions":[{"id":"a1","type":"commentCard"},{"id":"a2","type":"commentCard","data":{"text":"Hi","card":{"id":"c2"}}}]}
            """), Options(columns: [("todo", "Unstarted")], members: []));
        var tickets = await TicketsAsync();
        Assert.Equal(["Untitled", "Untitled"], tickets.Select(t => t.Title));
        Assert.Equal(["Backlog", "List"], tickets.Select(t => t.Column.Name).Order());
        Assert.Single(tickets.SelectMany(t => t.Comments));
    }

    [Fact]
    public async Task Wrong_choices_are_refused_and_nothing_is_saved()
    {
        await PeopleAsync();
        var gone = await TestUsers.AddAsync(Db, "gone@example.test");
        await NewContext().Users.Where(u => u.Id == gone.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));
        foreach (var options in new object[]
        {
            Options(columns: Columns[..3]), Options(columns: [.. Columns[..2], ("ideas", "Backlog"), ("done", "Backlog")]), Options(prefix: "1"),
            Options(members: [("m1", gone.Id)]), Options(members: [("m1", Guid.NewGuid())]), "", "null", "{\"name\":\"x\"}",
            "{\"name\":\"x\",\"prefix\":\"SPR\",\"columns\":[null],\"members\":[]}", "{\"name\":\"x\",\"prefix\":\"SPR\",\"columns\":[{\"listId\":\"todo\",\"category\":99}],\"members\":[]}",
            new { name = "x", prefix = "SPR", columns = Columns.Select(c => c.Item1 == "ideas" ? (object)new { listId = c.Item1 } : new { listId = c.Item1, category = c.Item2 }), members = Array.Empty<object>() },
        })
            await Refused("VALIDATION_FAILED", Export(), options);
    }

    [Fact]
    public async Task A_prefix_that_is_taken_leaves_nothing()
    {
        await PeopleAsync();
        await Imported(Export());
        Assert.Equal("PREFIX_TAKEN", (await Json(await Post(Export(), Options()), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        var db = NewContext();
        Assert.Equal((1, 7, 1), (await db.Boards.CountAsync(), await db.Tickets.CountAsync(), await db.EmailMessages.CountAsync()));
    }

    [Fact]
    public async Task Only_for_who_may_create_boards()
    {
        await PeopleAsync();
        foreach (var options in new[] { null, Options() })
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(Export(), options, by: _bob)).StatusCode);
        Assert.False(await NewContext().Boards.AnyAsync());
    }
}
