using System.Text.Json;
using ConversorLibros.Core.Services;
using ConversorLibros.Web.Endpoints;
using ConversorLibros.Web.Services;
using ConversorLibros.Web.Services.Formats;
using ConversorLibros.Web.Services.Kindle;
using ConversorLibros.Web.Services.Library;

var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) &&
    builder.Configuration["urls"] is null)
{
    builder.WebHost.UseUrls("http://localhost:5180");
}

// EPUB uploads can be several hundred MB (image-heavy books). Uploads are streamed to disk,
// so raising Kestrel's 30 MB and FormOptions' 128 MB defaults does not buffer them in memory.
const long MaxUploadBytes = 1L * 1024 * 1024 * 1024;
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = MaxUploadBytes);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
    options.MultipartBodyLengthLimit = MaxUploadBytes);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

builder.Services.AddSingleton(new PiperModelLocator(
    AppContext.BaseDirectory,
    builder.Environment.ContentRootPath,
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
builder.Services.AddSingleton<JsonSettingsStore>();
builder.Services.AddSingleton<ILibraryContext, LibraryContext>();
builder.Services.AddSingleton<SqliteLibraryRepository>();
builder.Services.AddSingleton<TextOnlyReaderSidecarWriter>();
builder.Services.AddSingleton<LegacyLibraryImporter>();
builder.Services.AddSingleton<LibraryFolderScanner>();
builder.Services.AddSingleton<BookImportService>();
builder.Services.AddSingleton<IEbookConverterProvider, CalibreConverterProvider>();
builder.Services.AddSingleton<FormatJobManager>();
builder.Services.AddSingleton<PdfImportService>();
builder.Services.AddSingleton<PdfExportService>();
builder.Services.AddSingleton<KindleCredentialStore>();
builder.Services.AddSingleton<KindleSettingsStore>();
builder.Services.AddSingleton<IKindleMailSender, MailKitKindleMailSender>();
builder.Services.AddSingleton<KindleDeliveryRepository>();
builder.Services.AddSingleton(sp => new KindleCopyPreparer(
    () => CalibreLocator.Locate(sp.GetRequiredService<JsonSettingsStore>().Get().CalibreOverride)?.EbookMetaPath,
    sp.GetRequiredService<ILogger<KindleCopyPreparer>>()));
builder.Services.AddSingleton<KindleDeliveryService>();
builder.Services.AddSingleton<UploadedBookStore>();
builder.Services.AddSingleton<LibraryBookResolver>();
builder.Services.AddSingleton<ReaderStore>();
builder.Services.AddSingleton<IConversionRunner, CoreConversionRunner>();
builder.Services.AddSingleton<ConversionJobManager>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapSettingsEndpoints();
app.MapFileSystemEndpoints();
app.MapLibraryEndpoints();
app.MapReaderEndpoints();
app.MapBookEndpoints();
app.MapConversionEndpoints();
app.MapFormatEndpoints();
app.MapKindleEndpoints();

app.MapFallback(async context =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var indexPath = Path.Combine(app.Environment.WebRootPath ?? string.Empty, "index.html");
    if (File.Exists(indexPath))
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(indexPath);
        return;
    }

    context.Response.StatusCode = StatusCodes.Status404NotFound;
    await context.Response.WriteAsync("Frontend not built yet. Run 'npm run build' in ClientApp.");
});

app.Run();

public partial class Program;
