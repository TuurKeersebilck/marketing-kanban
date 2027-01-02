using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Boards;

public sealed record SavedFilterDto(Guid Id, string Name, string Query);

/// <summary>
/// Someone's own saved filters on a board (business-rules#Saved filters, #261). Everyone who sees the board can have them: it
/// changes nothing for anyone else, so nothing is logged and no open page hears of it. Always the caller's own rows, whatever
/// their role.
/// </summary>
public sealed class SavedFilterService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time)
{
    /// <summary>By name.</summary>
    public async Task<IReadOnlyList<SavedFilterDto>> ListAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await Mine(boardId).AsNoTracking().OrderBy(f => f.NormalizedName).Select(f => new SavedFilterDto(f.Id, f.Name, f.Query)).ToListAsync(ct);
    }

    public async Task<SavedFilterDto> CreateAsync(Guid boardId, string name, string query, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        var filter = new SavedFilter { Id = Guid.NewGuid(), UserId = Me, BoardId = boardId, CreatedAt = time.GetUtcNow() };
        Set(filter, name, query);
        // Two tabs at the same moment could make one more than fits: that harms nobody, so no lock.
        if (await Mine(boardId).CountAsync(ct) >= SavedFilter.MaxPerBoard)
            throw new ConflictException("FILTER_LIMIT", $"You can save at most {SavedFilter.MaxPerBoard} filters on a board. Delete one first.");
        db.SavedFilters.Add(filter);
        return await SaveAsync(filter, ct);
    }

    /// <summary>What isn't given stays: a new name in one tab doesn't put back filters that another tab changed.</summary>
    public async Task<SavedFilterDto> UpdateAsync(Guid boardId, Guid filterId, string? name, string? query, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        var filter = await Mine(boardId).SingleOrDefaultAsync(f => f.Id == filterId, ct) ?? throw NotFound();
        Set(filter, name ?? filter.Name, query ?? filter.Query);
        return await SaveAsync(filter, ct);
    }

    public async Task DeleteAsync(Guid boardId, Guid filterId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        if (await Mine(boardId).Where(f => f.Id == filterId).ExecuteDeleteAsync(ct) == 0)
            throw NotFound();
    }

    private Guid Me => currentUser.UserId!.Value;

    private IQueryable<SavedFilter> Mine(Guid boardId)
    {
        var me = Me;
        return db.SavedFilters.Where(f => f.UserId == me && f.BoardId == boardId);
    }

    private static void Set(SavedFilter filter, string name, string query)
    {
        name = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        var errors = new Dictionary<string, string[]>();
        if (name.Length is 0 or > SavedFilter.MaxNameLength)
            errors["name"] = [$"Use 1 to {SavedFilter.MaxNameLength} characters."];
        if (!SavedFilter.IsQuery(query))
            errors["query"] = ["These filters can't be saved."];
        if (errors.Count > 0)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.", errors);
        (filter.Name, filter.NormalizedName, filter.Query) = (name, SavedFilter.Normalize(name), query);
    }

    private async Task<SavedFilterDto> SaveAsync(SavedFilter filter, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            throw new ConflictException("FILTER_NAME_TAKEN", "You already have a saved filter with this name on this board.");
        }
        catch (DbUpdateConcurrencyException)
        {
            throw NotFound(); // deleted in another tab meanwhile
        }
        return new SavedFilterDto(filter.Id, filter.Name, filter.Query);
    }

    private static NotFoundException NotFound() => new("FILTER_NOT_FOUND", "This saved filter doesn't exist anymore.");
}
