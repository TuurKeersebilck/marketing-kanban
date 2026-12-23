using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Boards;

/// <summary>A property in the ticket panel, at its place in the board's order (#196).</summary>
public sealed record BoardFieldDto(string Key, bool IsHidden);

/// <summary>
/// Board settings → Fields (business-rules#Fields): one order and one choice of what shows, for everyone on the board.
/// Display only: values, notifications, reminders and filters don't look at it.
/// </summary>
public sealed class BoardFieldService(IAppDbContext db, IAccessService access, BoardService boards, Realtime.IBoardEvents events)
{
    /// <param name="fields">Every field in the new order. A field that isn't in it keeps showing, at the end; an empty
    /// list is the default order with everything shown.</param>
    public async Task<BoardDto> ArrangeAsync(Guid boardId, IReadOnlyList<BoardFieldDto> fields, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        var order = fields.Select(f => f.Key).ToArray();
        if (order.Distinct().Count() != order.Length || order.Except(TicketFields.BuiltIn).Any())
            throw new ValidationException("FIELDS_CHANGED", "The fields of this board changed in the meantime. Reload the page.");
        var hidden = fields.Where(f => f.IsHidden).Select(f => f.Key).ToArray();

        await db.Boards.Where(b => b.Id == boardId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.FieldOrder, order).SetProperty(b => b.HiddenFields, hidden), ct);
        await events.BoardChangedAsync(boardId, ct); // an open ticket shows them the new way
        return await boards.ReadAsync(boardId, ct);
    }
}
