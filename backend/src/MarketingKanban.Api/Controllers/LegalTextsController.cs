using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>
/// Twice the limit, as for descriptions: the pasted text is measured after cleaning. ChangedAt is that of the text it
/// started from, null when there was none.
/// </summary>
public sealed record LegalTextRequest([MaxLength(LegalText.MaxLength * 2)] string? Body, DateTimeOffset? ChangedAt);

/// <summary>The privacy notice and the terms of use (#239). {kind} is "privacy" or "terms".</summary>
public sealed class LegalTextsController(LegalTextService texts) : ApiControllerBase
{
    /// <summary>Anonymous on purpose: people read it before they have an account.</summary>
    [HttpGet("api/legal/{kind}")]
    [AllowAnonymous]
    public Task<LegalTextDto> Get(string kind, CancellationToken ct) => texts.GetAsync(kind, ct);

    [HttpGet("api/settings/legal")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<IReadOnlyList<LegalTextDto>> GetAll(CancellationToken ct) => texts.GetAllAsync(ct);

    [HttpPut("api/settings/legal/{kind}")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<IReadOnlyList<LegalTextDto>> Save(string kind, LegalTextRequest request, CancellationToken ct) =>
        texts.SaveAsync(kind, request.Body, request.ChangedAt, ct);
}
