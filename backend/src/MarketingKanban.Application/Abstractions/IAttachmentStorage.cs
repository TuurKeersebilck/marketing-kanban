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

    /// <summary>
    /// Never throws: runs after the row is gone, so a failure (a locked file, a read-only volume) is logged and
    /// the file left for the orphan sweep. False when it couldn't be removed; already gone counts as removed.
    /// </summary>
    bool Delete(Guid id);

    /// <summary>Every stored file with its last write time, for the orphan sweep.</summary>
    IEnumerable<(Guid Id, DateTimeOffset WrittenAt)> List();
}
