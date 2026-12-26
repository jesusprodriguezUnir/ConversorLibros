using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using ConversorLibros.Core.Abstractions;
using ConversorLibros.Core.Services;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services;
using ConversorLibros.Web.Services.Formats;
using ConversorLibros.Web.Services.Library;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class PdfImportTests : IDisposable
{
    private static readonly string LongText = string.Concat(Enumerable.Repeat("La lluvia caía sobre los tejados de la plaza. ", 20));
    private static readonly byte[] PdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4 fake");

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _outputRoot;
    private readonly string _booksRoot;

    public PdfImportTests()
    {
        _outputRoot = Directory.CreateDirectory(Path.Combine(_tempRoot, "out")).FullName;
        _booksRoot = Directory.CreateDirectory(Path.Combine(_tempRoot, "books")).FullName;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task MixedUpload_ImportsEpub_ConvertsPdf_AndSkipsTheSamePdfLater()
    {
        var converter = new FakeConverter((_, output, _) => { WriteEpub(output, "Novela", "Capítulo 1", LongText); return Task.CompletedTask; });
        await using var factory = CreateFactory(converter);
        using var client = factory.CreateClient();
        var epub = Path.Combine(_tempRoot, "otro.epub");
        WriteEpub(epub, "Otro", "Capítulo 1", LongText);

        var results = await ImportAsync(client, ("otro.epub", await File.ReadAllBytesAsync(epub)), ("Mi novela.PDF", PdfBytes));

        Assert.Equal("imported", results[0].Status);
        Assert.Equal("queued", results[1].Status);
        var job = await WaitForEndAsync(client, results[1].JobId!);
        Assert.Equal("completed", job.Status);
        Assert.Equal("Novela", job.Title);
        Assert.Null(job.Warning);
        Assert.True(File.Exists(Path.Combine(_booksRoot, "Mi novela.epub")));
        Assert.False(Directory.Exists(Path.GetDirectoryName(converter.LastInput)));

        var book = await factory.Services.GetRequiredService<SqliteLibraryRepository>().GetByIdAsync(job.BookId!);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(PdfBytes)), book!.OriginSha256);

        var again = Assert.Single(await ImportAsync(client, ("renombrado.pdf", PdfBytes)));
        Assert.Equal(("skipped", "duplicate", job.BookId), (again.Status, again.Reason, again.BookId));
        Assert.Equal(1, converter.Calls);
    }

    [Fact]
    public async Task WithoutCalibre_ImportsEpub_AndReportsInstallHintForPdf()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();
        var epub = Path.Combine(_tempRoot, "otro.epub");
        WriteEpub(epub, "Otro", "Capítulo 1", LongText);

        var results = await ImportAsync(client, ("libro.pdf", PdfBytes), ("otro.epub", await File.ReadAllBytesAsync(epub)));

        Assert.Equal("error", results[0].Status);
        Assert.Contains("winget install calibre.calibre", results[0].Reason);
        Assert.Equal("imported", results[1].Status);
    }

    [Theory]
    [InlineData("scanned", "OCR")]
    [InlineData("failed", "mensaje de Calibre")]
    [InlineData("invalid", "no es válido")]
    public async Task FailedConversion_EndsAsError_AndLeavesNothingBehind(string mode, string expectedError)
    {
        var converter = new FakeConverter((_, output, _) =>
        {
            switch (mode)
            {
                case "scanned": WriteEpub(output, "Escaneado", "Capítulo 1", "Texto suelto que no llega al mínimo exigido."); break;
                case "invalid": File.WriteAllText(output, "not an epub"); break;
                default: throw new EbookConversionException(EbookConversionFailure.Failed, "mensaje de Calibre");
            }

            return Task.CompletedTask;
        });
        await using var factory = CreateFactory(converter);
        using var client = factory.CreateClient();

        var queued = Assert.Single(await ImportAsync(client, ("libro.pdf", PdfBytes)));
        var job = await WaitForEndAsync(client, queued.JobId!);

        Assert.Equal("error", job.Status);
        Assert.Contains(expectedError, job.Error);
        AssertNothingImported(converter);
    }

    [Fact]
    public async Task RunningPdf_BlocksRepeatsAndOutputRootChange_UntilCancelled()
    {
        var converter = new FakeConverter((_, _, ct) => Task.Delay(Timeout.Infinite, ct));
        await using var factory = CreateFactory(converter);
        using var client = factory.CreateClient();
        var queued = Assert.Single(await ImportAsync(client, ("libro.pdf", PdfBytes)));

        var repeated = Assert.Single(await ImportAsync(client, ("copia.pdf", PdfBytes)));
        Assert.Equal(("skipped", "duplicate", queued.JobId), (repeated.Status, repeated.Reason, repeated.JobId));

        var settings = factory.Services.GetRequiredService<JsonSettingsStore>().Get();
        var change = await client.PutAsJsonAsync("/api/settings", settings with { OutputRoot = Path.Combine(_tempRoot, "otra") });
        Assert.Equal(HttpStatusCode.Conflict, change.StatusCode);

        var cancel = await client.PostAsync($"/api/formats/jobs/{queued.JobId}/cancel", null);
        Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);
        Assert.Equal("cancelled", (await WaitForEndAsync(client, queued.JobId!)).Status);
        AssertNothingImported(converter);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/formats/jobs/nope/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task NoChapterHeadings_CompletesWithWarning()
    {
        // Without a heading EpubBookSource names the chapter "Capítulo 1", which must not count as detected.
        var converter = new FakeConverter((_, output, _) => { WriteEpub(output, "Ensayo", null, LongText); return Task.CompletedTask; });
        await using var factory = CreateFactory(converter);
        using var client = factory.CreateClient();

        var queued = Assert.Single(await ImportAsync(client, ("ensayo.pdf", PdfBytes)));
        var job = await WaitForEndAsync(client, queued.JobId!);

        Assert.Equal("completed", job.Status);
        Assert.Contains("capítulos", job.Warning);
    }

    [Fact]
    public async Task DeleteBook_WithPendingFormatJob_Returns409()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();
        await factory.Services.GetRequiredService<SqliteLibraryRepository>()
            .UpsertBookAsync(new BookRecord { Id = "book-1", Title = "Libro", SortTitle = "Libro" }, []);
        var jobs = factory.Services.GetRequiredService<FormatJobManager>();
        jobs.TryEnqueue(
            new FormatJobRequest("test", "Libro", "key", async ct => { await Task.Delay(Timeout.Infinite, ct); return new FormatJobOutcome(null, null); }, BookId: "book-1"),
            out var job);

        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync("/api/library/book-1")).StatusCode);

        jobs.Cancel(job.Id);
        await WaitForEndAsync(client, job.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/library/book-1")).StatusCode);
    }

    [Fact]
    public async Task Events_StreamJobChanges()
    {
        var release = new TaskCompletionSource();
        var converter = new FakeConverter(async (_, output, _) => { await release.Task; WriteEpub(output, "Novela", "Capítulo 1", LongText); });
        await using var factory = CreateFactory(converter);
        using var client = factory.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var stream = await client.GetStreamAsync("/api/formats/events", timeout.Token);
        using var reader = new StreamReader(stream);

        await ImportAsync(client, ("libro.pdf", PdfBytes));
        release.SetResult();

        string? line;
        do
        {
            line = await reader.ReadLineAsync(timeout.Token);
            Assert.NotNull(line);
        }
        while (!line.Contains("\"status\":\"completed\""));
    }

    /// <summary>Runs the installed Calibre; does nothing on machines without it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RealCalibre_UntitledPdf_UsesFileNameAndChapters_AndRejectsPagesWithoutText(bool hasText)
    {
        if (CalibreLocator.Locate() is not { } tools)
        {
            return;
        }

        await using var factory = CreateFactory(new CalibreEbookConverter(tools.EbookConvertPath));
        using var client = factory.CreateClient();
        var queued = Assert.Single(await ImportAsync(client, ("La plaza vacía.pdf", BuildPdf(hasText))));
        var job = await WaitForEndAsync(client, queued.JobId!);

        if (!hasText)
        {
            Assert.Equal("error", job.Status);
            Assert.Contains("OCR", job.Error);
            Assert.Empty(Directory.GetFiles(_booksRoot));
            return;
        }

        Assert.Null(job.Error);
        Assert.Equal(("completed", "La plaza vacía", null),(job.Status, job.Title, job.Warning));
        var book = await new EpubBookSource().LoadAsync(Path.Combine(_booksRoot, "La plaza vacía.epub"));
        Assert.Equal(["Capitulo 1", "Capitulo 2"], book.Chapters.Select(c => c.Title));
    }

    private void AssertNothingImported(FakeConverter converter)
    {
        Assert.Empty(Directory.GetFiles(_booksRoot));
        Assert.False(Directory.Exists(Path.GetDirectoryName(converter.LastInput)));
    }

    private static async Task<IReadOnlyList<ImportBookResultDto>> ImportAsync(HttpClient client, params (string Name, byte[] Content)[] files)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (name, content) in files)
        {
            form.Add(new ByteArrayContent(content), "files", name);
        }

        using var response = await client.PostAsync("/api/library/import", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ImportBooksResponse>())!.Results;
    }

    private static async Task<FormatJobDto> WaitForEndAsync(HttpClient client, string jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            var job = (await client.GetFromJsonAsync<List<FormatJobDto>>("/api/formats/jobs"))!.Single(j => j.Id == jobId);
            if (job.Status is not ("queued" or "running"))
            {
                return job;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Job still '{job.Status}'.");
            await Task.Delay(50);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(IEbookConverter? converter)
    {
        var store = new JsonSettingsStore(Path.Combine(_tempRoot, "settings.json"));
        store.Save(new WebSettings(
            PiperModelDir: "",
            OutputRoot: _outputRoot,
            OllamaUrl: JsonSettingsStore.DefaultOllamaUrl,
            OllamaModel: JsonSettingsStore.DefaultOllamaModel,
            FfmpegOverride: "",
            BooksRoot: _booksRoot));

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(store);
            services.AddSingleton<IEbookConverterProvider>(new FakeProvider(converter));
        }));
    }

    private static void WriteEpub(string path, string title, string? heading, string body)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Write("mimetype", "application/epub+zip");
        Write("META-INF/container.xml", """
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        Write("content.opf", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="uid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="uid">urn:uuid:{Guid.NewGuid()}</dc:identifier>
                <dc:title>{title}</dc:title><dc:language>es</dc:language>
              </metadata>
              <manifest>
                <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                <item id="c1" href="c1.xhtml" media-type="application/xhtml+xml"/>
              </manifest>
              <spine><itemref idref="c1"/></spine>
            </package>
            """);
        Write("nav.xhtml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
              <body><nav epub:type="toc"><ol></ol></nav></body>
            </html>
            """);
        Write("c1.xhtml", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml">
              <head><title>x</title></head>
              <body>{(heading is null ? "" : $"<h1>{heading}</h1>")}<p>{body}</p></body>
            </html>
            """);

        void Write(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }

    /// <summary>
    /// PDF without a title in its metadata; without text it behaves like a scanned one. It has six pages because
    /// Calibre 7.22 crashes detecting headers in some PDFs of two or three pages, chapters span three pages
    /// because a title on top of every page is removed as a header, and their last page is short because Calibre
    /// joins the text of full pages.
    /// </summary>
    private static byte[] BuildPdf(bool hasText)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R 6 0 R 8 0 R 10 0 R 12 0 R 14 0 R] /Count 6 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        for (var page = 1; page <= 6; page++)
        {
            var lines = string.Concat(Enumerable.Range(1, page % 3 == 0 ? 6 : 20).Select(n => $"({page}-{n} La lluvia golpeaba los tejados de la plaza mientras nadie salia.) Tj T*\n"));
            var heading = page % 3 == 1 ? $"BT /F1 20 Tf 72 740 Td (Capitulo {page / 3 + 1}) Tj ET\n" : "";
            var content = hasText
                ? $"{heading}BT /F1 11 Tf 14 TL 72 700 Td\n{lines}ET"
                : "0.5 g 72 72 400 600 re f";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {objects.Count + 2} 0 R >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }

        var pdf = new StringBuilder("%PDF-1.4\n");
        var xref = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        for (var i = 0; i < objects.Count; i++)
        {
            xref.Append($"{pdf.Length:D10} 00000 n \n");
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var start = pdf.Length;
        pdf.Append(xref).Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private sealed class FakeProvider(IEbookConverter? converter) : IEbookConverterProvider
    {
        public IEbookConverter? TryCreate() => converter;
    }

    private sealed class FakeConverter(Func<string, string, CancellationToken, Task> convert) : IEbookConverter
    {
        public int Calls { get; private set; }

        public string? LastInput { get; private set; }

        public Task ConvertAsync(EbookConversionDirection direction, string inputPath, string outputPath, CancellationToken cancellationToken = default)
        {
            Assert.Equal(EbookConversionDirection.PdfToEpub, direction);
            Calls++;
            LastInput = inputPath;
            return convert(inputPath, outputPath, cancellationToken);
        }
    }
}
