using System.Text.RegularExpressions;
using ConversorLibros.Core.Abstractions;
using ConversorLibros.Core.Models;
using ConversorLibros.Core.Services;
using ConversorLibros.Web.Services.Library;

namespace ConversorLibros.Web.Services.Formats;

/// <summary>
/// Converts uploaded PDFs to EPUB in a staging folder and hands only validated results to the library import.
/// </summary>
public sealed partial class PdfImportService(
    IEbookConverterProvider converters,
    FormatJobManager jobs,
    BookImportService importer,
    SqliteLibraryRepository repository)
{
    public const string JobKind = "pdf-import";

    /// <summary>Calibre reports success for image-only PDFs; their EPUB has almost no text.</summary>
    private const int MinTextCharacters = 200;

    public static bool IsPdf(string? fileName) =>
        string.Equals(Path.GetExtension(fileName), ".pdf", StringComparison.OrdinalIgnoreCase);

    public async Task<ImportBookResultDto> QueueAsync(string fileName, Stream content, CancellationToken ct = default)
    {
        var displayName = Path.GetFileName(fileName);
        if (converters.TryCreate() is not { } converter)
        {
            return new ImportBookResultDto(displayName, "error", null, null, JsonSettingsStore.CalibreNotFoundMessage);
        }

        // Calibre titles untitled PDFs after their file name, so staging keeps the original one.
        var staging = Path.Combine(Path.GetTempPath(), "ConversorLibros", "format-staging", Guid.NewGuid().ToString("N"));
        var stem = AudiobookFileNames.SanitizeComponent(Path.GetFileNameWithoutExtension(displayName), "libro");
        var pdfPath = Path.Combine(staging, stem + ".pdf");
        var epubPath = Path.Combine(staging, stem + ".epub");
        var queued = false;

        try
        {
            Directory.CreateDirectory(staging);
            var sha256 = await BookImportService.CopyAndHashAsync(content, pdfPath, ct).ConfigureAwait(false);

            if (await repository.FindByOriginSha256Async(sha256, ct).ConfigureAwait(false) is { } existing)
            {
                return new ImportBookResultDto(displayName, "skipped", existing.Id, existing.Title, "duplicate");
            }

            queued = jobs.TryEnqueue(
                new FormatJobRequest(
                    JobKind,
                    displayName,
                    $"{JobKind}:{sha256}",
                    token => ConvertAsync(converter, pdfPath, epubPath, displayName, sha256, token),
                    Cleanup: () => TryDeleteDirectory(staging)),
                out var job);

            return queued
                ? new ImportBookResultDto(displayName, "queued", null, null, null, job.Id)
                : new ImportBookResultDto(displayName, "skipped", null, null, "duplicate", job.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ImportBookResultDto(displayName, "error", null, null, "No se pudo guardar el PDF para convertirlo.");
        }
        finally
        {
            if (!queued)
            {
                TryDeleteDirectory(staging);
            }
        }
    }

    private async Task<FormatJobOutcome> ConvertAsync(
        IEbookConverter converter,
        string pdfPath,
        string epubPath,
        string displayName,
        string pdfSha256,
        CancellationToken ct)
    {
        // An earlier job for the same PDF may have finished between the check on upload and the queueing.
        if (await repository.FindByOriginSha256Async(pdfSha256, ct).ConfigureAwait(false) is { } existing)
        {
            return new FormatJobOutcome(existing.Id, existing.Title);
        }

        await converter.ConvertAsync(EbookConversionDirection.PdfToEpub, pdfPath, epubPath, ct).ConfigureAwait(false);

        Book book;
        try
        {
            book = await new EpubBookSource().LoadAsync(epubPath, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new FormatJobException("El EPUB generado a partir del PDF no es válido.", ex);
        }

        if (book.Chapters.Sum(c => c.RawText.Count(ch => !char.IsWhiteSpace(ch))) < MinTextCharacters)
        {
            throw new FormatJobException(
                "El PDF no contiene texto: parece escaneado. Pásalo antes por un programa de OCR.");
        }

        ct.ThrowIfCancellationRequested();

        // From here on the job is not cancellable: stopping between moving the file and saving the record
        // would leave an EPUB in the user's folder for a job reported as cancelled.
        var imported = await importer.AddConvertedAsync(epubPath, displayName, pdfSha256, CancellationToken.None)
            .ConfigureAwait(false);

        return new FormatJobOutcome(
            imported.BookId,
            imported.Title,
            book.Chapters.Any(HasDetectedTitle)
                ? null
                : "No se detectaron capítulos en el PDF. Revisa el libro antes de convertirlo a audio.");
    }

    /// <summary>
    /// The title must also be in the text: <see cref="EpubBookSource"/> names untitled chapters "Capítulo N",
    /// which would otherwise look like a detected heading.
    /// </summary>
    private static bool HasDetectedTitle(Chapter chapter)
    {
        var title = WhitespaceRegex().Replace(chapter.Title, " ").Trim();
        return ChapterTitleRegex().IsMatch(title)
            && chapter.RawText.Contains(title, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: it is a temporary folder.
        }
    }

    [GeneratedRegex(CalibreEbookConverter.ChapterTitlePattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChapterTitleRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
