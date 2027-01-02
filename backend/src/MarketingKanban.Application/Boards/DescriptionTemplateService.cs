using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Boards;

public sealed record DescriptionTemplateDto(Guid Id, string Name, string Body);

/// <summary>
/// Board settings → Description templates (business-rules#Description templates). Board Admins make them; everyone on the
/// board reads them, to start a description from. Filling one in happens in the editor: the ticket only ever gets a text.
/// </summary>
public sealed class DescriptionTemplateService(IAppDbContext db, IAccessService access, IDescriptionSanitizer sanitizer, TimeProvider time,
    Activity.BoardLog log, Realtime.IBoardEvents events)
{
    /// <summary>By name.</summary>
    public async Task<IReadOnlyList<DescriptionTemplateDto>> ListAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await db.DescriptionTemplates.AsNoTracking().Where(t => t.BoardId == boardId).OrderBy(t => t.NormalizedName)
            .Select(t => new DescriptionTemplateDto(t.Id, t.Name, t.Body)).ToListAsync(ct);
    }

    public async Task<DescriptionTemplateDto> CreateAsync(Guid boardId, string name, string? body, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        var (validName, validBody) = Valid(name, body);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        await EnsureFreeAsync(boardId, validName, null, ct);
        await EnsureRoomAsync(boardId, ct);
        var template = new DescriptionTemplate
        {
            Id = Guid.NewGuid(), BoardId = boardId, Name = validName, NormalizedName = DescriptionTemplate.Normalize(validName), Body = validBody,
            CreatedAt = time.GetUtcNow(),
        };
        db.DescriptionTemplates.Add(template);
        log.Add(boardId, BoardSubject.Template, BoardAction.Added, validName);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, CancellationToken.None); // an admin with the Activity page open
        return new DescriptionTemplateDto(template.Id, template.Name, template.Body);
    }

    public async Task<DescriptionTemplateDto> UpdateAsync(Guid boardId, Guid templateId, string name, string? body, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        var (validName, validBody) = Valid(name, body);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var template = await db.DescriptionTemplates.SingleOrDefaultAsync(t => t.Id == templateId && t.BoardId == boardId, ct) ?? throw NotFound();
        await EnsureFreeAsync(boardId, validName, templateId, ct);
        log.Renamed(boardId, BoardSubject.Template, template.Name, validName);
        if (template.Body != validBody)
            log.Add(boardId, BoardSubject.Template, BoardAction.Changed, validName, detail: BoardDetail.Text);
        (template.Name, template.NormalizedName, template.Body) = (validName, DescriptionTemplate.Normalize(validName), validBody);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, CancellationToken.None);
        return new DescriptionTemplateDto(template.Id, template.Name, template.Body);
    }

    /// <summary>Tickets started from it keep their text. A Board Admin can put it back for 30 days (#231).</summary>
    public async Task DeleteAsync(Guid boardId, Guid templateId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        // The board lock: an update of it at the same moment saves first, or finds it gone.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var one = db.DescriptionTemplates.Where(t => t.Id == templateId && t.BoardId == boardId);
        var name = await one.Select(t => t.Name).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var now = time.GetUtcNow();
        await one.MarkDeletedAsync(now, ct);
        log.Deleted(DeletedKind.Template, boardId, templateId, name, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, CancellationToken.None);
    }

    /// <summary>
    /// Puts a deleted template back (#231). <paramref name="name"/> when its own is in use by now. In the caller's
    /// transaction, which holds the board lock; the caller saves.
    /// </summary>
    internal async Task<string> PutBackAsync(Guid boardId, Guid templateId, string? name, CancellationToken ct)
    {
        var template = await db.DescriptionTemplates.OnlyDeleted().SingleOrDefaultAsync(t => t.Id == templateId && t.BoardId == boardId, ct) ?? throw NotFound();
        template.Name = name is null ? template.Name : Valid(name, template.Body).Name;
        template.NormalizedName = DescriptionTemplate.Normalize(template.Name);
        await EnsureFreeAsync(boardId, template.Name, templateId, ct);
        await EnsureRoomAsync(boardId, ct);
        template.DeletedAt = null;
        return template.Name;
    }

    /// <summary>Under the board lock, so parallel creates can't pass the limit together.</summary>
    private async Task EnsureRoomAsync(Guid boardId, CancellationToken ct)
    {
        if (await db.DescriptionTemplates.CountAsync(t => t.BoardId == boardId, ct) >= DescriptionTemplate.MaxPerBoard)
            throw new ConflictException("TEMPLATE_LIMIT", $"A board can have at most {DescriptionTemplate.MaxPerBoard} description templates.");
    }

    private (string Name, string Body) Valid(string name, string? body)
    {
        var errors = new Dictionary<string, string[]>();
        name = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        if (name.Length is 0 or > DescriptionTemplate.MaxNameLength)
            errors["name"] = [$"Use 1 to {DescriptionTemplate.MaxNameLength} characters."];
        var clean = sanitizer.SanitizeTemplate(body);
        if (clean is null)
            errors["body"] = ["Write the text a description starts with."];
        else if (clean.Length > Ticket.MaxDescriptionLength)
            errors["body"] = ["This text is too long."];
        return errors.Count > 0 ? throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.", errors) : (name, clean!);
    }

    private async Task EnsureFreeAsync(Guid boardId, string name, Guid? except, CancellationToken ct)
    {
        var normalized = DescriptionTemplate.Normalize(name);
        if (await db.DescriptionTemplates.AnyAsync(t => t.BoardId == boardId && t.NormalizedName == normalized && t.Id != except, ct))
            throw new ConflictException("TEMPLATE_NAME_TAKEN", "This board already has a description template with that name.");
    }

    private static NotFoundException NotFound() => new("TEMPLATE_NOT_FOUND", "This description template doesn't exist anymore.");
}
