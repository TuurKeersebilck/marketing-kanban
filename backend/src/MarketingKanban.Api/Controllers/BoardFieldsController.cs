using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <param name="Fields">Every field in the new order; empty for the default.</param>
public sealed record ArrangeFieldsRequest([Required, MaxLength(100)] IReadOnlyList<ArrangedField?>? Fields);

public sealed record ArrangedField([Required, MaxLength(50)] string? Key, bool IsHidden);

/// <summary>The lengths here only stop oversized bodies; the real rules run after trimming in BoardFieldService.</summary>
public sealed record AddFieldRequest(
    [Required, MaxLength(CustomField.MaxNameLength * 2)] string? Name,
    [Required] CustomFieldType? Type,
    [MaxLength(CustomField.MaxOptions)] IReadOnlyList<string?>? Options = null);

public sealed record ChangeFieldRequest(
    [Required, MaxLength(CustomField.MaxNameLength * 2)] string? Name,
    [MaxLength(CustomField.MaxOptions)] IReadOnlyList<FieldOptionRequest?>? Options = null,
    [MaxLength(CustomField.MaxOptions)] IReadOnlyList<Guid>? RemovedOptions = null);

public sealed record FieldOptionRequest(Guid? Id, [Required, MaxLength(CustomField.MaxNameLength * 2)] string? Name);

/// <summary>Board settings → Fields (#196, #197). Every change returns the board, with its fields in order.</summary>
[Route("api/boards/{boardId:guid}/fields")]
public sealed class BoardFieldsController(BoardFieldService fields) : ApiControllerBase
{
    /// <summary>The order of the ticket panel's properties and which ones show, for everyone on the board.</summary>
    [HttpPut]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Arrange(Guid boardId, ArrangeFieldsRequest request, CancellationToken ct) =>
        fields.ArrangeAsync(boardId, [.. request.Fields!.Select(f => (f?.Key ?? "", f?.IsHidden ?? false))], ct);

    [HttpPost]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Add(Guid boardId, AddFieldRequest request, CancellationToken ct) =>
        fields.AddAsync(boardId, request.Name!, request.Type!.Value, [.. (request.Options ?? []).Select(o => o ?? "")], ct);

    [HttpPut("{fieldId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Change(Guid boardId, Guid fieldId, ChangeFieldRequest request, CancellationToken ct) =>
        fields.ChangeAsync(boardId, fieldId, request.Name!, [.. (request.Options ?? []).Select(o => new FieldOptionInput(o?.Id, o?.Name ?? ""))],
            request.RemovedOptions ?? [], ct);

    /// <summary>For the confirm: how many tickets have something in it.</summary>
    [HttpGet("{fieldId:guid}/usage")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<FieldUsageDto> Usage(Guid boardId, Guid fieldId, CancellationToken ct) => fields.UsageAsync(boardId, fieldId, ct);

    [HttpDelete("{fieldId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Delete(Guid boardId, Guid fieldId, CancellationToken ct) => fields.DeleteAsync(boardId, fieldId, ct);
}
