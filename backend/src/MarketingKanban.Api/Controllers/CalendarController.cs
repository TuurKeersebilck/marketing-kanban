using System.ComponentModel.DataAnnotations;
using MarketingKanban.Application.Tickets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The calendar of all boards (#256): scoped to boards the caller can see in the service.</summary>
public sealed class CalendarController(TicketService tickets) : ApiControllerBase
{
    [HttpGet("api/calendar")]
    [Authorize]
    public Task<CalendarDto> Get([FromQuery, Required] DateOnly? from, [FromQuery, Required] DateOnly? to, CancellationToken ct, [FromQuery] string? q = null) =>
        tickets.CalendarAsync(from!.Value, to!.Value, q, ct);
}
