using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Realtime;

/// <summary>
/// Whether a given user may watch a board live: the <see cref="Permission.BoardView"/> rule for that user,
/// read fresh from the database (a hub connection outlives the request that opened it, so it can't use the
/// caller's cached access).
/// </summary>
public sealed class BoardViewCheck(IAppDbContext db)
{
    public async Task<bool> CanViewAsync(Guid userId, Guid boardId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.WorkspaceRole, u.IsDisabled }).SingleOrDefaultAsync(ct);
        if (user is null || user.IsDisabled)
            return false;
        var board = await db.Boards.AsNoTracking().Where(b => b.Id == boardId)
            .Select(b => new { b.IsArchived, Role = b.Members.Where(m => m.UserId == userId).Select(m => (BoardRole?)m.Role).FirstOrDefault() })
            .SingleOrDefaultAsync(ct);
        return board is not null && RolePermissions.Grants(user.WorkspaceRole, board.Role, Permission.BoardView, board.IsArchived);
    }
}
