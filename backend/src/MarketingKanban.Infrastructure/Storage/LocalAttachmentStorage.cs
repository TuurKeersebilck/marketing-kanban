using MarketingKanban.Application.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MarketingKanban.Infrastructure.Storage;

/// <summary>
/// Files in one directory (ATTACHMENTS_PATH; /data/attachments in the container, a named volume), each
/// named by its id in the "N" format. Written to a temporary name first, so a reader never sees half a file.
/// </summary>
public sealed class LocalAttachmentStorage : IAttachmentStorage
{
    private const string PartialSuffix = ".partial";
    private readonly string _root;
    private readonly ILogger _logger;

    public LocalAttachmentStorage(string root, ILogger<LocalAttachmentStorage>? logger = null)
    {
        _logger = logger ?? NullLogger<LocalAttachmentStorage>.Instance;
        _root = Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    public string Root => _root;

    private string PathOf(Guid id) => Path.Combine(_root, id.ToString("N"));

    public async Task SaveAsync(Guid id, Stream content, CancellationToken ct)
    {
        var target = PathOf(id);
        var partial = target + PartialSuffix;
        try
        {
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await content.CopyToAsync(file, ct);
            File.Move(partial, target);
        }
        catch
        {
            try { File.Delete(partial); } catch (IOException) { } // the sweep removes it otherwise
            throw;
        }
    }

    public Stream? OpenRead(Guid id)
    {
        try
        {
            return new FileStream(PathOf(id), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public bool Delete(Guid id)
    {
        try
        {
            File.Delete(PathOf(id));
            File.Delete(PathOf(id) + PartialSuffix);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Attachment file {Id} could not be deleted; the orphan sweep tries again", id);
            return false;
        }
    }

    /// <summary>Leftover ".partial" files (a crash mid-upload) are listed too, by the id in their name.</summary>
    public IEnumerable<(Guid Id, DateTimeOffset WrittenAt)> List()
    {
        foreach (var path in Directory.EnumerateFiles(_root))
        {
            var name = Path.GetFileName(path);
            var partial = name.EndsWith(PartialSuffix, StringComparison.Ordinal);
            if (Guid.TryParseExact(partial ? name[..^PartialSuffix.Length] : name, "N", out var id))
                yield return (id, File.GetLastWriteTimeUtc(path));
        }
    }
}
