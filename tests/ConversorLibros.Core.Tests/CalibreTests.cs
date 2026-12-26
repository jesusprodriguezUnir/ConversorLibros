using System.IO.Compression;
using System.Text;
using ConversorLibros.Core.Abstractions;
using ConversorLibros.Core.Services;
using Xunit;

namespace ConversorLibros.Core.Tests;

public sealed class CalibreTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ConversorLibros.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    [Fact]
    public void Locate_ValidOverride_WinsOverPathAndProgramFiles()
    {
        var overrideDir = CreateFakeCalibre("manual");
        var pathDir = CreateFakeCalibre("on-path");
        var programFiles = Path.Combine(_tempDir, "pf");
        CreateFakeCalibre(Path.Combine("pf", "Calibre2"));

        var tools = CalibreLocator.Locate(overrideDir, pathDir, [programFiles]);

        Assert.NotNull(tools);
        Assert.Equal(overrideDir, tools.Directory);
        Assert.Equal(Path.Combine(overrideDir, "ebook-convert.exe"), tools.EbookConvertPath);
        Assert.Equal(Path.Combine(overrideDir, "ebook-meta.exe"), tools.EbookMetaPath);
    }

    [Fact]
    public void Locate_InvalidOverride_FallsBackToPathBeforeProgramFiles()
    {
        var pathDir = CreateFakeCalibre("on-path");
        CreateFakeCalibre(Path.Combine("pf", "Calibre2"));
        var pathVariable = $"{Path.Combine(_tempDir, "missing")}{Path.PathSeparator}\"{pathDir}\"";

        var tools = CalibreLocator.Locate(_tempDir, pathVariable, [Path.Combine(_tempDir, "pf")]);

        Assert.Equal(pathDir, tools?.Directory);
    }

    [Fact]
    public void Locate_NotOnPath_FindsStandardInstallation()
    {
        var installed = CreateFakeCalibre(Path.Combine("pf", "Calibre2"));

        var tools = CalibreLocator.Locate("", "", [Path.Combine(_tempDir, "empty"), Path.Combine(_tempDir, "pf")]);

        Assert.Equal(installed, tools?.Directory);
    }

    [Fact]
    public void Locate_NothingInstalledOrIncomplete_ReturnsNull()
    {
        var incomplete = Directory.CreateDirectory(Path.Combine(_tempDir, "incomplete")).FullName;
        File.WriteAllText(Path.Combine(incomplete, "ebook-convert.exe"), "");

        Assert.Null(CalibreLocator.Locate(incomplete, "", [_tempDir]));
    }

    [Fact]
    public void BuildArguments_PdfToEpub_DetectsChapters()
    {
        var input = Path.Combine(_tempDir, "Mi añorado libro.pdf");
        var output = Path.Combine(_tempDir, "salida ñ", "Mi añorado libro.epub");

        var arguments = CalibreEbookConverter.BuildArguments(EbookConversionDirection.PdfToEpub, input, output);

        Assert.Equal(
            [input, output, "--enable-heuristics", "--chapter", CalibreEbookConverter.ChapterExpression],
            arguments);
        Assert.Contains("self::h:h1", CalibreEbookConverter.ChapterExpression);
        Assert.Contains(CalibreEbookConverter.ChapterTitlePattern, CalibreEbookConverter.ChapterExpression);
    }

    [Fact]
    public void BuildArguments_EpubToPdf_PassesOnlyThePaths()
    {
        var input = Path.Combine(_tempDir, "Mi añorado libro.epub");
        var output = Path.Combine(_tempDir, "Mi añorado libro.pdf");

        Assert.Equal(
            [input, output],
            CalibreEbookConverter.BuildArguments(EbookConversionDirection.EpubToPdf, input, output));
    }

    [Fact]
    public async Task ConvertAsync_Success_MovesOutputIntoPlace()
    {
        var input = CreateInput();
        var output = Path.Combine(_tempDir, "salida ñ", "libro.epub");
        var converter = new CalibreEbookConverter(CreateFakeTool("copy /y \"%~1\" \"%~2\" >nul"));

        await converter.ConvertAsync(EbookConversionDirection.PdfToEpub, input, output);

        Assert.Equal("contenido", await File.ReadAllTextAsync(output));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(output)!));
        Assert.True(File.Exists(input));
    }

    [Theory]
    [InlineData("echo parcial>\"%~2\"\r\nexit /b 1", EbookConversionFailure.Failed)]
    [InlineData("exit /b 0", EbookConversionFailure.NoOutput)]
    [InlineData("type nul >\"%~2\"", EbookConversionFailure.NoOutput)]
    public async Task ConvertAsync_BadResult_ThrowsAndLeavesNoFiles(string script, EbookConversionFailure expected)
    {
        var output = Path.Combine(_tempDir, "out", "libro.epub");
        var converter = new CalibreEbookConverter(CreateFakeTool(script));

        var ex = await Assert.ThrowsAsync<EbookConversionException>(
            () => converter.ConvertAsync(EbookConversionDirection.PdfToEpub, CreateInput(), output));

        Assert.Equal(expected, ex.Failure);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(output)!));
    }

    [Fact]
    public async Task ConvertAsync_MissingTool_ReportsToolUnavailable()
    {
        var converter = new CalibreEbookConverter(Path.Combine(_tempDir, "missing.exe"));

        var ex = await Assert.ThrowsAsync<EbookConversionException>(
            () => converter.ConvertAsync(EbookConversionDirection.PdfToEpub, CreateInput(), Path.Combine(_tempDir, "out", "x.epub")));

        Assert.Equal(EbookConversionFailure.ToolUnavailable, ex.Failure);
    }

    // The child ping process keeps the partial file open, so it can only be deleted if the whole tree was killed.
    [Fact]
    public async Task ConvertAsync_Timeout_KillsProcessTreeAndRemovesPartial()
    {
        var output = Path.Combine(_tempDir, "out", "libro.epub");
        var converter = new CalibreEbookConverter(
            CreateFakeTool("ping -n 60 127.0.0.1 >\"%~2\""), TimeSpan.FromSeconds(2));

        var ex = await Assert.ThrowsAsync<EbookConversionException>(
            () => converter.ConvertAsync(EbookConversionDirection.PdfToEpub, CreateInput(), output));

        Assert.Equal(EbookConversionFailure.TimedOut, ex.Failure);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(output)!));
    }

    [Fact]
    public async Task ConvertAsync_Cancelled_KillsProcessTreeAndRemovesPartial()
    {
        var output = Path.Combine(_tempDir, "out", "libro.epub");
        var converter = new CalibreEbookConverter(CreateFakeTool("ping -n 60 127.0.0.1 >\"%~2\""));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => converter.ConvertAsync(EbookConversionDirection.PdfToEpub, CreateInput(), output, cts.Token));

        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(output)!));
    }

    /// <summary>Uses the real Calibre when installed: a wrong chapter expression fails silently, so only this catches it.</summary>
    [Fact]
    public async Task ConvertAsync_RealCalibre_RoundTripKeepsChapters()
    {
        var tools = CalibreLocator.Locate();
        if (tools is null)
        {
            return;
        }

        var epub = Path.Combine(_tempDir, "Año nuevo.epub");
        CreateThreeChapterEpub(epub);
        var pdf = Path.Combine(_tempDir, "Año nuevo.pdf");
        var back = Path.Combine(_tempDir, "Año de vuelta.epub");
        var converter = new CalibreEbookConverter(tools.EbookConvertPath);

        await converter.ConvertAsync(EbookConversionDirection.EpubToPdf, epub, pdf);
        await converter.ConvertAsync(EbookConversionDirection.PdfToEpub, pdf, back);

        var book = await new EpubBookSource().LoadAsync(back);
        var titles = book.Chapters.Select(c => c.Title).Where(t => t.StartsWith("Capítulo", StringComparison.Ordinal));
        Assert.Equal(["Capítulo 1", "Capítulo 2", "Capítulo 3"], titles);
    }

    private string CreateInput()
    {
        var path = Path.Combine(_tempDir, "Mi añorado libro.pdf");
        File.WriteAllText(path, "contenido");
        return path;
    }

    private string CreateFakeTool(string script)
    {
        var path = Path.Combine(_tempDir, "fake-convert.cmd");
        File.WriteAllText(path, "@echo off\r\n" + script + "\r\n", Encoding.ASCII);
        return path;
    }

    private string CreateFakeCalibre(string relativeDir)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_tempDir, relativeDir)).FullName;
        File.WriteAllText(Path.Combine(dir, "ebook-convert.exe"), "");
        File.WriteAllText(Path.Combine(dir, "ebook-meta.exe"), "");
        return dir;
    }

    private static void CreateThreeChapterEpub(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Write("mimetype", "application/epub+zip");
        Write("META-INF/container.xml", """
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        int[] chapters = [1, 2, 3];
        Write("content.opf", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="uid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="uid">urn:uuid:7f6f3c0e-52a4-4b53-9f0e-2d1c1a1f0a01</dc:identifier>
                <dc:title>Año nuevo</dc:title><dc:language>es</dc:language>
                <meta property="dcterms:modified">2026-01-01T00:00:00Z</meta>
              </metadata>
              <manifest>
                <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                {string.Concat(chapters.Select(n => $"<item id=\"c{n}\" href=\"c{n}.xhtml\" media-type=\"application/xhtml+xml\"/>"))}
              </manifest>
              <spine>{string.Concat(chapters.Select(n => $"<itemref idref=\"c{n}\"/>"))}</spine>
            </package>
            """);
        Write("nav.xhtml", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
              <head><title>Índice</title></head>
              <body><nav epub:type="toc"><ol>{string.Concat(chapters.Select(n => $"<li><a href=\"c{n}.xhtml\">Capítulo {n}</a></li>"))}</ol></nav></body>
            </html>
            """);
        foreach (var n in chapters)
        {
            var paragraphs = string.Concat(Enumerable.Repeat(
                "<p>El niño cruzó la plaza mientras la lluvia caía sobre los tejados. Nadie más se atrevió a salir aquella tarde de otoño.</p>", 12));
            Write($"c{n}.xhtml", $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <html xmlns="http://www.w3.org/1999/xhtml">
                  <head><title>Capítulo {n}</title></head>
                  <body><h1>Capítulo {n}</h1>{paragraphs}</body>
                </html>
                """);
        }

        void Write(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }
}
