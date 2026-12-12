using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Search;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

public sealed class SearchController(SearchService search) : ApiControllerBase
{
    /// <summary>Quick jump: tickets on boards the caller can see (scoped in the service).</summary>
    [HttpGet("api/search")]
    [Authorize]
    public Task<IReadOnlyList<SearchResultDto>> Search([FromQuery] string? q, CancellationToken ct) => search.SearchAsync(q, ct);

    /// <summary>The board search box: ids of matching active tickets on that board.</summary>
    [HttpGet("api/boards/{boardId:guid}/tickets/search")]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<Guid>> BoardSearch(Guid boardId, [FromQuery] string? q, CancellationToken ct) =>
        search.BoardTicketIdsAsync(boardId, q, ct);
}
