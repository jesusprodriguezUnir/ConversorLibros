using ConversorLibros.Core.Abstractions;
using ConversorLibros.Core.Services;

namespace ConversorLibros.Web.Services.Formats;

/// <summary>Creates converters on demand, because the Calibre folder can change while the application runs.</summary>
public interface IEbookConverterProvider
{
    /// <returns><c>null</c> when Calibre is not available.</returns>
    IEbookConverter? TryCreate();
}

public sealed class CalibreConverterProvider(JsonSettingsStore settings) : IEbookConverterProvider
{
    public IEbookConverter? TryCreate() =>
        CalibreLocator.Locate(settings.Get().CalibreOverride) is { } tools
            ? new CalibreEbookConverter(tools.EbookConvertPath)
            : null;
}
