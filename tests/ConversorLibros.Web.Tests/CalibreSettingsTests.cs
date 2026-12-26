using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class CalibreSettingsTests : IDisposable
{
    private readonly string _tempRoot = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_tempRoot, recursive: true);

    [Fact]
    public void Get_SettingsFileWithoutCalibreKey_DefaultsToEmpty()
    {
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        File.WriteAllText(settingsPath, """{ "piperModelDir": "", "outputRoot": "C:\\out" }""");

        Assert.Equal("", new JsonSettingsStore(settingsPath).Get().CalibreOverride);
    }

    [Fact]
    public void Save_CalibreOverride_RoundTripsThroughDiskAndIsUsed()
    {
        var calibreDir = CreateFakeCalibre("manual");
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        new JsonSettingsStore(settingsPath).Save(Settings($"  {calibreDir} "));

        var response = new JsonSettingsStore(settingsPath).GetResponse();

        Assert.Equal(calibreDir, response.Settings.CalibreOverride);
        Assert.True(response.Calibre.Found);
        Assert.Equal(calibreDir, response.Calibre.ResolvedPath);
    }

    [Fact]
    public void GetResponse_DoesNotWriteDetectedPathToSettingsFile()
    {
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        var store = new JsonSettingsStore(settingsPath);
        store.Save(Settings(Path.Combine(_tempRoot, "missing")));
        var before = File.ReadAllText(settingsPath);

        store.GetResponse();

        Assert.Equal(before, File.ReadAllText(settingsPath));
    }

    [Fact]
    public void ResolveCalibre_InvalidOverride_ReportsStandardInstallation()
    {
        var installed = CreateFakeCalibre(Path.Combine("pf", "Calibre2"));

        var status = JsonSettingsStore.ResolveCalibre(
            Path.Combine(_tempRoot, "missing"), "", [Path.Combine(_tempRoot, "pf")]);

        Assert.True(status.Found);
        Assert.Equal(installed, status.ResolvedPath);
        Assert.Contains("manual", status.Message);
    }

    [Fact]
    public void ResolveCalibre_NotInstalled_SuggestsWinget()
    {
        var status = JsonSettingsStore.ResolveCalibre("", "", [_tempRoot]);

        Assert.False(status.Found);
        Assert.Null(status.ResolvedPath);
        Assert.Contains("winget install calibre.calibre", status.Message);
    }

    private WebSettings Settings(string calibreOverride) =>
        new("", Path.Combine(_tempRoot, "out"), "http://localhost:11434", "m", "", CalibreOverride: calibreOverride);

    private string CreateFakeCalibre(string relativeDir)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_tempRoot, relativeDir)).FullName;
        File.WriteAllText(Path.Combine(dir, "ebook-convert.exe"), "");
        File.WriteAllText(Path.Combine(dir, "ebook-meta.exe"), "");
        return dir;
    }
}
