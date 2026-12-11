namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// Where attachment bytes live (a Docker volume in production). Files are named by the attachment id only:
/// no name from a user ever reaches a path.
/// </summary>
public interface IAttachmentStorage
{
    /// <summary>Writes the whole stream; a partly written file is removed when it fails.</summary>
    Task SaveAsync(Guid id, Stream content, CancellationToken ct);

    /// <summary>Null when the file is missing.</summary>
    Stream? OpenRead(Guid id);

    /// <summary>No error when it is already gone.</summary>
    void Delete(Guid id);

    /// <summary>Every stored file with its last write time, for the orphan sweep.</summary>
    IEnumerable<(Guid Id, DateTimeOffset WrittenAt)> List();
}
