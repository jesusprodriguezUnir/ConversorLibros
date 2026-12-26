namespace ConversorLibros.Core.Abstractions;

public enum EbookConversionDirection
{
    PdfToEpub,
    EpubToPdf
}

public enum EbookConversionFailure
{
    /// <summary>The external tool could not be started.</summary>
    ToolUnavailable,

    /// <summary>The tool reported an error.</summary>
    Failed,

    /// <summary>The tool reported success but produced no usable file.</summary>
    NoOutput,

    TimedOut
}

/// <param name="failure">Why the conversion failed.</param>
/// <param name="message">Spanish message that can be shown to the user.</param>
/// <param name="diagnostics">Tail of the tool's own output, for logs only: its language and format are not stable.</param>
public sealed class EbookConversionException(
    EbookConversionFailure failure,
    string message,
    string? diagnostics = null,
    Exception? inner = null) : Exception(message, inner)
{
    public EbookConversionFailure Failure { get; } = failure;

    public string? Diagnostics { get; } = diagnostics;
}

/// <summary>Converts a book file between formats. The input is never modified.</summary>
public interface IEbookConverter
{
    /// <summary>Writes <paramref name="outputPath"/> only when the conversion succeeds, replacing any existing file.</summary>
    /// <exception cref="EbookConversionException">The conversion failed or exceeded its time limit.</exception>
    Task ConvertAsync(
        EbookConversionDirection direction,
        string inputPath,
        string outputPath,
        CancellationToken cancellationToken = default);
}
