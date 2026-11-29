using ConversorLibros.Web.Models;

namespace ConversorLibros.Web.Services;

/// <summary>
/// Best-effort removal of pipeline intermediates after a successful audiobook export. Only chapter WAVs
/// (<c>work/chapter_*.wav</c>) and the chunk synthesis cache (<c>work/cache</c>) are candidates; the final audio,
/// cover, <c>reader/</c> sidecars and the translation cache are never touched. Failures (e.g. a locked file)
/// leave the intermediate in place and never fail the conversion.
/// </summary>
public static class IntermediateFileCleaner
{
    private const string ChapterWavPattern = "chapter_*.wav";

    /// <remarks>Call only after the export and reader publishing have finished: both must be done with the WAVs.</remarks>
    public static void CleanAfterExport(BookOutputLayout layout, WebSettings settings)
    {
        if (settings.DeleteChapterWavsAfterExport)
        {
            DeleteFiles(layout.WorkDir, ChapterWavPattern);
        }

        if (settings.DeleteChunkCacheAfterExport)
        {
            DeleteDirectory(layout.CacheDir);
        }

        RemoveDirectoryIfEmpty(layout.WorkDir);
    }

    private static void DeleteFiles(string directory, string pattern) =>
        TryIgnore(() =>
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(directory, pattern))
            {
                TryIgnore(() => File.Delete(file));
            }
        });

    private static void DeleteDirectory(string directory) =>
        TryIgnore(() =>
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        });

    private static void RemoveDirectoryIfEmpty(string directory) =>
        TryIgnore(() =>
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        });

    private static void TryIgnore(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort by design: the intermediate stays on disk and the conversion result is unaffected.
        }
    }
}
