using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Feedback;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

public sealed record FeedbackDoneRequest([Required] bool? Done);

/// <summary>Settings → Workspace → Feedback (#198), for admins. Reports come in through the MCP tool report_feedback only.</summary>
[Route("api/feedback")]
public sealed class FeedbackController(FeedbackService feedback) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<FeedbackList> List([FromQuery] bool done, CancellationToken ct) => feedback.ListAsync(done, ct);

    /// <summary>How many are open, for the settings menu.</summary>
    [HttpGet("open-count")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<int> OpenCount(CancellationToken ct) => feedback.CountOpenAsync(ct);

    [HttpGet("{id:guid}")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<FeedbackDetails> Get(Guid id, CancellationToken ct) => feedback.GetAsync(id, ct);

    [HttpPut("{id:guid}/done")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public async Task<IActionResult> SetDone(Guid id, FeedbackDoneRequest request, CancellationToken ct)
    {
        await feedback.SetDoneAsync(id, request.Done!.Value, ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await feedback.DeleteAsync(id, ct);
        return NoContent();
    }
}
