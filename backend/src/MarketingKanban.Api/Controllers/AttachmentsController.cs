using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Attachments;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace MarketingKanban.Api.Controllers;

/// <summary>Files on tickets, and the images in descriptions.</summary>
public sealed class AttachmentsController(AttachmentService attachments) : ApiControllerBase
{
    /// <summary>The multipart framing around one file: the limit is the file plus this.</summary>
    private const long Framing = 64 * 1024;

    [HttpGet("api/boards/{boardId:guid}/tickets/{ticketId:guid}/attachments")]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<AttachmentDto>> List(Guid boardId, Guid ticketId, CancellationToken ct) =>
        attachments.ListAsync(boardId, ticketId, ct);

    /// <summary>multipart/form-data: one file field "file", and "inline=true" for an image in the description.</summary>
    [HttpPost("api/boards/{boardId:guid}/tickets/{ticketId:guid}/attachments")]
    [RequiresPermission(Permission.TicketEdit)]
    // Kestrel answers 413 FILE_TOO_LARGE past this (nginx's client_max_body_size is 26m); the service checks
    // the file itself. No smaller form limit: it would fail as an unclear 400 before either.
    [RequestSizeLimit(Attachment.MaxBytes + Framing)]
    [DisableFormValueModelBinding]
    public async Task<ActionResult<AttachmentDto>> Upload(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        // Read here, not by model binding: binding turns Kestrel's 413 into a generic 400 VALIDATION_FAILED.
        if (!Request.HasFormContentType)
            throw new ValidationException("VALIDATION_FAILED", "Send the file as multipart/form-data.");
        var form = await Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file") ?? throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
            new Dictionary<string, string[]> { ["file"] = ["Choose a file."] });
        var inline = string.Equals(form["inline"], "true", StringComparison.OrdinalIgnoreCase);
        await using var stream = file.OpenReadStream();
        var created = await attachments.UploadAsync(boardId, ticketId, stream, file.Length, file.FileName, file.ContentType, inline, ct);
        return Created(created.Url, created);
    }

    /// <summary>
    /// The file, for people on the board (security#Attachments): png, jpeg, gif and webp are shown in the
    /// browser with their type; everything else is a download as application/octet-stream, so HTML or SVG
    /// can never run in our origin. nosniff, and a sandbox CSP in case a browser renders it anyway.
    /// </summary>
    [HttpGet("api/boards/{boardId:guid}/attachments/{attachmentId:guid}")]
    [RequiresPermission(Permission.BoardView)]
    public async Task<IActionResult> Download(Guid boardId, Guid attachmentId, CancellationToken ct)
    {
        var file = await attachments.OpenAsync(boardId, attachmentId, ct);
        var inline = Attachment.InlineImageTypes.Contains(file.ContentType);
        Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
        Response.Headers[HeaderNames.ContentSecurityPolicy] = "sandbox; default-src 'none'";
        // Revalidated every time (access is checked above), but the bytes under an id never change: the ETag
        // makes a repeat a 304 without the body. Someone removed from the board gets 404 at once.
        var etag = $"\"{attachmentId:N}\"";
        Response.Headers[HeaderNames.CacheControl] = "private, no-cache";
        Response.Headers[HeaderNames.ETag] = etag;
        if (Request.Headers.IfNoneMatch.Contains(etag))
        {
            await file.Content.DisposeAsync();
            return StatusCode(StatusCodes.Status304NotModified);
        }
        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        disposition.SetHttpFileName(file.FileName);
        Response.Headers[HeaderNames.ContentDisposition] = disposition.ToString();
        return File(file.Content, inline ? file.ContentType : "application/octet-stream");
    }

    [HttpDelete("api/boards/{boardId:guid}/attachments/{attachmentId:guid}")]
    [RequiresPermission(Permission.TicketEdit)]
    public async Task<IActionResult> Delete(Guid boardId, Guid attachmentId, CancellationToken ct)
    {
        await attachments.DeleteAsync(boardId, attachmentId, ct);
        return NoContent();
    }
}
