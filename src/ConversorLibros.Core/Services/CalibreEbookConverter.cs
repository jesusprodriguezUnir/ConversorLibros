using System.ComponentModel;
using System.Diagnostics;
using ConversorLibros.Core.Abstractions;

namespace ConversorLibros.Core.Services;

/// <summary>
/// Converts books with Calibre's <c>ebook-convert</c>. Success is decided by exit code and output file,
/// never by parsing messages, because Calibre localizes them.
/// </summary>
public sealed class CalibreEbookConverter(string ebookConvertPath, TimeSpan? timeout = null) : IEbookConverter
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(15);

    /// <summary>Titles recognized as chapter headings (case-insensitive).</summary>
    public const string ChapterTitlePattern = @"^(cap[ií]tulo|chapter|parte|pr[oó]logo|ep[ií]logo)\b.{0,60}$";

    /// <summary>
    /// The <c>h:</c> prefix is required: Calibre works on namespaced XHTML and an unprefixed expression silently
    /// matches nothing. Limiting the elements avoids matching a heading and its inner markup as two chapters.
    /// </summary>
    public const string ChapterExpression =
        "//*[(self::h:h1 or self::h:h2 or self::h:h3 or self::h:p) and re:test(normalize-space(.), '"
        + ChapterTitlePattern + "', 'i')]";

    private const int MaxDiagnosticsLength = 2000;
    private static readonly TimeSpan ExitGracePeriod = TimeSpan.FromSeconds(10);

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    public static IReadOnlyList<string> BuildArguments(EbookConversionDirection direction, string inputPath, string outputPath) =>
        direction switch
        {
            EbookConversionDirection.PdfToEpub =>
                [inputPath, outputPath, "--enable-heuristics", "--chapter", ChapterExpression],
            EbookConversionDirection.EpubToPdf => [inputPath, outputPath],
            _ => throw new ArgumentOutOfRangeException(nameof(direction)),
        };

    public async Task ConvertAsync(
        EbookConversionDirection direction,
        string inputPath,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Absolute paths also keep a file name starting with '-' from being read as an option.
        inputPath = Path.GetFullPath(inputPath);
        outputPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        // ebook-convert picks the output format from the extension, so ".partial" goes before it.
        var partialPath = Path.ChangeExtension(outputPath, ".partial" + Path.GetExtension(outputPath));

        try
        {
            await RunToolAsync(ebookConvertPath, BuildArguments(direction, inputPath, partialPath), _timeout, cancellationToken)
                .ConfigureAwait(false);

            if (!File.Exists(partialPath) || new FileInfo(partialPath).Length == 0)
            {
                throw new EbookConversionException(
                    EbookConversionFailure.NoOutput,
                    "Calibre terminó sin generar el fichero convertido.");
            }

            File.Move(partialPath, outputPath, overwrite: true);
        }
        finally
        {
            TryDelete(partialPath);
        }
    }

    /// <summary>Runs a Calibre command line tool until it exits, killing its process tree on timeout or cancellation.</summary>
    internal static async Task RunToolAsync(
        string toolPath,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(toolPath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{toolPath}'.");
        }
        catch (Win32Exception ex)
        {
            throw new EbookConversionException(
                EbookConversionFailure.ToolUnavailable,
                $"No se pudo ejecutar Calibre en '{toolPath}'.",
                inner: ex);
        }

        using (process)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);

            // Drain both pipes while the tool runs; reading only after exit deadlocks once a buffer fills.
            var stderrTask = process.StandardError.ReadToEndAsync(limit.Token);
            var stdoutTask = process.StandardOutput.ReadToEndAsync(limit.Token);

            string stderr;
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                stderr = await stderrTask.ConfigureAwait(false);
                await stdoutTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await KillTreeAsync(process).ConfigureAwait(false);
                await ((Task)Task.WhenAll(stderrTask, stdoutTask))
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                cancellationToken.ThrowIfCancellationRequested();
                throw new EbookConversionException(
                    EbookConversionFailure.TimedOut,
                    $"La conversión superó el límite de {timeout.TotalMinutes:0.#} minutos y se ha detenido.");
            }

            if (process.ExitCode != 0)
            {
                throw new EbookConversionException(
                    EbookConversionFailure.Failed,
                    "Calibre no pudo convertir el fichero. Puede estar dañado o protegido con contraseña.",
                    stderr.Length > MaxDiagnosticsLength ? stderr[^MaxDiagnosticsLength..] : stderr);
            }
        }
    }

    private static async Task KillTreeAsync(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            using var grace = new CancellationTokenSource(ExitGracePeriod);
            await process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException or OperationCanceledException)
        {
            // Already exited, or the system refused to stop part of the tree: the conversion still ends here.
        }
    }

    /// <summary>Retries briefly because Windows can hold the file for a moment after its process is killed.</summary>
    private static void TryDelete(string path)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}
