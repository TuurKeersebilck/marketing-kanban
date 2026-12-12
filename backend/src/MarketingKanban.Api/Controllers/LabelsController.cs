using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Labels;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The length only stops oversized bodies; the real rule runs after trimming in LabelService.</summary>
public sealed record LabelRequest([Required, MaxLength(Label.MaxNameLength * 2)] string? Name, [Required] LabelColor? Color);

/// <summary>Board settings → Labels; creating also from the ticket's label picker (#92).</summary>
[Route("api/boards/{boardId:guid}/labels")]
public sealed class LabelsController(LabelService labels) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<LabelDto>> List(Guid boardId, CancellationToken ct) => labels.ListAsync(boardId, ct);

    [HttpPost]
    [RequiresPermission(Permission.LabelCreate)]
    public async Task<ActionResult<LabelDto>> Create(Guid boardId, LabelRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await labels.CreateAsync(boardId, request.Name!, request.Color!.Value, ct));

    [HttpPut("{labelId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<LabelDto> Update(Guid boardId, Guid labelId, LabelRequest request, CancellationToken ct) =>
        labels.UpdateAsync(boardId, labelId, request.Name!, request.Color!.Value, ct);

    [HttpDelete("{labelId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public async Task<IActionResult> Delete(Guid boardId, Guid labelId, CancellationToken ct)
    {
        await labels.DeleteAsync(boardId, labelId, ct);
        return NoContent();
    }
}
