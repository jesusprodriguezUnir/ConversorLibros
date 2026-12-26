namespace ConversorLibros.Core.Services;

/// <summary>Paths of the Calibre command-line tools found in one installation folder.</summary>
public sealed record CalibreTools(string Directory, string EbookConvertPath, string EbookMetaPath);

/// <summary>
/// Finds the Calibre command-line tools: configured folder first, then PATH, then the standard installation folders.
/// Environment inputs are parameters so the lookup is testable without touching the real machine.
/// </summary>
public static class CalibreLocator
{
    private const string InstallFolderName = "Calibre2";

    /// <returns>The tools, or <c>null</c> when no folder contains all of them.</returns>
    public static CalibreTools? Locate(
        string? overrideDir = null,
        string? pathVariable = null,
        IReadOnlyList<string>? programFilesDirs = null)
    {
        pathVariable ??= Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        programFilesDirs ??=
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];

        var pathDirs = pathVariable
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(dir => dir.Trim('"'));
        var installDirs = programFilesDirs
            .Where(dir => !string.IsNullOrWhiteSpace(dir))
            .Select(dir => Path.Combine(dir, InstallFolderName));

        return new[] { overrideDir }
            .Concat(pathDirs)
            .Concat(installDirs)
            .Select(TryGetTools)
            .FirstOrDefault(tools => tools is not null);
    }

    private static CalibreTools? TryGetTools(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }

        // File.Exists returns false for malformed paths, so bad PATH entries are simply skipped.
        var convert = Path.Combine(dir, "ebook-convert.exe");
        var meta = Path.Combine(dir, "ebook-meta.exe");
        return File.Exists(convert) && File.Exists(meta) ? new CalibreTools(dir, convert, meta) : null;
    }
}
