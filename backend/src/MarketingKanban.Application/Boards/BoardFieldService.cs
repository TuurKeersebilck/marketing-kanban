using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Boards;

/// <summary>
/// A property in the ticket panel, at its place in the board's order (#196). A custom field (#197) has a name and a type,
/// and its id as the key; a built-in one only its key.
/// </summary>
/// <param name="Options">For a dropdown.</param>
public sealed record BoardFieldDto(string Key, bool IsHidden, string? Name = null, CustomFieldType? Type = null, IReadOnlyList<FieldOptionDto>? Options = null);

public sealed record FieldOptionDto(Guid Id, string Name);

/// <summary>An option as the dialog sends it: with the id of the one to rename, or without for a new one.</summary>
public sealed record FieldOptionInput(Guid? Id, string Name);

/// <summary>How many tickets have something in a field, archived ones included, and per option: for the confirm before deleting.</summary>
public sealed record FieldUsageDto(int Tickets, IReadOnlyList<OptionUsageDto> Options);

public sealed record OptionUsageDto(Guid Id, int Tickets);

/// <summary>
/// Board settings → Fields. The order and what shows (business-rules#Fields) is one choice for everyone on the board, and
/// display only: values, notifications, reminders and filters don't look at it. Custom fields (business-rules#Custom fields)
/// change under the board lock, like filling them in, so a value can't be saved for a field that is being deleted.
/// </summary>
public sealed class BoardFieldService(IAppDbContext db, IAccessService access, BoardService boards, TimeProvider time,
    Activity.BoardLog log, Realtime.IBoardEvents events)
{
    /// <param name="fields">Every field in the new order. A field that isn't in it keeps showing, at the end; an empty
    /// list is the default order with everything shown.</param>
    public async Task<BoardDto> ArrangeAsync(Guid boardId, IReadOnlyList<(string Key, bool IsHidden)> fields, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var custom = (await db.CustomFields.Where(f => f.BoardId == boardId).OrderBy(f => f.CreatedAt).ThenBy(f => f.Id)
            .Select(f => new { f.Id, f.Name }).ToListAsync(ct)).ToDictionary(f => CustomField.KeyOf(f.Id), f => f.Name);
        var order = fields.Select(f => f.Key).ToArray();
        if (order.Distinct().Count() != order.Length || order.Except(TicketFields.BuiltIn).Except(custom.Keys).Any())
            throw new ValidationException("FIELDS_CHANGED", "Someone else changed the fields of this board in the meantime. Make your change again.");
        var hidden = fields.Where(f => f.IsHidden).Select(f => f.Key).ToArray();

        var board = await db.Boards.SingleAsync(b => b.Id == boardId, ct);
        string[] known = [.. TicketFields.BuiltIn, .. custom.Keys];
        LogArrangement(boardId, TicketFields.Arrange(board.FieldOrder, board.HiddenFields, known), TicketFields.Arrange(order, hidden, known),
            key => custom.TryGetValue(key, out var name) ? name : TicketFields.NameOf(key));
        (board.FieldOrder, board.HiddenFields) = (order, hidden);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ct); // an open ticket shows them the new way
    }

    private void LogArrangement(Guid boardId, IReadOnlyList<(string Key, bool IsHidden)> before, IReadOnlyList<(string Key, bool IsHidden)> after,
        Func<string, string> nameOf)
    {
        string Names(IReadOnlyList<(string Key, bool IsHidden)> fields) => string.Join(", ", fields.Select(f => nameOf(f.Key)));
        if (!before.Select(f => f.Key).SequenceEqual(after.Select(f => f.Key)))
            log.Add(boardId, BoardSubject.Field, BoardAction.Moved, "", Names(before), Names(after));
        var wasHidden = before.ToDictionary(f => f.Key, f => f.IsHidden);
        foreach (var (key, isHidden) in after.Where(f => f.IsHidden != wasHidden[f.Key]))
            log.Add(boardId, BoardSubject.Field, isHidden ? BoardAction.Hidden : BoardAction.Shown, nameOf(key));
    }

    /// <summary>Adds a field, shown after the others. <paramref name="options"/> only for a dropdown, at least one.</summary>
    public async Task<BoardDto> AddAsync(Guid boardId, string name, CustomFieldType type, IReadOnlyList<string> options, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        name = ValidName(name, "name");
        if (!Enum.IsDefined(type))
            throw Invalid("type", "Choose a type from the list.");
        if (type != CustomFieldType.Dropdown && options.Count > 0)
            throw Invalid("options", "Only a dropdown has options.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        await EnsureFreeAsync(boardId, name, null, ct);
        await EnsureRoomAsync(boardId, ct);
        var field = new CustomField
        {
            Id = Guid.NewGuid(), BoardId = boardId, Name = name, NormalizedName = CustomField.Normalize(name), Type = type, CreatedAt = time.GetUtcNow(),
        };
        SetOptions(field, [.. options.Select(o => new FieldOptionInput(null, o))]);
        db.CustomFields.Add(field);
        log.Add(boardId, BoardSubject.Field, BoardAction.Added, name, newValue: type.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ct);
    }

    /// <summary>
    /// Renames the field, and for a dropdown renames and adds options. An option goes only when it is in
    /// <paramref name="removed"/>, never because it isn't in <paramref name="options"/>: someone else may have just added it.
    /// </summary>
    public async Task<BoardDto> ChangeAsync(Guid boardId, Guid fieldId, string name, IReadOnlyList<FieldOptionInput> options,
        IReadOnlyList<Guid> removed, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        name = ValidName(name, "name");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var field = await db.CustomFields.Include(f => f.Options).SingleOrDefaultAsync(f => f.Id == fieldId && f.BoardId == boardId, ct) ?? throw NotFound();
        if (field.Type != CustomFieldType.Dropdown && options.Count > 0)
            throw Invalid("options", "Only a dropdown has options.");
        await EnsureFreeAsync(boardId, name, fieldId, ct);
        log.Renamed(boardId, BoardSubject.Field, field.Name, name);
        var before = field.Options.ToDictionary(o => o.Id, o => o.Name);
        field.Name = name;
        field.NormalizedName = CustomField.Normalize(name);
        field.Options.RemoveAll(o => removed.Contains(o.Id)); // its values go by the cascade
        SetOptions(field, options);
        foreach (var (id, option) in before)
            log.Changed(boardId, BoardSubject.Field, name, BoardDetail.Option, option, field.Options.Find(o => o.Id == id)?.Name);
        foreach (var added in field.Options.Where(o => !before.ContainsKey(o.Id)))
            log.Changed(boardId, BoardSubject.Field, name, BoardDetail.Option, null, added.Name);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ct);
    }

    /// <summary>
    /// With what every ticket has in it. Their activity keeps the changes made before. A Board Admin can put it back for 30
    /// days (#231), with those values.
    /// </summary>
    public async Task<BoardDto> DeleteAsync(Guid boardId, Guid fieldId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var one = db.CustomFields.Where(f => f.Id == fieldId && f.BoardId == boardId);
        var name = await one.Select(f => f.Name).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var now = time.GetUtcNow();
        await one.MarkDeletedAsync(now, ct);
        log.Deleted(DeletedKind.Field, boardId, fieldId, name, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ct);
    }

    /// <summary>
    /// Puts a deleted field back (#231), where it was in the board's order if that wasn't changed. <paramref name="name"/> when
    /// its own is in use by now. In the caller's transaction, which holds the board lock; the caller saves.
    /// </summary>
    internal async Task<string> PutBackAsync(Guid boardId, Guid fieldId, string? name, CancellationToken ct)
    {
        var field = await db.CustomFields.OnlyDeleted().SingleOrDefaultAsync(f => f.Id == fieldId && f.BoardId == boardId, ct) ?? throw NotFound();
        field.Name = name is null ? field.Name : ValidName(name, "name");
        field.NormalizedName = CustomField.Normalize(field.Name);
        await EnsureFreeAsync(boardId, field.Name, fieldId, ct);
        await EnsureRoomAsync(boardId, ct);
        field.DeletedAt = null;
        return field.Name;
    }

    private async Task EnsureRoomAsync(Guid boardId, CancellationToken ct)
    {
        if (await db.CustomFields.CountAsync(f => f.BoardId == boardId, ct) >= CustomField.MaxPerBoard)
            throw new ConflictException("FIELD_LIMIT", $"A board can have at most {CustomField.MaxPerBoard} fields of its own.");
    }

    public async Task<FieldUsageDto> UsageAsync(Guid boardId, Guid fieldId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        if (!await db.CustomFields.AnyAsync(f => f.Id == fieldId && f.BoardId == boardId, ct))
            throw NotFound();
        var values = db.TicketFieldValues.Where(v => v.FieldId == fieldId);
        // Deleted tickets don't count for the field: nobody sees them, and both can come back (#231). A removed option can't
        // come back, so there they do.
        var tickets = await values.CountAsync(v => db.Tickets.Any(t => t.Id == v.TicketId), ct);
        var options = await values.Where(v => v.OptionId != null).GroupBy(v => v.OptionId)
            .Select(g => new { g.Key, Tickets = g.Count() }).ToListAsync(ct);
        return new FieldUsageDto(tickets, [.. options.Select(o => new OptionUsageDto(o.Key!.Value, o.Tickets))]);
    }

    private void SetOptions(CustomField field, IReadOnlyList<FieldOptionInput> options)
    {
        foreach (var input in options)
        {
            var name = ValidName(input.Name, "options");
            if (input.Id is { } id)
            {
                var option = field.Options.Find(o => o.Id == id)
                    ?? throw new ValidationException("FIELDS_CHANGED", "The options of this field changed in the meantime. Close this and open it again.");
                (option.Name, option.NormalizedName) = (name, CustomField.Normalize(name));
                continue;
            }
            var added = new CustomFieldOption
            {
                Id = Guid.NewGuid(), FieldId = field.Id, Name = name, NormalizedName = CustomField.Normalize(name),
                Position = field.Options.Count == 0 ? 0 : field.Options.Max(o => o.Position) + 1,
            };
            field.Options.Add(added);
            if (db.Entry(field).State != EntityState.Detached)
                db.Entry(added).State = EntityState.Added; // it has a key already, so EF would take it for an existing row
        }
        if (field.Type != CustomFieldType.Dropdown)
            return;
        if (field.Options.Count is 0 or > CustomField.MaxOptions)
            throw Invalid("options", field.Options.Count == 0 ? "Add at least one option." : $"Use at most {CustomField.MaxOptions} options.");
        if (field.Options.DistinctBy(o => o.NormalizedName).Count() != field.Options.Count)
            throw Invalid("options", "Two options have the same name.");
    }

    private async Task EnsureFreeAsync(Guid boardId, string name, Guid? except, CancellationToken ct)
    {
        var normalized = CustomField.Normalize(name);
        if (TicketFields.ReservedNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            || await db.CustomFields.AnyAsync(f => f.BoardId == boardId && f.NormalizedName == normalized && f.Id != except, ct))
            throw new ConflictException("FIELD_NAME_TAKEN", "Tickets on this board already have a field with that name.");
    }

    private static string ValidName(string name, string where)
    {
        name = new string([.. name.ReplaceLineEndings(" ").Where(c => !char.IsControl(c))]).Trim();
        return name.Length is 0 or > CustomField.MaxNameLength ? throw Invalid(where, $"Use 1 to {CustomField.MaxNameLength} characters.") : name;
    }

    private async Task<BoardDto> ChangedAsync(Guid boardId, CancellationToken ct)
    {
        await events.BoardChangedAsync(boardId, ct);
        return await boards.ReadAsync(boardId, ct);
    }

    private static ValidationException Invalid(string field, string message) =>
        new("VALIDATION_FAILED", "Some fields are invalid.", new Dictionary<string, string[]> { [field] = [message] });

    private static NotFoundException NotFound() => new("FIELD_NOT_FOUND", "This field doesn't exist anymore.");
}
