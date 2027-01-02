using System.Globalization;
using System.Net;
using System.Text;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Application.Comments;
using MarketingKanban.Application.Invites;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Domain.Ordering;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Imports;

/// <param name="Suggested">From the list's name; the person importing decides.</param>
/// <param name="DueDatesDone">What this list adds to <see cref="TrelloNotesDto.DueDatesDone"/>, unless it is a Done list.</param>
public sealed record TrelloListDto(string Id, string Name, int Cards, ColumnCategory Suggested, int DueDatesDone);

/// <summary>Someone on a card or behind a comment. Only names: an export has no email addresses.</summary>
public sealed record TrelloMemberDto(string Id, string Name, int Cards, int Comments);

/// <summary>What comes along differently, or not at all. Zeros are left out of the page.</summary>
public sealed record TrelloNotesDto(
    /// <summary>In a list that is archived, without being archived themselves: in the archive here.</summary>
    int FromArchivedLists,
    int Templates,
    /// <summary>Their whole title is on top of the description.</summary>
    int ShortenedTitles,
    int LabelsLeftOut,
    /// <summary>Only the name of the file comes along.</summary>
    int Files,
    int WithCustomFields,
    /// <summary>Ticked as done in Trello, but not in a Done list: without their due date, or they'd be overdue here.</summary>
    int DueDatesDone,
    /// <summary>The export is full (<see cref="TrelloExport.ActionLimit"/>).</summary>
    bool OlderCommentsMissing);

public sealed record TrelloPreviewDto(
    string Name, IReadOnlyList<TrelloListDto> Lists, IReadOnlyList<TrelloMemberDto> Members,
    int Tickets, int Archived, int Comments, int Labels, TrelloNotesDto Notes);

/// <param name="ShortenedTexts">Descriptions and comments that are longer than they can be here: without their end, or only their markup.</param>
public sealed record TrelloImportDto(BoardDto Board, int Tickets, int Archived, int Comments, int Labels, int ShortenedTexts, TrelloNotesDto Notes);

/// <param name="Category">Required: left out, it would silently be the first one, the backlog.</param>
public sealed record TrelloColumnChoice(string ListId, ColumnCategory? Category);

public sealed record TrelloMemberChoice(string MemberId, Guid UserId);

public sealed record TrelloImportOptions(string Name, string Prefix, IReadOnlyList<TrelloColumnChoice> Columns, IReadOnlyList<TrelloMemberChoice> Members);

/// <summary>
/// A new board from a Trello export (#255, business-rules#Import from Trello). Nothing is kept between the preview and the
/// import: the page sends the file again. Saved in one go, so an import that fails leaves nothing, and nobody hears of its
/// tickets; people who are put on the board get the same email as always.
/// </summary>
public sealed class TrelloImportService(
    IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time, BoardService boards, InviteService invites,
    WorkspaceClock clock, IDescriptionSanitizer sanitizer, IMarkdownToHtml markdown, Activity.BoardLog log, Realtime.IBoardEvents events)
{
    public async Task<TrelloPreviewDto> PreviewAsync(Stream file, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardCreate, ct);
        var export = await TrelloExport.ReadAsync(file, ct);
        var lists = OpenLists(export);
        var categories = lists.ToDictionary(l => l.Id, _ => ColumnCategory.Unstarted);
        foreach (var list in lists)
        {
            var suggested = Suggest(list.Name);
            // Only one list can be the backlog.
            categories[list.Id] = suggested == ColumnCategory.Backlog && categories.ContainsValue(ColumnCategory.Backlog) ? ColumnCategory.Unstarted : suggested;
        }

        var cards = Cards(export);
        var comments = Comments(export, cards);
        var perList = cards.Where(c => c.Closed != true).CountBy(c => c.IdList ?? "").ToDictionary();
        var dueDone = cards.Where(IsDueDone).CountBy(c => c.IdList ?? "").ToDictionary();
        var perMember = cards.SelectMany(c => Ids(c.IdMembers)).CountBy(id => id).ToDictionary();
        var byMember = comments.CountBy(c => c.IdMemberCreator ?? "").ToDictionary();
        var members = export.Members!
            .Select(m => new TrelloMemberDto(m.Id, NameOf(m), perMember.GetValueOrDefault(m.Id), byMember.GetValueOrDefault(m.Id)))
            .Where(m => m.Cards + m.Comments > 0).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var archived = cards.Count(c => IsArchived(c, categories));
        var (labels, leftOut) = Labels(export, cards, Guid.Empty, default);
        return new TrelloPreviewDto(Shorten(export.Name!.Trim(), Board.MaxNameLength),
            lists.Select(l => new TrelloListDto(l.Id, ColumnName(l), perList.GetValueOrDefault(l.Id), categories[l.Id], dueDone.GetValueOrDefault(l.Id))).ToList(),
            members, cards.Count - archived, archived, comments.Count, labels.Values.Distinct().Count(), Notes(export, cards, categories, leftOut));
    }

    public async Task<TrelloImportDto> ImportAsync(Stream file, TrelloImportOptions options, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardCreate, ct);
        var export = await TrelloExport.ReadAsync(file, ct);
        var categories = ValidColumns(OpenLists(export), options.Columns);
        var people = await ValidMembersAsync(options.Members, ct);
        var me = currentUser.UserId!.Value;
        var now = time.GetUtcNow();
        var zone = await clock.ZoneAsync(ct);

        var board = await boards.NewAsync(options.Name, options.Prefix, ct);
        foreach (var user in people.Values.DistinctBy(u => u.Id).Where(u => u.Id != me))
            await invites.AddMemberAsync(user, board.Id, board.Name, BoardRole.Member, ct);

        var columns = Columns(board, export, categories);
        var cards = Cards(export);
        var (labels, leftOut) = Labels(export, cards, board.Id, now);
        db.Labels.AddRange(labels.Values.Distinct());

        var shortened = 0;
        var tickets = new Dictionary<string, Ticket>();
        var checklists = export.Checklists!.ToLookup(c => c.IdCard);
        // In the order they were made in Trello, like the numbers of a board that always was here.
        foreach (var card in cards.OrderBy(c => c.IdShort ?? int.MaxValue))
        {
            var archived = IsArchived(card, categories);
            var column = columns.GetValueOrDefault(card.IdList ?? "") ?? columns[""];
            var done = column.Category == ColumnCategory.Done;
            var title = TitleOf(card);
            var ticket = new Ticket
            {
                Id = Guid.NewGuid(), BoardId = board.Id, ColumnId = column.Id, Number = ++board.TicketCounter,
                Title = Shorten(title, Ticket.MaxTitleLength), DueDate = card.DueComplete == true && !done ? null : DueDate(card.Due, zone),
                IsArchived = archived, ArchivedAt = archived ? now : null, CompletedAt = done ? now : null,
                CreatedById = me, ReporterId = me, CreatedAt = now, UpdatedAt = now,
            };
            ticket.SetDescription(Description(card, title, checklists[card.Id], board.Id, ref shortened), sanitizer);
            foreach (var user in Ids(card.IdMembers).Where(people.ContainsKey).Select(id => people[id]).DistinctBy(u => u.Id))
            {
                ticket.Assignees.Add(new TicketAssignee { UserId = user.Id, AssignedAt = now });
                ticket.Watchers.Add(new TicketWatcher { UserId = user.Id, AddedAt = now }); // like anyone who is assigned
            }
            foreach (var label in Ids(card.IdLabels).Where(labels.ContainsKey).Select(id => labels[id]).Distinct())
                ticket.Labels.Add(new TicketLabel { LabelId = label.Id });
            // On the board's Activity page the import is one line, not one for every ticket.
            ticket.Activity.Add(new TicketActivity
            {
                Id = Guid.NewGuid(), BoardId = board.Id, FromBoardChange = true, ActorId = me, Type = TicketActivityType.Created, NewValue = ticket.Title, CreatedAt = now,
            });
            tickets[card.Id] = ticket;
        }
        // In their order on the Trello board, which isn't the order of their numbers.
        foreach (var column in cards.GroupBy(c => tickets[c.Id].ColumnId))
            foreach (var (card, position) in column.Zip(FractionalIndex.Series(column.Count())))
                tickets[card.Id].Position = position;

        var comments = Comments(export, cards);
        foreach (var action in comments)
        {
            var author = people.GetValueOrDefault(action.IdMemberCreator ?? "");
            var comment = new Comment { Id = Guid.NewGuid(), AuthorId = author?.Id ?? me, CreatedAt = Written(action.Date, now) };
            comment.SetBody(Body(action.Data!.Text!, known: author is not null, ref shortened), sanitizer);
            tickets[action.Data.Card!.Id!].Comments.Add(comment);
        }
        db.Tickets.AddRange(tickets.Values);
        log.Add(board.Id, BoardSubject.Board, BoardAction.Imported, board.Name, newValue: tickets.Count.ToString(CultureInfo.InvariantCulture));

        await boards.SaveNewAsync(board, ct);
        foreach (var user in people.Values.DistinctBy(u => u.Id))
            await events.AccessChangedAsync(user.Id, CancellationToken.None);
        var inArchive = tickets.Values.Count(t => t.IsArchived);
        return new TrelloImportDto(await boards.ReadAsync(board.Id, ct), tickets.Count - inArchive, inArchive, comments.Count,
            labels.Values.Distinct().Count(), shortened, Notes(export, cards, categories, leftOut));
    }

    private static List<TrelloList> OpenLists(TrelloExport export) => export.Lists!.Where(l => l.Closed != true).ToList();

    /// <summary>A template isn't work to do, and there are no templates of tickets here.</summary>
    private static List<TrelloCard> Cards(TrelloExport export) => export.Cards!.Where(c => c.IsTemplate != true).ToList();

    private static List<TrelloAction> Comments(TrelloExport export, List<TrelloCard> cards)
    {
        var known = cards.Select(c => c.Id).ToHashSet();
        return export.Actions!.Where(a => a.IsComment && known.Contains(a.Data!.Card!.Id!)).ToList();
    }

    private static IEnumerable<string> Ids(List<string?>? ids) => (ids ?? []).OfType<string>().Distinct();

    /// <summary>Archived itself, or hidden in Trello because its list is.</summary>
    private static bool IsArchived(TrelloCard card, IReadOnlyDictionary<string, ColumnCategory> open) => card.Closed == true || !open.ContainsKey(card.IdList ?? "");

    private static bool IsDueDone(TrelloCard card) => card.DueComplete == true && !string.IsNullOrEmpty(card.Due);

    private static TrelloNotesDto Notes(TrelloExport export, List<TrelloCard> cards, IReadOnlyDictionary<string, ColumnCategory> categories, int labelsLeftOut) => new(
        cards.Count(c => c.Closed != true && IsArchived(c, categories)),
        export.Cards!.Count - cards.Count,
        cards.Count(c => TitleOf(c).Length > Ticket.MaxTitleLength),
        labelsLeftOut,
        cards.Sum(c => c.Attachments?.Count(a => a is not null && !IsLink(a)) ?? 0),
        cards.Count(c => c.CustomFieldItems is { Count: > 0 }),
        cards.Count(c => IsDueDone(c) && categories.GetValueOrDefault(c.IdList ?? "") != ColumnCategory.Done),
        export.Actions!.Count >= TrelloExport.ActionLimit);

    private static readonly (ColumnCategory Category, string[] Words)[] Hints =
    [
        (ColumnCategory.Backlog, ["backlog", "ideas", "someday", "ideeën"]),
        (ColumnCategory.Done, ["done", "complete", "completed", "finished", "published", "posted", "live", "shipped", "klaar", "afgerond", "gedaan"]),
        (ColumnCategory.Started, ["doing", "progress", "review", "testing", "approval", "waiting", "bezig"]),
    ];

    /// <summary>Whole words, so "Abandoned" isn't done. "To do" and everything else: still to start.</summary>
    private static ColumnCategory Suggest(string? name)
    {
        var words = new string((name ?? "").ToLowerInvariant().Select(c => char.IsLetter(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Hints.Where(h => h.Words.Any(words.Contains)).Select(h => (ColumnCategory?)h.Category).FirstOrDefault() ?? ColumnCategory.Unstarted;
    }

    /// <summary>Every open list needs a choice, and a board has one backlog.</summary>
    private static Dictionary<string, ColumnCategory> ValidColumns(List<TrelloList> lists, IReadOnlyList<TrelloColumnChoice> choices)
    {
        var chosen = choices.DistinctBy(c => c.ListId).ToDictionary(c => c.ListId, c => c.Category);
        if (lists.Any(l => !chosen.ContainsKey(l.Id)) || chosen.Values.Any(c => c is not { } category || !Enum.IsDefined(category)))
            throw Invalid("columns", "Choose what every list is for.");
        var categories = lists.ToDictionary(l => l.Id, l => chosen[l.Id]!.Value);
        if (categories.Values.Count(c => c == ColumnCategory.Backlog) > 1)
            throw Invalid("columns", "Only one list can be the backlog.");
        return categories;
    }

    /// <summary>Only people the caller can find in the app's own pickers; anyone else is "not found", whether they exist or not.</summary>
    private async Task<Dictionary<string, User>> ValidMembersAsync(IReadOnlyList<TrelloMemberChoice> choices, CancellationToken ct)
    {
        var ids = choices.Select(c => c.UserId).Distinct().ToList();
        var users = await (await access.VisibleUsersAsync(ct)).Where(u => ids.Contains(u.Id) && !u.IsDisabled).ToDictionaryAsync(u => u.Id, ct);
        if (users.Count != ids.Count)
            throw Invalid("members", "Someone you chose can't be added any more. Choose someone else.");
        return choices.DistinctBy(c => c.MemberId).ToDictionary(c => c.MemberId, c => users[c.UserId]);
    }

    /// <summary>
    /// The lists as columns, by list id; "" is the backlog, where cards without an open list go too. What every board has
    /// (business-rules#Columns) is added when no list is it: a Backlog, always first, and a Done.
    /// </summary>
    private static Dictionary<string, Column> Columns(Board board, TrelloExport export, IReadOnlyDictionary<string, ColumnCategory> categories)
    {
        var lists = OpenLists(export);
        var backlog = lists.Find(l => categories[l.Id] == ColumnCategory.Backlog);
        var wanted = new List<(string? ListId, string Name, ColumnCategory Category)> { (backlog?.Id, backlog is null ? "Backlog" : ColumnName(backlog), ColumnCategory.Backlog) };
        wanted.AddRange(lists.Where(l => l != backlog).Select(l => ((string?)l.Id, ColumnName(l), categories[l.Id])));
        if (!categories.Values.Contains(ColumnCategory.Done))
            wanted.Add((null, "Done", ColumnCategory.Done));

        var columns = new Dictionary<string, Column>();
        foreach (var ((listId, name, category), position) in wanted.Zip(FractionalIndex.Series(wanted.Count)))
        {
            var column = new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position };
            board.Columns.Add(column);
            if (listId is not null)
                columns[listId] = column;
            if (category == ColumnCategory.Backlog)
                columns[""] = column;
        }
        return columns;
    }

    private static string ColumnName(TrelloList list) => Shorten(NotEmpty(list.Name, "List"), Column.MaxNameLength);

    /// <summary>
    /// By Trello label id. Names are unique here: two with the same name and colour become one, with another colour that is
    /// added to the name. One without a name gets its colour, if a card has it (a Trello board starts with six of those). Above the
    /// most a board can have, the least used are left out.
    /// </summary>
    private static (Dictionary<string, Label> Labels, int LeftOut) Labels(TrelloExport export, List<TrelloCard> cards, Guid boardId, DateTimeOffset now)
    {
        var used = cards.SelectMany(c => Ids(c.IdLabels)).CountBy(id => id).ToDictionary();
        var labels = new Dictionary<string, Label>();
        var byName = new Dictionary<string, Label>();
        var leftOut = 0;
        foreach (var label in export.Labels!.Where(l => !string.IsNullOrWhiteSpace(l.Name) || used.ContainsKey(l.Id)).OrderByDescending(l => used.GetValueOrDefault(l.Id)))
        {
            var color = ColorOf(label.Color);
            var colorName = ColorName(label.Color);
            var name = Shorten(NotEmpty(label.Name, colorName), Label.MaxNameLength);
            for (var again = 1; byName.TryGetValue(Label.Normalize(name), out var same) && same.Color != color; again++)
            {
                var ending = again == 1 ? $" ({colorName.ToLowerInvariant()})" : $" ({again})";
                name = Shorten(NotEmpty(label.Name, colorName), Label.MaxNameLength - ending.Length) + ending;
            }
            if (!byName.TryGetValue(Label.Normalize(name), out var mine))
            {
                if (byName.Count == Label.MaxPerBoard)
                {
                    leftOut++;
                    continue;
                }
                mine = new Label { Id = Guid.NewGuid(), BoardId = boardId, Name = name, NormalizedName = Label.Normalize(name), Color = color, CreatedAt = now };
                byName[mine.NormalizedName] = mine;
            }
            labels[label.Id] = mine;
        }
        return (labels, leftOut);
    }

    /// <summary>"sky_dark", "lime_light": Trello has three shades of each.</summary>
    private static LabelColor ColorOf(string? trello) => trello?.Split('_')[0] switch
    {
        "red" => LabelColor.Red,
        "orange" => LabelColor.Orange,
        "yellow" => LabelColor.Amber,
        "green" or "lime" => LabelColor.Green,
        "sky" => LabelColor.Teal,
        "blue" => LabelColor.Blue,
        "purple" => LabelColor.Purple,
        "pink" => LabelColor.Pink,
        _ => LabelColor.Gray,
    };

    private static readonly string[] Colors = ["red", "orange", "yellow", "green", "lime", "sky", "blue", "purple", "pink", "black"];

    /// <summary>"Sky dark". Only names Trello has: this ends up in the name of a label.</summary>
    private static string ColorName(string? trello)
    {
        var parts = (trello ?? "").Split('_');
        if (!Colors.Contains(parts[0]))
            return "No colour";
        return char.ToUpperInvariant(parts[0][0]) + parts[0][1..] + (parts is [_, "dark" or "light"] ? " " + parts[1] : "");
    }

    private static string TitleOf(TrelloCard card) => NotEmpty(card.Name, "Untitled").ReplaceLineEndings(" ");

    private static string NameOf(TrelloMember member) => NotEmpty(member.FullName, NotEmpty(member.Username, "Someone"));

    private static string NotEmpty(string? text, string otherwise) => string.IsNullOrWhiteSpace(text) ? otherwise : text.Trim();

    private static DateOnly? DueDate(string? due, TimeZoneInfo zone) =>
        DateTimeOffset.TryParse(due, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime)
            : null;

    /// <summary>Never in the future, whatever the file says: it would stay on top of every comment written here.</summary>
    private static DateTimeOffset Written(string? date, DateTimeOffset now) =>
        DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at < now ? at.ToUniversalTime() : now;

    /// <summary>A link someone attached; anything else is a file, which isn't in the export.</summary>
    private static bool IsLink(TrelloAttachment attachment) =>
        attachment.IsUpload != true && Uri.TryCreate(attachment.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https";

    /// <summary>
    /// The card's own text, then what has no place of its own here: checklists, and what was attached. Each part only when it
    /// still fits as a whole; the text itself is cut.
    /// </summary>
    private string? Description(TrelloCard card, string title, IEnumerable<TrelloChecklist> checklists, Guid boardId, ref int shortened)
    {
        var html = new StringBuilder();
        var cut = false;
        void Add(string part)
        {
            var clean = sanitizer.Sanitize(part, boardId);
            if (clean is null)
                return;
            if (html.Length + clean.Length <= Ticket.MaxDescriptionLength)
                html.Append(clean);
            else
                cut = true;
        }

        if (title.Length > Ticket.MaxTitleLength)
            Add(Cut(title, 10_000, ref cut));
        if (!string.IsNullOrWhiteSpace(card.Desc))
            Add(Html(card.Desc, Ticket.MaxDescriptionLength - html.Length, s => sanitizer.Sanitize(markdown.Convert(s), boardId), ref cut));
        foreach (var checklist in checklists)
        {
            var items = (checklist.CheckItems ?? []).OfType<TrelloCheckItem>().OrderBy(i => i.Pos).ToList();
            if (items.Count == 0)
                continue;
            var list = new StringBuilder($"<h3>{WebUtility.HtmlEncode(NotEmpty(checklist.Name, "Checklist"))}</h3><ul data-type=\"taskList\">");
            foreach (var item in items)
            {
                var ticked = item.State == "complete";
                list.Append($"<li data-type=\"taskItem\" data-checked=\"{(ticked ? "true" : "false")}\"><label><input type=\"checkbox\"{(ticked ? " checked=\"checked\"" : "")}><span></span></label><div>{Line(item.Name)}</div></li>");
            }
            Add(list.Append("</ul>").ToString());
        }
        var attached = (card.Attachments ?? []).OfType<TrelloAttachment>().ToList();
        if (attached.Count > 0)
        {
            var list = new StringBuilder("<h3>Attached in Trello</h3><ul>");
            foreach (var attachment in attached)
            {
                var name = WebUtility.HtmlEncode(NotEmpty(attachment.Name, NotEmpty(attachment.Url, "File")));
                list.Append(IsLink(attachment) ? $"<li><p><a href=\"{WebUtility.HtmlEncode(attachment.Url)}\">{name}</a></p></li>" : $"<li><p>{name}</p></li>");
            }
            Add(list.Append("</ul>").ToString());
        }
        if (cut)
            shortened++;
        return html.Length == 0 ? null : html.ToString();
    }

    /// <summary>A checklist item is one line: what Markdown makes more of (a list, a heading) stays as it was typed.</summary>
    private string Line(string? text)
    {
        var html = markdown.Convert(NotEmpty(text, "")).Trim();
        return html.StartsWith("<p>", StringComparison.Ordinal) && html.IndexOf("</p>", StringComparison.Ordinal) == html.Length - 4
            ? html
            : $"<p>{WebUtility.HtmlEncode(text)}</p>";
    }

    /// <summary>
    /// Says it came from Trello, always: it is in someone's name, with a date from before. Without an account here it is
    /// posted by whoever imports, and says it isn't theirs. No name: one without a person behind it couldn't be erased (#240).
    /// </summary>
    private string Body(string text, bool known, ref int shortened)
    {
        var from = known ? "<p><em>From Trello</em></p>" : "<p><em>From Trello, written by someone else</em></p>";
        var cut = false;
        var html = Html(text, Comment.MaxBodyLength - from.Length, s => sanitizer.SanitizeComment(markdown.Convert(s, forComment: true)), ref cut);
        if (cut)
            shortened++;
        return sanitizer.SanitizeComment(from + html)!;
    }

    /// <summary>Markdown as clean HTML; where that is too long, as it was typed, as far as it fits. That counts as cut: the markup is gone.</summary>
    private static string Html(string text, int room, Func<string, string?> convert, ref bool cut)
    {
        if (text.Length <= room)
        {
            var html = convert(text) ?? "";
            if (html.Length <= room)
                return html;
        }
        cut = true;
        return Cut(text, room, ref cut);
    }

    private static string Cut(string text, int room, ref bool cut)
    {
        const string end = "…";
        room -= "<p></p>".Length + end.Length;
        var html = new StringBuilder("<p>");
        var length = 0;
        foreach (var rune in text.ReplaceLineEndings("\n").EnumerateRunes())
        {
            var encoded = IMarkdownToHtml.Plain(rune.ToString());
            if ((length += encoded.Length) > room)
            {
                cut = true;
                return html.Append(end).Append("</p>").ToString();
            }
            html.Append(encoded);
        }
        return html.Append("</p>").ToString();
    }

    private static string Shorten(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 2]) ? length - 2 : length - 1)].TrimEnd() + "…"; // never half an emoji

    private static ValidationException Invalid(string field, string message) =>
        new("VALIDATION_FAILED", "Some fields are invalid.", new Dictionary<string, string[]> { [field] = [message] });
}
