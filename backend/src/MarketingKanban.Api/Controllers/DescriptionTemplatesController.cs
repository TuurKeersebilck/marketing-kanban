using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The lengths only stop oversized bodies; the real rules run after sanitizing in DescriptionTemplateService.</summary>
public sealed record DescriptionTemplateRequest(
    [Required, MaxLength(DescriptionTemplate.MaxNameLength * 2)] string? Name,
    [MaxLength(Ticket.MaxDescriptionLength * 2)] string? Body);

/// <summary>Texts to start a ticket's description from (#192): Board Admins make them, everyone on the board uses them.</summary>
[Route("api/boards/{boardId:guid}/description-templates")]
public sealed class DescriptionTemplatesController(DescriptionTemplateService templates) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<DescriptionTemplateDto>> List(Guid boardId, CancellationToken ct) => templates.ListAsync(boardId, ct);

    [HttpPost]
    [RequiresPermission(Permission.BoardManage)]
    public async Task<ActionResult<DescriptionTemplateDto>> Create(Guid boardId, DescriptionTemplateRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await templates.CreateAsync(boardId, request.Name!, request.Body, ct));

    [HttpPut("{templateId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<DescriptionTemplateDto> Update(Guid boardId, Guid templateId, DescriptionTemplateRequest request, CancellationToken ct) =>
        templates.UpdateAsync(boardId, templateId, request.Name!, request.Body, ct);

    [HttpDelete("{templateId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public async Task<IActionResult> Delete(Guid boardId, Guid templateId, CancellationToken ct)
    {
        await templates.DeleteAsync(boardId, templateId, ct);
        return NoContent();
    }
}
