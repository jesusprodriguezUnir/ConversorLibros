using ConversorLibros.Web.Services;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class IntermediateCleanupSettingsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Get_SettingsFileWithoutCleanupKeys_DefaultsBothToTrue()
    {
        Directory.CreateDirectory(_tempRoot);
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        File.WriteAllText(settingsPath, """
            {
              "piperModelDir": "",
              "outputRoot": "C:\\out",
              "ollamaUrl": "http://localhost:11434",
              "ollamaModel": "qwen",
              "ffmpegOverride": "",
              "defaultSpeed": 1.0,
              "defaultFormat": "opus"
            }
            """);

        var settings = new JsonSettingsStore(settingsPath).Get();

        Assert.True(settings.DeleteChapterWavsAfterExport);
        Assert.True(settings.DeleteChunkCacheAfterExport);
    }

    [Fact]
    public void Get_MissingSettingsFile_DefaultsBothToTrue()
    {
        var settings = new JsonSettingsStore(Path.Combine(_tempRoot, "missing.json")).Get();

        Assert.True(settings.DeleteChapterWavsAfterExport);
        Assert.True(settings.DeleteChunkCacheAfterExport);
    }

    [Fact]
    public void Save_FalseValues_RoundTripThroughDisk()
    {
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        var store = new JsonSettingsStore(settingsPath);

        store.Save(new(
            "", "C:\\out", "http://localhost:11434", "m", "",
            DeleteChapterWavsAfterExport: false,
            DeleteChunkCacheAfterExport: false));

        var reloaded = new JsonSettingsStore(settingsPath).Get();
        Assert.False(reloaded.DeleteChapterWavsAfterExport);
        Assert.False(reloaded.DeleteChunkCacheAfterExport);
    }
}
