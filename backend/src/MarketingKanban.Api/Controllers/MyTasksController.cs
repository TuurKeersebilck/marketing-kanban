using MarketingKanban.Application.Tickets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The caller's own open tickets across boards (#34): scoped to boards they can see in the service.</summary>
public sealed class MyTasksController(TicketService tickets) : ApiControllerBase
{
    [HttpGet("api/me/tasks")]
    [Authorize]
    public Task<MyTasksDto> Get(CancellationToken ct) => tickets.MyTasksAsync(ct);
}
