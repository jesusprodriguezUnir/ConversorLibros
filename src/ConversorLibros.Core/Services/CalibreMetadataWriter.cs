namespace ConversorLibros.Core.Services;

/// <summary>Writes book metadata with Calibre's <c>ebook-meta</c>.</summary>
public static class CalibreMetadataWriter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>The <c>--name=value</c> form keeps a value starting with '-' from being read as an option.</summary>
    public static IReadOnlyList<string> BuildArguments(string epubPath, string title, string? author, string? language)
    {
        List<string> arguments = [epubPath, "--title=" + title];
        if (!string.IsNullOrWhiteSpace(author))
        {
            arguments.Add("--authors=" + author);
        }

        if (!string.IsNullOrWhiteSpace(language))
        {
            arguments.Add("--language=" + language);
        }

        return arguments;
    }

    /// <summary>Modifies the file in place, so callers must pass a copy: a failure can leave it damaged.</summary>
    /// <exception cref="Abstractions.EbookConversionException">The tool failed or exceeded its time limit.</exception>
    public static Task WriteAsync(
        string ebookMetaPath,
        string epubPath,
        string title,
        string? author,
        string? language,
        CancellationToken cancellationToken = default) =>
        CalibreEbookConverter.RunToolAsync(
            ebookMetaPath,
            BuildArguments(Path.GetFullPath(epubPath), title, author, language),
            Timeout,
            cancellationToken);
}
