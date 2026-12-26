using System.Net;
using System.Net.Http.Json;
using ConversorLibros.Core.Abstractions;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services;
using ConversorLibros.Web.Services.Formats;
using ConversorLibros.Web.Services.Library;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class PdfExportTests : IDisposable
{
    private const string BookId = "book-1";
    private const string Url = $"/api/library/{BookId}/formats/pdf";

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _outputRoot;
    private readonly string _booksRoot;
    private readonly string _epubPath;

    public PdfExportTests()
    {
        _outputRoot = Directory.CreateDirectory(Path.Combine(_tempRoot, "out")).FullName;
        _booksRoot = Directory.CreateDirectory(Path.Combine(_tempRoot, "books")).FullName;
        _epubPath = Path.Combine(_booksRoot, "original.epub");
        File.WriteAllText(_epubPath, "epub v1");
    }

    private string FormatsDir => Path.Combine(_outputRoot, LibraryContext.CacheFolderName, BookId, "formats");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task Export_IsDownloadedWithTheBookTitle_AndNotRepeated()
    {
        var converter = new FakeConverter();
        await using var factory = await CreateFactoryAsync(converter);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url)).StatusCode);

        var job = await ExportAsync(client);

        Assert.Equal(("completed", "pdf-export", BookId, "La plaza: vacía"), (job.Status, job.Kind, job.BookId, job.Title));
        using var response = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar;
        Assert.StartsWith("La plaza", fileName);
        Assert.EndsWith("vacía.pdf", fileName);
        Assert.Equal("pdf of epub v1", await response.Content.ReadAsStringAsync());
        Assert.Equal([_epubPath], Directory.GetFiles(_booksRoot));
        Assert.Equal("epub v1", await File.ReadAllTextAsync(_epubPath));

        Assert.Equal("completed", (await ExportAsync(client)).Status);
        Assert.Equal(1, converter.Calls);
    }

    [Fact]
    public async Task ChangedEpub_HidesTheStaleExport_AndTheNextOneReplacesIt()
    {
        await using var factory = await CreateFactoryAsync(new FakeConverter());
        using var client = factory.CreateClient();
        await ExportAsync(client);

        // No library scan in between: the catalog still has the previous hash.
        await File.WriteAllTextAsync(_epubPath, "epub v2");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url)).StatusCode);

        await ExportAsync(client);
        Assert.Equal("pdf of epub v2", await client.GetStringAsync(Url));
        Assert.Single(Directory.GetFiles(FormatsDir));
    }

    [Fact]
    public async Task FailedExport_KeepsNoDownload()
    {
        await using var factory = await CreateFactoryAsync(
            new FakeConverter { Error = new EbookConversionException(EbookConversionFailure.Failed, "mensaje de Calibre") });
        using var client = factory.CreateClient();

        var job = await ExportAsync(client);

        Assert.Equal(("error", "mensaje de Calibre"), (job.Status, job.Error));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task PendingExport_IsReused_AndBlocksDeletingTheBook()
    {
        var release = new TaskCompletionSource();
        await using var factory = await CreateFactoryAsync(new FakeConverter { Gate = release.Task });
        using var client = factory.CreateClient();

        var first = await PostAsync(client);
        var second = await PostAsync(client);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/library/{BookId}")).StatusCode);
        release.SetResult();
        Assert.Equal("completed", (await WaitForEndAsync(client, first.Id)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/library/{BookId}")).StatusCode);
        Assert.False(Directory.Exists(FormatsDir));
    }

    [Fact]
    public async Task UnknownBook_OrBookWithoutEpub_Returns404()
    {
        await using var factory = await CreateFactoryAsync(new FakeConverter());
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/library/nope/formats/pdf", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/library/nope/formats/pdf")).StatusCode);

        File.Delete(_epubPath);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task WithoutCalibre_Returns503WithInstallHint()
    {
        await using var factory = await CreateFactoryAsync(null);
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(Url, null);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("winget install calibre.calibre", (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task BookIdOutsideTheCache_IsRejected()
    {
        const string escapingId = @"..\..\books";
        var converter = new FakeConverter();
        await using var factory = await CreateFactoryAsync(converter, escapingId);
        using var client = factory.CreateClient();
        var url = $"/api/library/{Uri.EscapeDataString(escapingId)}/formats/pdf";

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url)).StatusCode);

        Assert.Empty(factory.Services.GetRequiredService<FormatJobManager>().GetJobs());
        Assert.Equal([_epubPath], Directory.GetFileSystemEntries(_booksRoot));
    }

    private static async Task<FormatJobDto> PostAsync(HttpClient client)
    {
        using var response = await client.PostAsync(Url, null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<FormatJobDto>())!;
    }

    private static async Task<FormatJobDto> ExportAsync(HttpClient client) =>
        await WaitForEndAsync(client, (await PostAsync(client)).Id);

    private static async Task<FormatJobDto> WaitForEndAsync(HttpClient client, string jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var job = (await client.GetFromJsonAsync<List<FormatJobDto>>("/api/formats/jobs"))!.Single(j => j.Id == jobId);
            if (job.Status is not ("queued" or "running"))
            {
                return job;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Job still '{job.Status}'.");
            await Task.Delay(20);
        }
    }

    private async Task<WebApplicationFactory<Program>> CreateFactoryAsync(IEbookConverter? converter, string bookId = BookId)
    {
        var store = new JsonSettingsStore(Path.Combine(_tempRoot, "settings.json"));
        store.Save(new WebSettings(
            PiperModelDir: "",
            OutputRoot: _outputRoot,
            OllamaUrl: JsonSettingsStore.DefaultOllamaUrl,
            OllamaModel: JsonSettingsStore.DefaultOllamaModel,
            FfmpegOverride: "",
            BooksRoot: _booksRoot));

        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(store);
            services.AddSingleton<IEbookConverterProvider>(new FakeProvider(converter));
        }));
        await factory.Services.GetRequiredService<SqliteLibraryRepository>().UpsertBookAsync(
            new BookRecord { Id = bookId, Title = "La plaza: vacía", SortTitle = "plaza", HasEpub = true, EpubPath = _epubPath },
            []);
        return factory;
    }

    private sealed class FakeProvider(IEbookConverter? converter) : IEbookConverterProvider
    {
        public IEbookConverter? TryCreate() => converter;
    }

    private sealed class FakeConverter : IEbookConverter
    {
        public int Calls { get; private set; }

        public Task Gate { get; init; } = Task.CompletedTask;

        public Exception? Error { get; init; }

        public async Task ConvertAsync(EbookConversionDirection direction, string inputPath, string outputPath, CancellationToken cancellationToken = default)
        {
            Assert.Equal(EbookConversionDirection.EpubToPdf, direction);
            Calls++;
            await Gate.WaitAsync(cancellationToken);
            if (Error is not null)
            {
                throw Error;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            await File.WriteAllTextAsync(outputPath, "pdf of " + await File.ReadAllTextAsync(inputPath, cancellationToken), cancellationToken);
        }
    }
}
