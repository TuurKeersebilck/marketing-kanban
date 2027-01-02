using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Boards;
using MarketingKanban.Application.Comments;
using MarketingKanban.Application.Feedback;
using MarketingKanban.Application.Labels;
using MarketingKanban.Application.Search;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using ModelContextProtocol.Server;

namespace MarketingKanban.Api.Mcp;

public sealed record McpBoard(string Prefix, string Name, bool IsArchived);
public sealed record McpBoardDetails(string Prefix, string Name, string? Subtitle, bool IsArchived, IReadOnlyList<string> Columns, IReadOnlyList<string> Labels, IReadOnlyList<string> People, IReadOnlyList<McpBoardField> CustomFields);
/// <summary>One of the board's own fields (#197), for <c>set_field</c>. <paramref name="Options"/>: of a dropdown.</summary>
public sealed record McpBoardField(string Name, string Type, IReadOnlyList<string>? Options);
public sealed record McpSearchHit(string Ticket, string Title, string Board, string Column, bool IsArchived, string? Snippet, bool InComment, string Url);
public sealed record McpTicketRow(string Ticket, string Title, string Board, string Column, string? DueDate, string? Priority, IReadOnlyList<string> Assignees, IReadOnlyList<string> Labels, string Url);
public sealed record McpTicketList(string Today, IReadOnlyList<McpTicketRow> Tickets);
/// <summary>One of the board's own fields that is filled in on the ticket (#197).</summary>
public sealed record McpField(string Name, string Value);
public sealed record McpComment(Guid Id, string Author, DateTimeOffset At, string Html);
public sealed record McpTicket(McpTicketRow Ticket, bool IsArchived, bool IsDone, bool YouWatch, string CreatedBy, string Reporter, string? DescriptionHtml, IReadOnlyList<McpField> CustomFields, int Attachments, IReadOnlyList<McpComment> Comments);
public sealed record McpFeedbackSent(string Result);
/// <summary>In the list of topics: with its sections, without the text. A topic that was asked for: the other way round.</summary>
public sealed record McpHelp(string Topic, string Title, string Summary, IReadOnlyList<string>? Sections, string? Text);
/// <summary><paramref name="Cannot"/> says for each thing who can; <paramref name="Note"/> when the board itself is what stops things.</summary>
public sealed record McpPermissions(string User, string WorkspaceRole, string? Board, bool? BoardIsArchived, string? Note, IReadOnlyList<string> Can, IReadOnlyList<string> Cannot);

/// <summary>
/// What an AI assistant can do (#156). Thin on purpose: names and keys are looked up among what the caller can
/// see, then the app's own services do the work, with their permission checks, activity and notifications.
/// No tool deletes anything, and none adds or removes someone else as a watcher (#284; who is assigned or becomes the
/// reporter does start watching, as in the app). One that hides something, or replaces what may not come back, says
/// <c>Destructive = true</c>, so the assistant can ask first. Every tool that only reads must say <c>ReadOnly = true</c>:
/// all others are refused on a read-only connection.
/// </summary>
[McpServerToolType]
public sealed partial class KanbanTools(
    BoardService boards, LabelService labels, TicketService tickets, CommentService comments, SearchService search,
    WorkspaceClock clock, ICurrentUser currentUser, AppLinks links, AuthService auth, FeedbackService feedback,
    IDescriptionSanitizer sanitizer)
{
    [McpServerTool(Name = "list_boards", Title = "List boards", ReadOnly = true, OpenWorld = false)]
    [Description("The boards the user can see.")]
    public async Task<IReadOnlyList<McpBoard>> ListBoards(CancellationToken ct) =>
        (await boards.ListAsync(ct)).Select(b => new McpBoard(b.Prefix, b.Name, b.IsArchived)).ToList();

    [McpServerTool(Name = "get_board", Title = "Show a board", ReadOnly = true, OpenWorld = false)]
    [Description("The line under the board's name (often what it is for, or a link), its columns in order (the first is the backlog), its labels, the people tickets can be assigned to, and the board's own fields with their type and options.")]
    public async Task<McpBoardDetails> GetBoard([Description("Prefix (MKT) or name")] string board, CancellationToken ct)
    {
        var b = await BoardAsync(board, ct);
        return new McpBoardDetails(b.Prefix, b.Name, b.Subtitle, b.IsArchived, b.Columns.Select(c => c.Name).ToList(),
            (await labels.ListAsync(b.Id, ct)).Select(l => l.Name).ToList(),
            (await tickets.AssignableAsync(b.Id, ct)).Select(u => u.DisplayName).ToList(),
            OwnFields(b).Select(f => new McpBoardField(f.Name!, f.Type!.Value.ToString(), f.Options?.Select(o => o.Name).ToList())).ToList());
    }

    [McpServerTool(Name = "list_tickets", Title = "List tickets on a board", ReadOnly = true, OpenWorld = false)]
    [Description("A board's tickets in board order, without archived ones. Also gives today's date in the team's timezone.")]
    public async Task<McpTicketList> ListTickets(
        [Description("Prefix (MKT) or name")] string board,
        [Description("Only this column")] string? column = null,
        [Description("Only tickets due on or before this date, yyyy-MM-dd")] string? dueBefore = null,
        CancellationToken ct = default)
    {
        var b = await BoardAsync(board, ct);
        var columnId = column is null ? (Guid?)null : ColumnOf(b, column).Id;
        var until = Date(dueBefore, "dueBefore");
        var rows = (await tickets.ListAsync(b.Id, archived: false, ct))
            .Where(t => (columnId is null || t.ColumnId == columnId) && (until is null || t.DueDate <= until));
        return new McpTicketList(Text(await clock.TodayAsync(ct)), rows.Select(t => Row(t, b.Prefix, b.Name, b.Columns)).ToList());
    }

    [McpServerTool(Name = "search_tickets", Title = "Search tickets", ReadOnly = true, OpenWorld = false)]
    [Description("Finds tickets on all boards by key, or by the text of the title, description or comments. At most 20, best first. InComment: found in a comment, which the snippet is from.")]
    public async Task<IReadOnlyList<McpSearchHit>> SearchTickets([Description("At least 2 characters, at most 100")] string query, CancellationToken ct) =>
        (await search.SearchAsync(query, ct)).Select(r =>
            new McpSearchHit(r.Key, r.Title, r.BoardName, r.ColumnName, r.IsArchived, r.Snippet, r.InComment, Url(r.BoardPrefix, r.Key))).ToList();

    [McpServerTool(Name = "my_tasks", Title = "My tasks", ReadOnly = true, OpenWorld = false)]
    [Description("Open tickets assigned to the user on all boards, soonest due first. Also gives today's date in the team's timezone.")]
    public async Task<McpTicketList> MyTasks(CancellationToken ct)
    {
        var mine = await tickets.MyTasksAsync(ct);
        var byId = mine.Boards.ToDictionary(b => b.Id);
        return new McpTicketList(Text(await clock.TodayAsync(ct)),
            mine.Tickets.Select(t => Row(t, byId[t.BoardId].Prefix, byId[t.BoardId].Name, byId[t.BoardId].Columns)).ToList());
    }

    [McpServerTool(Name = "get_ticket", Title = "Show a ticket", ReadOnly = true, OpenWorld = false)]
    [Description("One ticket with its description (HTML), who asked for it (reporter), whether the user watches it, the board's own fields that are filled in, and comments, newest first.")]
    public async Task<McpTicket> GetTicket([Description("Key, such as MKT-012")] string ticket, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return await DetailsAsync(b, t, ct);
    }

    [McpServerTool(Name = "get_help", Title = "Read the help", ReadOnly = true, OpenWorld = false)]
    [Description("The app's own help pages: how boards, tickets, notifications, roles and the rest work. Without a topic: the list of topics with their sections, to choose from. Use it for questions about the app instead of guessing.")]
    public static IReadOnlyList<McpHelp> GetHelp([Description("A topic from the list, such as tickets")] string? topic = null)
    {
        if (string.IsNullOrWhiteSpace(topic))
            return HelpText.Topics.Select(t => new McpHelp(t.Topic, t.Title, t.Summary, t.Sections, null)).ToList();
        var found = HelpText.Topics.FirstOrDefault(t => Same(t.Topic, topic.Trim()) || Same(t.Title, topic.Trim()))
            ?? throw new NotFoundException("HELP_TOPIC_NOT_FOUND", $"No such help topic. Choose from: {string.Join(", ", HelpText.Topics.Select(t => t.Topic))}.");
        return [new McpHelp(found.Topic, found.Title, found.Summary, null, found.Text)];
    }

    [McpServerTool(Name = "my_permissions", Title = "My permissions", ReadOnly = true, OpenWorld = false)]
    [Description("What the user may do in the app, and for what they can't, who can. With a board: on that board. Without: in the workspace. This connection itself may allow less.")]
    public async Task<McpPermissions> MyPermissions([Description("Prefix (MKT) or name")] string? board = null, CancellationToken ct = default)
    {
        var me = await auth.GetMeAsync(ct);
        var b = string.IsNullOrWhiteSpace(board) ? null : await BoardAsync(board, ct);
        var granted = b?.Permissions ?? me.WorkspacePermissions;
        var scope = b is null ? PermissionScope.Workspace : PermissionScope.Board;
        var all = Enum.GetValues<Permission>().Where(p => p.Scope() == scope).ToLookup(granted.Contains);
        // Would their role allow it if the board were (not) archived? Then who can isn't the answer, the board's state is.
        bool OnlyState(Permission p) => b is not null && RolePermissions.Grants(me.WorkspaceRole, null, p, !b.IsArchived);
        return new McpPermissions(me.DisplayName, $"Workspace {me.WorkspaceRole}", b?.Name, b?.IsArchived,
            b?.IsArchived == true ? "This board is archived: read-only for everyone until a Workspace Admin restores it." : null,
            all[true].Select(p => HelpText.Permissions[p].Label).ToList(), all[false].Select(p => OnlyState(p) ? HelpText.Permissions[p].Label : HelpText.Permissions[p].WhoCan).ToList());
    }

    [McpServerTool(Name = "create_ticket", Title = "Create a ticket", Destructive = false, OpenWorld = false)]
    [Description("Adds a ticket at the bottom of a column.")]
    public async Task<McpTicket> CreateTicket(
        [Description("Prefix (MKT) or name")] string board,
        [Description("At most 200 characters")] string title,
        [Description("Column name; without it the first column for work not started yet (To Do), or else the backlog")] string? column = null,
        [Description("Plain text, or HTML with " + Tags)] string? description = null,
        [Description("yyyy-MM-dd")] string? dueDate = null,
        [Description("Low, Medium, High or Urgent")] string? priority = null,
        CancellationToken ct = default)
    {
        var b = await BoardAsync(board, ct);
        var target = column is not null ? ColumnOf(b, column)
            : b.Columns.FirstOrDefault(c => c.Category == ColumnCategory.Unstarted) ?? b.Columns.First(c => c.Category == ColumnCategory.Backlog); // every board has one
        var due = Date(dueDate, "dueDate");
        var level = Priority(priority);
        var t = await tickets.CreateAsync(b.Id, target.Id, title, due, level, ct);
        if (!string.IsNullOrWhiteSpace(description))
            try
            {
                t = await tickets.UpdateAsync(b.Id, t.Id, t.Title, Html(description), due, level, t.Version, ct);
            }
            catch (DomainException ex)
            {
                // The ticket exists: a plain error would make the assistant create it a second time.
                throw new ConflictException("DESCRIPTION_NOT_SAVED",
                    $"{t.Key} was created, but without its description: {ex.Message} Add it with update_ticket, don't create the ticket again.");
            }
        return await DetailsAsync(b, t, ct);
    }

    [McpServerTool(Name = "update_ticket", Title = "Edit a ticket", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes only the fields you give. A new description replaces the whole old one: read it with get_ticket first and keep what should stay, images included.")]
    public async Task<McpTicket> UpdateTicket(
        [Description("Key, such as MKT-012")] string ticket,
        string? title = null,
        [Description("The whole new description; empty to clear it. Plain text, or HTML with " + Tags)] string? description = null,
        [Description("yyyy-MM-dd; empty to clear it")] string? dueDate = null,
        [Description("Low, Medium, High or Urgent; empty to clear it")] string? priority = null,
        CancellationToken ct = default)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        t = await tickets.UpdateAsync(b.Id, t.Id, title ?? t.Title, description is null ? t.Description : Html(description),
            dueDate is null ? t.DueDate : Date(dueDate, "dueDate"), priority is null ? t.Priority : Priority(priority), t.Version, ct);
        return await DetailsAsync(b, t, ct);
    }

    [McpServerTool(Name = "move_ticket", Title = "Move a ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Moves a ticket to the bottom of another column on its board, which changes its status.")]
    public async Task<McpTicket> MoveTicket([Description("Key, such as MKT-012")] string ticket, [Description("Column name")] string column, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        var target = ColumnOf(b, column);
        if (t.ColumnId != target.Id) // already there: leave its place in the column alone
            t = await tickets.MoveAsync(b.Id, t.Id, target.Id, null, null, ct);
        return await DetailsAsync(b, t, ct);
    }

    [McpServerTool(Name = "assign_ticket", Title = "Assign a ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Adds someone to a ticket's assignees.")]
    public async Task<McpTicket> AssignTicket([Description("Key, such as MKT-012")] string ticket, [Description("Name as get_board gives it, or me")] string person, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        var people = (await tickets.AssignableAsync(b.Id, ct)).Select(u => (u.Id, u.DisplayName));
        return await DetailsAsync(b, await tickets.AssignAsync(b.Id, t.Id, Person(people, person), ct), ct);
    }

    [McpServerTool(Name = "unassign_ticket", Title = "Unassign a ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Takes someone off a ticket's assignees.")]
    public async Task<McpTicket> UnassignTicket([Description("Key, such as MKT-012")] string ticket, [Description("Name as get_ticket gives it, or me")] string person, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        // Among the current assignees: someone who left the board can still be taken off.
        return await DetailsAsync(b, await tickets.UnassignAsync(b.Id, t.Id, Person(t.Assignees.Select(a => (a.Id, a.DisplayName)), person), ct), ct);
    }

    [McpServerTool(Name = "set_reporter", Title = "Change who asked for a ticket", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Sets the reporter, who asked for the work, in place of the one it had. They start watching the ticket. Someone who left the board can't be set again.")]
    public async Task<McpTicket> SetReporter([Description("Key, such as MKT-012")] string ticket, [Description("Name as get_board gives it, or me")] string person, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        var people = (await tickets.AssignableAsync(b.Id, ct)).Select(u => (u.Id, u.DisplayName));
        return await DetailsAsync(b, await tickets.SetReporterAsync(b.Id, t.Id, Person(people, person), ct), ct);
    }

    [McpServerTool(Name = "add_label", Title = "Put a label on a ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Adds one of the board's labels to a ticket. It can't make a new label.")]
    public async Task<McpTicket> AddLabel([Description("Key, such as MKT-012")] string ticket, [Description("Name as get_board gives it")] string label, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return await DetailsAsync(b, await tickets.AddLabelAsync(b.Id, t.Id, await LabelAsync(b, label, ct), ct), ct);
    }

    [McpServerTool(Name = "remove_label", Title = "Take a label off a ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Takes a label off a ticket. The board keeps the label.")]
    public async Task<McpTicket> RemoveLabel([Description("Key, such as MKT-012")] string ticket, [Description("Name as get_ticket gives it")] string label, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return await DetailsAsync(b, await tickets.RemoveLabelAsync(b.Id, t.Id, await LabelAsync(b, label, ct), ct), ct);
    }

    [McpServerTool(Name = "set_field", Title = "Fill in one of the board's own fields", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Fills in one of the board's own fields on a ticket, in place of what was there. get_board gives the fields with their type and options. Title, due date, priority and the like: update_ticket.")]
    public async Task<McpTicket> SetField(
        [Description("Key, such as MKT-012")] string ticket,
        [Description("Name as get_board gives it")] string field,
        [Description("Empty to clear it. Number: 1250.5. Date: yyyy-MM-dd. Dropdown: the name of an option. Checkbox: yes or no")] string? value,
        CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        var own = OwnFields(b).ToList();
        var f = own.FirstOrDefault(x => Same(x.Name!, field.Trim()))
            ?? throw new NotFoundException("FIELD_NOT_FOUND", own.Count == 0 ? "This board has no fields of its own." : $"Field not found. This board has: {string.Join(", ", own.Select(x => x.Name))}.");
        value = value?.Trim() ?? "";
        var stored = f.Type switch
        {
            _ when value.Length == 0 => null,
            CustomFieldType.Dropdown => (f.Options!.FirstOrDefault(o => Same(o.Name, value))
                ?? throw new ValidationException("FIELD_VALUE_INVALID", $"{f.Name} must be one of: {string.Join(", ", f.Options!.Select(o => o.Name))}.")).Id.ToString(),
            CustomFieldType.Checkbox => Same(value, "yes") || Same(value, "true") ? "true"
                : Same(value, "no") || Same(value, "false") ? null
                : throw new ValidationException("FIELD_VALUE_INVALID", $"{f.Name} must be yes or no."),
            CustomFieldType.Date => Text(Date(value, f.Name!)!.Value),
            _ => value,
        };
        return await DetailsAsync(b, await tickets.SetFieldAsync(b.Id, t.Id, Guid.Parse(f.Key), stored, ct), ct);
    }

    [McpServerTool(Name = "duplicate_ticket", Title = "Duplicate a ticket", Destructive = false, OpenWorld = false)]
    [Description("Makes a copy right below the ticket, or in the first column for work not started yet if it is done or archived. Copied: title, description, priority, labels, the board's own fields and assignees. Not: due date, comments, files and watchers. Gives the copy.")]
    public async Task<McpTicket> DuplicateTicket([Description("Key, such as MKT-012")] string ticket, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return await DetailsAsync(b, await tickets.DuplicateAsync(b.Id, t.Id, ct), ct);
    }

    [McpServerTool(Name = "archive_ticket", Title = "Archive a ticket", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Takes a ticket off the board for everyone, done or not. It keeps everything and becomes read-only. restore_ticket brings it back. Deleting is only possible in the app.")]
    public Task<McpTicket> ArchiveTicket([Description("Key, such as MKT-012")] string ticket, CancellationToken ct) => SetArchivedAsync(ticket, true, ct);

    [McpServerTool(Name = "restore_ticket", Title = "Restore an archived ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Brings an archived ticket back, to the bottom of its column. Not for a deleted ticket: a Board Admin restores that in the app.")]
    public Task<McpTicket> RestoreTicket([Description("Key, such as MKT-012")] string ticket, CancellationToken ct) => SetArchivedAsync(ticket, false, ct);

    private async Task<McpTicket> SetArchivedAsync(string ticket, bool archived, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return await DetailsAsync(b, await tickets.SetArchivedAsync(b.Id, t.Id, archived, ct), ct);
    }

    [McpServerTool(Name = "watch_ticket", Title = "Watch a ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The user hears about changes to this ticket from now on. Only for the user, not for someone else.")]
    public async Task<McpTicket> WatchTicket([Description("Key, such as MKT-012")] string ticket, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return await DetailsAsync(b, await tickets.AddWatcherAsync(b.Id, t.Id, currentUser.UserId!.Value, ct), ct);
    }

    [McpServerTool(Name = "unwatch_ticket", Title = "Stop watching a ticket", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The user no longer hears about moves, due date changes and comments on this ticket, also when it is assigned to them: an assignee then only gets the reminders about its due date. Only for the user, not for someone else.")]
    public async Task<McpTicket> UnwatchTicket([Description("Key, such as MKT-012")] string ticket, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return await DetailsAsync(b, await tickets.RemoveWatcherAsync(b.Id, t.Id, currentUser.UserId!.Value, ct), ct);
    }

    [McpServerTool(Name = "add_comment", Title = "Comment on a ticket", Destructive = false, OpenWorld = false)]
    [Description("Adds a comment in the user's name. People watching the ticket are notified.")]
    public async Task<McpComment> AddComment([Description("Key, such as MKT-012")] string ticket, [Description("Plain text, or HTML with " + CommentTags)] string text, CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        return Comment(await comments.AddAsync(b.Id, t.Id, Html(text, forComment: true), ct));
    }

    [McpServerTool(Name = "edit_comment", Title = "Edit your comment", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Replaces the whole text of a comment the user wrote: read it with get_ticket first and keep what should stay, mentions included. Someone else's comment can't be changed.")]
    public async Task<McpComment> EditComment(
        [Description("Key, such as MKT-012")] string ticket,
        [Description("Id as get_ticket gives it")] string commentId,
        [Description("The whole new text. Plain text, or HTML with " + CommentTags)] string text,
        CancellationToken ct)
    {
        var (b, t) = await TicketAsync(ticket, ct);
        // On this ticket: the service would take any comment of the board.
        var c = (await comments.ListAsync(b.Id, t.Id, ct)).FirstOrDefault(x => Same(x.Id.ToString(), commentId.Trim()))
            ?? throw new NotFoundException("COMMENT_NOT_FOUND", "This ticket has no such comment. get_ticket gives the comments with their ids.");
        return Comment(await comments.EditAsync(b.Id, c.Id, Html(text, forComment: true), ct));
    }

    [McpServerTool(Name = "report_feedback", Title = "Report a problem with the app or ask for a change", Destructive = false, OpenWorld = false)]
    [Description("""
        Sends a problem with this app itself, or a wish for it, to the people who run it. Not for work on tickets: use the other tools for that.
        1. Read get_help first: the app may already do it, and then telling the user how is better than a report.
        2. A report has to be clear to someone who wasn't there. Ask the user for every answer that is missing or vague, one or two questions at a time. Never fill in, guess or embellish an answer.
        3. Leave out names of people and customers, passwords and links that give access.
        4. Show the user the complete text and call this only after they say it may be sent. It can't be changed or read back afterwards.
        """)]
    public async Task<McpFeedbackSent> ReportFeedback(
        [Description("problem (something doesn't work as it should) or change (something new or different)")] string type,
        [Description("What it is about, in one line of at most 150 characters")] string summary,
        [Description("Problem: what the user did, step by step, and on which page")] string? whatTheyDid = null,
        [Description("Problem: what they expected to happen")] string? whatTheyExpected = null,
        [Description("Problem: what happened instead, with the exact text of an error message")] string? whatHappened = null,
        [Description("Problem: how often it happens, such as every time, sometimes or once")] string? howOften = null,
        [Description("Problem: how much it gets in the way, and whether there is a way around it")] string? howMuchItGetsInTheWay = null,
        [Description("Change: what the user wants to achieve, apart from how the app should do it")] string? whatTheyWantToAchieve = null,
        [Description("Change: how they do it now")] string? howTheyDoItNow = null,
        [Description("Change: what would help")] string? whatWouldHelp = null,
        [Description("Change: how important it is, and for whom")] string? howImportant = null,
        CancellationToken ct = default)
    {
        var kind = Enum.GetValues<FeedbackType>().Where(t => Same(t.ToString(), type?.Trim() ?? "")).Select(t => (FeedbackType?)t).FirstOrDefault()
            ?? throw new ValidationException("VALIDATION_FAILED", "type must be problem or change.");
        await feedback.SendAsync(kind, summary, new Dictionary<FeedbackQuestion, string?>
        {
            [FeedbackQuestion.Did] = whatTheyDid, [FeedbackQuestion.Expected] = whatTheyExpected, [FeedbackQuestion.Happened] = whatHappened,
            [FeedbackQuestion.Frequency] = howOften, [FeedbackQuestion.Impact] = howMuchItGetsInTheWay,
            [FeedbackQuestion.Goal] = whatTheyWantToAchieve, [FeedbackQuestion.CurrentWay] = howTheyDoItNow,
            [FeedbackQuestion.Idea] = whatWouldHelp, [FeedbackQuestion.Importance] = howImportant,
        }, question => question switch
        {
            FeedbackQuestion.Did => (nameof(whatTheyDid), "What did you do, step by step, and on which page?"),
            FeedbackQuestion.Expected => (nameof(whatTheyExpected), "What did you expect to happen?"),
            FeedbackQuestion.Happened => (nameof(whatHappened), "What happened instead?"),
            FeedbackQuestion.Frequency => (nameof(howOften), "How often does it happen?"),
            FeedbackQuestion.Impact => (nameof(howMuchItGetsInTheWay), "How much does it get in your way?"),
            FeedbackQuestion.Goal => (nameof(whatTheyWantToAchieve), "What do you want to achieve?"),
            FeedbackQuestion.CurrentWay => (nameof(howTheyDoItNow), "How do you do it now?"),
            FeedbackQuestion.Idea => (nameof(whatWouldHelp), "What would help?"),
            _ => (nameof(howImportant), "How important is it, and for whom?"),
        }, ct);
        return new McpFeedbackSent("Sent to the people who run this app. They see it with the user's name and the app's version. There is no automatic reply.");
    }

    private async Task<BoardDto> BoardAsync(string board, CancellationToken ct)
    {
        board = board.Trim();
        var all = await boards.ListAsync(ct); // only what the caller can see
        var byPrefix = all.Where(b => Same(b.Prefix, board)).ToList();
        var found = byPrefix.Count > 0 ? byPrefix : all.Where(b => Same(b.Name, board)).ToList();
        return found.Count switch
        {
            1 => await boards.GetAsync(found[0].Id, ct),
            0 => throw new NotFoundException("BOARD_NOT_FOUND", "Board not found. list_boards gives the boards the user can see."),
            _ => throw new ConflictException("BOARD_AMBIGUOUS", "Several boards have this name. Use the prefix."),
        };
    }

    private async Task<(BoardDto Board, TicketDto Ticket)> TicketAsync(string key, CancellationToken ct)
    {
        var match = KeyPattern().Match(key.Trim());
        var board = match.Success ? (await boards.ListAsync(ct)).SingleOrDefault(b => Same(b.Prefix, match.Groups["prefix"].Value)) : null;
        // One answer for "no such board", "not yours" and "no such ticket", like the API.
        if (board is null)
            throw new NotFoundException("TICKET_NOT_FOUND", "Ticket not found. Use its key, such as MKT-012.");
        return (await boards.GetAsync(board.Id, ct),
            await tickets.GetByNumberAsync(board.Id, int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture), ct));
    }

    private static ColumnDto ColumnOf(BoardDto board, string column) =>
        board.Columns.FirstOrDefault(c => Same(c.Name, column.Trim()))
        ?? throw new NotFoundException("COLUMN_NOT_FOUND", $"Column not found. This board has: {string.Join(", ", board.Columns.Select(c => c.Name))}.");

    private Guid Person(IEnumerable<(Guid Id, string Name)> people, string person)
    {
        var list = people.ToList();
        person = person.Trim();
        if (Same(person, "me"))
            return currentUser.UserId!.Value; // the service says so when that isn't allowed
        var found = list.Where(p => Same(p.Name, person)).ToList();
        return found.Count switch
        {
            1 => found[0].Id,
            0 => throw new NotFoundException("PERSON_NOT_FOUND", $"Nobody here has that name. Choose from: {string.Join(", ", list.Select(p => p.Name))}."),
            _ => throw new ConflictException("PERSON_AMBIGUOUS", "Several people have this name. Do this one in the app."),
        };
    }

    private async Task<Guid> LabelAsync(BoardDto board, string label, CancellationToken ct)
    {
        var all = await labels.ListAsync(board.Id, ct);
        return (all.FirstOrDefault(l => Same(l.Name, label.Trim()))
            ?? throw new NotFoundException("LABEL_NOT_FOUND", all.Count == 0 ? "This board has no labels. A Board Admin makes them in the app."
                : $"Label not found. This board has: {string.Join(", ", all.Select(l => l.Name))}.")).Id;
    }

    /// <summary>The board's own ones, without the built-in properties. In its order, hidden ones too: hiding is only about the panel.</summary>
    private static IEnumerable<BoardFieldDto> OwnFields(BoardDto b) => b.Fields.Where(f => f.Name is not null);

    private static McpComment Comment(CommentDto c) => new(c.Id, c.Author.DisplayName, c.CreatedAt, c.Body);

    private async Task<McpTicket> DetailsAsync(BoardDto b, TicketDto t, CancellationToken ct) => new(
        Row(t, b.Prefix, b.Name, b.Columns), t.IsArchived, b.Columns.Any(c => c.Id == t.ColumnId && c.Category == ColumnCategory.Done),
        t.Watchers!.Any(w => w.Id == currentUser.UserId), t.CreatedBy.DisplayName, t.Reporter!.DisplayName, t.Description, CustomFields(b, t), t.Badges.Attachments,
        (await comments.ListAsync(b.Id, t.Id, ct)).Select(Comment).ToList());

    private static List<McpField> CustomFields(BoardDto b, TicketDto t) =>
        [.. from f in OwnFields(b)
            let stored = t.Fields?.FirstOrDefault(v => CustomField.KeyOf(v.FieldId) == f.Key)?.Value
            let shown = f.Type switch
            {
                CustomFieldType.Checkbox => stored is null ? null : "Yes",
                CustomFieldType.Dropdown => f.Options?.FirstOrDefault(o => o.Id.ToString() == stored)?.Name,
                _ => stored,
            }
            where shown is not null
            select new McpField(f.Name!, shown)];

    private McpTicketRow Row(TicketDto t, string prefix, string board, IReadOnlyList<ColumnDto> columns) => new(
        t.Key, t.Title, board, columns.FirstOrDefault(c => c.Id == t.ColumnId)?.Name ?? "", t.DueDate is { } due ? Text(due) : null, t.Priority?.ToString(),
        t.Assignees.Select(a => a.DisplayName).ToList(), t.Labels.Select(l => l.Name).ToList(), Url(prefix, t.Key));

    private string Url(string prefix, string key) => links.Absolute($"/b/{prefix}/{key}");

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? Date(string? text, string field) =>
        string.IsNullOrWhiteSpace(text) ? null
        : DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : throw new ValidationException("VALIDATION_FAILED", $"{field} must be a date such as 2026-12-31.");

    private static TicketPriority? Priority(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null
        : Enum.GetValues<TicketPriority>().Where(p => Same(p.ToString(), text.Trim())).Select(p => (TicketPriority?)p).FirstOrDefault()
          ?? throw new ValidationException("VALIDATION_FAILED", "priority must be Low, Medium, High or Urgent.");

    /// <summary>What a comment can hold, for the assistant: anything else would be dropped or show as it was typed.</summary>
    private const string CommentTags = "p, br, strong, em, u, s, code, pre, blockquote, ul, ol, li and a. No headings, tables or other tags";

    /// <summary>The same for a description.</summary>
    private const string Tags = "p, br, h1 to h3, strong, em, u, s, code, pre, blockquote, ul, ol, li and a. No tables or other tags";

    /// <summary>Plain text becomes paragraphs, as it was written; HTML goes on as it is, to the sanitizer in the service.</summary>
    private string Html(string text, bool forComment = false) => sanitizer.IsHtml(text, forComment)
        ? text
        : string.Concat(text.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => $"<p>{WebUtility.HtmlEncode(p).Replace("\n", "<br>")}</p>"));

    [GeneratedRegex(@"^(?<prefix>[A-Za-z]{2,6})-?(?<number>\d{1,9})$")]
    private static partial Regex KeyPattern();
}
