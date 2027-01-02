using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Activity;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>What to look for in the Activity page. Everything can be combined, except a person with <c>automation</c>.</summary>
public sealed record ActivityQuery(
    [FromQuery] Guid? PersonId = null, [FromQuery] bool Automation = false, [FromQuery] int? Ticket = null, [FromQuery] ActivityKind? Kind = null)
{
    public ActivityFilter ToFilter() => new(PersonId, Automation, Ticket, Kind);
}

/// <summary>Who did what on a board (#232), for Board Admins: the Activity page. What can be restored is <see cref="DeletionsController"/>.</summary>
[Route("api/boards/{boardId:guid}/activity")]
public sealed class ActivityController(ActivityService activity) : ApiControllerBase
{
    /// <summary>
    /// Newest first, 50 at a time: <c>before</c>, <c>beforeStep</c> and <c>beforeId</c> (createdAt, step and id of the last
    /// line) for the next page.
    /// </summary>
    [HttpGet]
    [RequiresPermission(Permission.BoardManage)]
    public Task<IReadOnlyList<ActivityDto>> List(Guid boardId, [FromQuery] ActivityQuery query, CancellationToken ct,
        [FromQuery] DateTimeOffset? before = null, [FromQuery] int? beforeStep = null, [FromQuery] Guid? beforeId = null)
    {
        var after = (before, beforeStep, beforeId) switch
        {
            (null, null, null) => null,
            ({ } at, { } step, { } id) => new ActivityCursor(at, step, id),
            _ => throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["before"] = ["Give before, beforeStep and beforeId together, or none of them."] }),
        };
        return activity.ListAsync(boardId, query.ToFilter(), after, ct);
    }

    /// <summary>Everyone who did something on this board, for the filter.</summary>
    [HttpGet("people")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<IReadOnlyList<UserRefDto>> People(Guid boardId, CancellationToken ct) => activity.PeopleAsync(boardId, ct);
}
