using ConversorLibros.Core.Abstractions;
using ConversorLibros.Web.Services.Library;

namespace ConversorLibros.Web.Services.Formats;

/// <summary>
/// Exports library EPUBs to PDF in the book's cache folder. Exports are named after the EPUB's hash, so changing
/// the EPUB invalidates them.
/// </summary>
public sealed class PdfExportService(
    ILibraryContext context,
    IEbookConverterProvider converters,
    FormatJobManager jobs)
{
    public const string JobKind = "pdf-export";

    public bool CanExport(BookRecord book) =>
        book.HasEpub
        && File.Exists(book.EpubPath)
        && LibraryScanner.IsInside(
            Path.Combine(context.OutputRoot, LibraryContext.CacheFolderName),
            GetFormatsDir(book));

    /// <summary>Queues the export of a book that <see cref="CanExport"/>, or returns its pending job.</summary>
    /// <returns><c>null</c> when Calibre is not available.</returns>
    public FormatJobDto? Queue(BookRecord book)
    {
        if (converters.TryCreate() is not { } converter)
        {
            return null;
        }

        jobs.TryEnqueue(
            new FormatJobRequest(
                JobKind,
                Path.GetFileName(book.EpubPath!),
                $"{JobKind}:{book.Id}",
                ct => ExportAsync(converter, book, ct),
                BookId: book.Id),
            out var job);
        return job;
    }

    /// <returns>The export of the current EPUB, or <c>null</c> when there is none.</returns>
    public async Task<string?> FindAsync(BookRecord book, CancellationToken ct = default)
    {
        if (!CanExport(book) || !Directory.Exists(GetFormatsDir(book)))
        {
            return null;
        }

        var path = await GetExportPathAsync(book, ct).ConfigureAwait(false);
        return File.Exists(path) ? path : null;
    }

    private async Task<FormatJobOutcome> ExportAsync(IEbookConverter converter, BookRecord book, CancellationToken ct)
    {
        if (!File.Exists(book.EpubPath))
        {
            throw new FormatJobException("El EPUB del libro ya no existe.");
        }

        var path = await GetExportPathAsync(book, ct).ConfigureAwait(false);
        if (!File.Exists(path))
        {
            await converter.ConvertAsync(EbookConversionDirection.EpubToPdf, book.EpubPath, path, ct).ConfigureAwait(false);
            DeleteStaleExports(path);
        }

        return new FormatJobOutcome(book.Id, book.Title);
    }

    private string GetFormatsDir(BookRecord book) => Path.Combine(context.GetBookCacheDir(book.Id), "formats");

    /// <summary>Hashes the file on disk: the hash in the catalog is outdated until the next library scan.</summary>
    private async Task<string> GetExportPathAsync(BookRecord book, CancellationToken ct) =>
        Path.Combine(
            GetFormatsDir(book),
            await LibraryFolderScanner.ComputeSha256Async(book.EpubPath!, ct).ConfigureAwait(false) + ".pdf");

    private static void DeleteStaleExports(string currentPath)
    {
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(currentPath)!, "*.pdf"))
        {
            if (string.Equals(file, currentPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Probably being downloaded; the next export removes it.
            }
        }
    }
}
