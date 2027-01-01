using System.Text.Json;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Imports;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace MarketingKanban.Api.Controllers;

/// <summary>A new board from another tool's export (#255). Both take the file as multipart/form-data, in the field "file".</summary>
[Route("api/boards/import/trello")]
public sealed class ImportsController(TrelloImportService trello, IOptions<JsonOptions> json) : ApiControllerBase
{
    /// <summary>The multipart framing and the choices around the file.</summary>
    private const long Framing = 1024 * 1024;

    /// <summary>What the import would make, and what has to be chosen. Saves nothing.</summary>
    [HttpPost("preview")]
    [RequiresPermission(Permission.BoardCreate)]
    [RequestSizeLimit(TrelloExport.MaxBytes + Framing)]
    [DisableFormValueModelBinding]
    public async Task<TrelloPreviewDto> Preview(CancellationToken ct)
    {
        var (_, file) = await ReadAsync(ct);
        await using var stream = file.OpenReadStream();
        return await trello.PreviewAsync(stream, ct);
    }

    /// <summary>The same file again, with the choices as JSON in the field "options" (<see cref="TrelloImportOptions"/>).</summary>
    [HttpPost]
    [RequiresPermission(Permission.BoardCreate)]
    [RequestSizeLimit(TrelloExport.MaxBytes + Framing)]
    [DisableFormValueModelBinding]
    public async Task<ActionResult<TrelloImportDto>> Import(CancellationToken ct)
    {
        var (form, file) = await ReadAsync(ct);
        var options = Options(form["options"]);
        await using var stream = file.OpenReadStream();
        var made = await trello.ImportAsync(stream, options, ct);
        return CreatedAtAction(nameof(BoardsController.Get), "Boards", new { boardId = made.Board.Id }, made);
    }

    // Read here, not by model binding: binding turns Kestrel's 413 into a generic 400 VALIDATION_FAILED (like an attachment).
    private async Task<(IFormCollection Form, IFormFile File)> ReadAsync(CancellationToken ct)
    {
        if (!Request.HasFormContentType)
            throw new ValidationException("VALIDATION_FAILED", "Send the file as multipart/form-data.");
        var form = await Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file") ?? throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
            new Dictionary<string, string[]> { ["file"] = ["Choose a file."] });
        if (file.Length > TrelloExport.MaxBytes)
            throw new ValidationException("FILE_TOO_LARGE", "Files can be at most 25 MB.");
        return (form, file);
    }

    private TrelloImportOptions Options(string? text)
    {
        try
        {
            if (JsonSerializer.Deserialize<TrelloImportOptions>(text ?? "", json.Value.JsonSerializerOptions) is
                { Name: not null, Prefix: not null, Columns: not null, Members: not null } options
                && options.Columns.All(c => c is { ListId: not null }) && options.Members.All(m => m is { MemberId: not null }))
                return options;
        }
        catch (JsonException)
        {
            // Said below.
        }
        throw new ValidationException("VALIDATION_FAILED", "The choices for this import are incomplete.");
    }
}
