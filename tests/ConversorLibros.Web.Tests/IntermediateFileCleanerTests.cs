using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class IntermediateFileCleanerTests : IDisposable
{
    private const string Title = "Libro";
    private readonly string _outputRoot = Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"));
    private readonly BookOutputLayout _layout;

    public IntermediateFileCleanerTests()
    {
        _layout = BookOutputLayout.For(_outputRoot, Title);
        Directory.CreateDirectory(_layout.CacheDir);
        Directory.CreateDirectory(_layout.TranslationCacheDir);
        Directory.CreateDirectory(Path.Combine(_layout.BookDir, "reader"));

        Write(Path.Combine(_layout.WorkDir, "chapter_001.wav"));
        Write(Path.Combine(_layout.WorkDir, "chapter_002.wav"));
        Write(Path.Combine(_layout.CacheDir, "aaa111.wav"));
        Write(Path.Combine(_layout.CacheDir, "bbb222.wav"));
        Write(Path.Combine(_layout.TranslationCacheDir, "t001.json"));
        Write(Path.Combine(_layout.BookDir, "reader", "chapter_001.json"));
        Write(Path.Combine(_layout.BookDir, "001 - Capitulo uno.opus"));
        Write(Path.Combine(_layout.BookDir, "cover.jpg"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_outputRoot))
        {
            Directory.Delete(_outputRoot, recursive: true);
        }
    }

    [Fact]
    public void CleanAfterExport_BothEnabled_RemovesChapterWavsAndChunkCacheOnly()
    {
        IntermediateFileCleaner.CleanAfterExport(_layout, Settings(wavs: true, cache: true));

        Assert.False(File.Exists(Path.Combine(_layout.WorkDir, "chapter_001.wav")));
        Assert.False(File.Exists(Path.Combine(_layout.WorkDir, "chapter_002.wav")));
        Assert.False(Directory.Exists(_layout.CacheDir));

        Assert.True(File.Exists(Path.Combine(_layout.TranslationCacheDir, "t001.json")));
        Assert.True(File.Exists(Path.Combine(_layout.BookDir, "reader", "chapter_001.json")));
        Assert.True(File.Exists(Path.Combine(_layout.BookDir, "001 - Capitulo uno.opus")));
        Assert.True(File.Exists(Path.Combine(_layout.BookDir, "cover.jpg")));
    }

    [Fact]
    public void CleanAfterExport_BothDisabled_KeepsEverything()
    {
        IntermediateFileCleaner.CleanAfterExport(_layout, Settings(wavs: false, cache: false));

        Assert.True(File.Exists(Path.Combine(_layout.WorkDir, "chapter_001.wav")));
        Assert.True(File.Exists(Path.Combine(_layout.CacheDir, "aaa111.wav")));
        Assert.True(File.Exists(Path.Combine(_layout.TranslationCacheDir, "t001.json")));
    }

    [Fact]
    public void CleanAfterExport_OnlyWavsEnabled_KeepsChunkCache()
    {
        IntermediateFileCleaner.CleanAfterExport(_layout, Settings(wavs: true, cache: false));

        Assert.False(File.Exists(Path.Combine(_layout.WorkDir, "chapter_001.wav")));
        Assert.True(File.Exists(Path.Combine(_layout.CacheDir, "aaa111.wav")));
        Assert.True(Directory.Exists(_layout.WorkDir));
    }

    [Fact]
    public void CleanAfterExport_OnlyCacheEnabled_KeepsChapterWavs()
    {
        IntermediateFileCleaner.CleanAfterExport(_layout, Settings(wavs: false, cache: true));

        Assert.True(File.Exists(Path.Combine(_layout.WorkDir, "chapter_001.wav")));
        Assert.False(Directory.Exists(_layout.CacheDir));
    }

    [Fact]
    public void CleanAfterExport_RemovesWorkFolderWhenEmptyAfterCleanup()
    {
        Directory.Delete(_layout.TranslationCacheDir, recursive: true);

        IntermediateFileCleaner.CleanAfterExport(_layout, Settings(wavs: true, cache: true));

        Assert.False(Directory.Exists(_layout.WorkDir));
        Assert.True(File.Exists(Path.Combine(_layout.BookDir, "cover.jpg")));
    }

    [Fact]
    public void CleanAfterExport_KeepsWorkFolderWhenTranslationCacheRemains()
    {
        IntermediateFileCleaner.CleanAfterExport(_layout, Settings(wavs: true, cache: true));

        Assert.True(Directory.Exists(_layout.WorkDir));
        Assert.True(Directory.Exists(_layout.TranslationCacheDir));
    }

    [Fact]
    public void CleanAfterExport_LockedWav_IsSkippedWithoutThrowing()
    {
        var locked = Path.Combine(_layout.WorkDir, "chapter_001.wav");
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var exception = Record.Exception(() =>
                IntermediateFileCleaner.CleanAfterExport(_layout, Settings(wavs: true, cache: true)));

            Assert.Null(exception);
            Assert.True(File.Exists(locked));
            Assert.False(File.Exists(Path.Combine(_layout.WorkDir, "chapter_002.wav")));
        }
    }

    [Fact]
    public void CleanAfterExport_MissingFolders_DoesNotThrow()
    {
        var empty = BookOutputLayout.For(Path.Combine(_outputRoot, "vacio"), Title);

        var exception = Record.Exception(() => IntermediateFileCleaner.CleanAfterExport(empty, Settings(wavs: true, cache: true)));

        Assert.Null(exception);
    }

    private static WebSettings Settings(bool wavs, bool cache) =>
        new("", "C:\\out", "http://localhost:11434", "m", "",
            DeleteChapterWavsAfterExport: wavs,
            DeleteChunkCacheAfterExport: cache);

    private static void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
    }
}
