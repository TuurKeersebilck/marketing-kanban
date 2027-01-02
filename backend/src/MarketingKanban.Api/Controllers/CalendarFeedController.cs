using System.Text;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Calendars;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MarketingKanban.Api.Controllers;

/// <summary>The caller's due dates in their own calendar (#260).</summary>
public sealed class CalendarFeedController(CalendarFeedService feeds) : ApiControllerBase
{
    private const string Mine = "api/me/calendar-feed";

    [HttpGet(Mine)]
    [Authorize]
    public Task<CalendarFeedDto> Get(CancellationToken ct) => feeds.GetAsync(ct);

    /// <summary>Switches it on, or replaces the address. The only answer with the address in it.</summary>
    [HttpPost(Mine)]
    [Authorize]
    public Task<NewCalendarFeedDto> MakeAddress(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return feeds.MakeAddressAsync(AuthCookie.SessionId(User), ct);
    }

    [HttpDelete(Mine)]
    [Authorize]
    public async Task<IActionResult> TurnOff(CancellationToken ct)
    {
        await feeds.TurnOffAsync(ct);
        return NoContent();
    }

    /// <summary>What the calendar reads. Anonymous: it can't sign in, the secret in the address says whose it is.</summary>
    [HttpGet(CalendarFeedService.Path + "{token}.ics")]
    [HttpHead(CalendarFeedService.Path + "{token}.ics")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimit.CalendarFeedPolicy)]
    public async Task<IActionResult> Read(string token, CancellationToken ct)
    {
        var text = await feeds.ReadAsync(token, ct);
        Response.Headers.CacheControl = "private, no-cache"; // nothing in between keeps a copy
        return Content(text, "text/calendar", Encoding.UTF8);
    }
}
