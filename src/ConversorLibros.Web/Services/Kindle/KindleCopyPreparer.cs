using ConversorLibros.Core.Abstractions;
using ConversorLibros.Core.Services;
using ConversorLibros.Web.Services.Library;

namespace ConversorLibros.Web.Services.Kindle;

/// <summary>The file to attach. Disposing it deletes the temporary copy, if there is one.</summary>
public sealed class KindleCopy(string path, string? stagingDir = null) : IDisposable
{
    public string Path { get; } = path;

    public void Dispose()
    {
        try
        {
            if (stagingDir is not null)
            {
                Directory.Delete(stagingDir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left to the system's temporary file cleanup.
        }
    }
}

/// <summary>
/// Puts the catalog metadata in a copy of the EPUB, because catalog edits never reach the file in the library.
/// </summary>
/// <param name="locateEbookMeta">Runs for every book, because the Calibre folder can change meanwhile.</param>
public sealed class KindleCopyPreparer(Func<string?> locateEbookMeta, ILogger<KindleCopyPreparer> logger)
{
    /// <returns>The edited copy, or the original file when Calibre is missing or fails.</returns>
    public async Task<KindleCopy> PrepareAsync(BookRecord book, CancellationToken ct = default)
    {
        var original = new KindleCopy(book.EpubPath!);
        if (locateEbookMeta() is not { } tool)
        {
            return original;
        }

        var staging = Path.Combine(Path.GetTempPath(), "ConversorLibros", "kindle-staging", Guid.NewGuid().ToString("N"));
        var copy = new KindleCopy(Path.Combine(staging, "book.epub"), staging);
        var prepared = false;
        try
        {
            Directory.CreateDirectory(staging);
            await using (var source = new FileStream(original.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            await using (var target = File.Create(copy.Path))
            {
                await source.CopyToAsync(target, ct).ConfigureAwait(false);
            }

            await CalibreMetadataWriter.WriteAsync(tool, copy.Path, book.Title, book.Author, book.Language, ct).ConfigureAwait(false);
            prepared = true;
            return copy;
        }
        catch (Exception ex) when (ex is EbookConversionException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                ex,
                "Could not prepare book {BookId}; sending the original EPUB. {Diagnostics}",
                book.Id,
                (ex as EbookConversionException)?.Diagnostics);
            return original;
        }
        finally
        {
            if (!prepared)
            {
                copy.Dispose();
            }
        }
    }
}
