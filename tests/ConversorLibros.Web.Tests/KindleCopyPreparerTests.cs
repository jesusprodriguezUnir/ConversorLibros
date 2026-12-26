using System.IO.Compression;
using ConversorLibros.Core.Services;
using ConversorLibros.Web.Services.Kindle;
using ConversorLibros.Web.Services.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class KindleCopyPreparerTests : IDisposable
{
    private readonly string _tempRoot = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private readonly BookRecord _book;

    public KindleCopyPreparerTests()
    {
        _book = new BookRecord
        {
            Id = "b1",
            Title = "-Título \"editado\"",
            Author = "Ana Núñez",
            Language = "es",
            HasEpub = true,
            EpubPath = Path.Combine(_tempRoot, "libro añejo.epub"),
        };
        File.WriteAllText(_book.EpubPath!, "original");
    }

    public void Dispose() => Directory.Delete(_tempRoot, recursive: true);

    [Fact]
    public void BuildArguments_SkipsMissingMetadata()
    {
        Assert.Equal(
            ["x.epub", "--title=-T", "--authors=A", "--language=es"],
            CalibreMetadataWriter.BuildArguments("x.epub", "-T", "A", "es"));
        Assert.Equal(["x.epub", "--title=T"], CalibreMetadataWriter.BuildArguments("x.epub", "T", null, " "));
    }

    [Fact]
    public async Task ToolSucceeds_ReturnsACopyThatIsDeletedAfterwards()
    {
        string path;
        using (var copy = await PrepareAsync("echo edited>>\"%~1\""))
        {
            path = copy.Path;
            Assert.NotEqual(_book.EpubPath, path);
            Assert.Contains("edited", await File.ReadAllTextAsync(path));
        }

        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.Equal("original", await File.ReadAllTextAsync(_book.EpubPath!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("echo broken>\"%~1\"\r\nexit /b 1")]
    public async Task WithoutCalibreOrWhenItFails_ReturnsTheOriginal(string? script)
    {
        using (var copy = await PrepareAsync(script))
        {
            Assert.Equal(_book.EpubPath, copy.Path);
        }

        Assert.Equal("original", await File.ReadAllTextAsync(_book.EpubPath!));
    }

    /// <summary>Uses the real Calibre when installed, because only it proves that the options are the right ones.</summary>
    [Fact]
    public async Task RealCalibre_WritesTheCatalogMetadata()
    {
        if (CalibreLocator.Locate() is not { } tools)
        {
            return;
        }

        CreateEpub(_book.EpubPath!);
        var before = await File.ReadAllBytesAsync(_book.EpubPath!);
        var preparer = new KindleCopyPreparer(() => tools.EbookMetaPath, NullLogger<KindleCopyPreparer>.Instance);

        using var copy = await preparer.PrepareAsync(_book);

        var edited = await new EpubBookSource().LoadAsync(copy.Path);
        Assert.Equal((_book.Title, _book.Author, "es"), (edited.Title, edited.Author, edited.Language));
        Assert.Equal(before, await File.ReadAllBytesAsync(_book.EpubPath!));
    }

    private Task<KindleCopy> PrepareAsync(string? script)
    {
        string? tool = null;
        if (script is not null)
        {
            tool = Path.Combine(_tempRoot, "fake-meta.cmd");
            File.WriteAllText(tool, "@echo off\r\n" + script + "\r\n");
        }

        // cmd cannot receive the quotes of the default title.
        return new KindleCopyPreparer(() => tool, NullLogger<KindleCopyPreparer>.Instance)
            .PrepareAsync(_book with { Title = "Titulo" });
    }

    private static void CreateEpub(string path)
    {
        File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Write("mimetype", "application/epub+zip");
        Write("META-INF/container.xml", """
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        Write("content.opf", """
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="uid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="uid">urn:uuid:7f6f3c0e-52a4-4b53-9f0e-2d1c1a1f0a01</dc:identifier>
                <dc:title>Old title</dc:title><dc:language>en</dc:language>
                <meta property="dcterms:modified">2026-01-01T00:00:00Z</meta>
              </metadata>
              <manifest><item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/></manifest>
              <spine><itemref idref="nav"/></spine>
            </package>
            """);
        Write("nav.xhtml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
              <head><title>Nav</title></head>
              <body><nav epub:type="toc"><ol><li><a href="nav.xhtml">Uno</a></li></ol></nav></body>
            </html>
            """);

        void Write(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}
