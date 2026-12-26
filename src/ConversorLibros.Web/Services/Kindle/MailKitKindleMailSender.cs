using System.Net.Security;
using System.Net.Sockets;
using ConversorLibros.Core.Services;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MimeKit.IO;

namespace ConversorLibros.Web.Services.Kindle;

/// <summary>
/// Sends books over SMTP with MailKit. TLS with a valid certificate is mandatory, and the protocol
/// logger stays disabled because it would record the credentials.
/// </summary>
public sealed class MailKitKindleMailSender : IKindleMailSender
{
    /// <summary>Amazon's documented limit per message, read as decimal megabytes to stay on the safe side.</summary>
    private const long AmazonMaxBytes = 50_000_000;

    private const int TimeoutMilliseconds = 30_000;

    private readonly RemoteCertificateValidationCallback _validateCertificate;

    public MailKitKindleMailSender()
        : this((_, _, _, errors) => errors == SslPolicyErrors.None)
    {
    }

    /// <summary>For tests, which use a self-signed certificate.</summary>
    internal MailKitKindleMailSender(RemoteCertificateValidationCallback validateCertificate) =>
        _validateCertificate = validateCertificate;

    public async Task TestConnectionAsync(KindleAccount account, CancellationToken cancellationToken = default)
    {
        using var client = await ConnectAsync(account, cancellationToken);
        await DisconnectAsync(client);
    }

    public async Task SendAsync(KindleAccount account, string title, string epubPath, CancellationToken cancellationToken = default)
    {
        await using var epub = new FileStream(epubPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        using var message = CreateMessage(account, title, epub);

        using var measured = new MeasuringStream();
        await message.WriteToAsync(measured, cancellationToken);
        EnsureFits(measured.Length, AmazonMaxBytes);

        using var client = await ConnectAsync(account, cancellationToken);
        if (client.Capabilities.Contains(SmtpCapability.Size) && client.MaxSize > 0)
        {
            EnsureFits(measured.Length, client.MaxSize);
        }

        try
        {
            await client.SendAsync(FormatOptions.Default, new SendRequest(message), cancellationToken);
        }
        catch (SmtpCommandException ex)
        {
            throw MapRejection(ex);
        }
        catch (Exception ex) when (IsConnectionError(ex))
        {
            throw new KindleMailException(
                KindleMailFailure.Interrupted,
                "Se perdió la conexión con el servidor de correo durante un envío. Comprueba si el libro ha llegado antes de enviarlo otra vez.",
                ex);
        }

        await DisconnectAsync(client);
    }

    private static MimeMessage CreateMessage(KindleAccount account, string title, Stream epub)
    {
        // Also strips line breaks, so a title cannot add headers.
        var name = AudiobookFileNames.SanitizeComponent(title, "Libro");
        var attachment = new MimePart("application", "epub+zip")
        {
            Content = new MimeContent(epub, ContentEncoding.Unspecified),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentTransferEncoding = ContentEncoding.Base64,
            FileName = name + ".epub",
        };

        var message = new MimeMessage
        {
            Subject = name,
            Body = new Multipart("mixed") { new TextPart("plain") { Text = name }, attachment },
        };
        message.From.Add(new MailboxAddress(null, account.Settings.SenderAddress));
        message.To.Add(new MailboxAddress(null, account.Settings.KindleAddress));
        return message;
    }

    private async Task<SmtpClient> ConnectAsync(KindleAccount account, CancellationToken cancellationToken)
    {
        var client = new SmtpClient
        {
            Timeout = TimeoutMilliseconds,
            ServerCertificateValidationCallback = _validateCertificate,
        };
        try
        {
            await OpenAsync(client, account, cancellationToken);
            await AuthenticateAsync(client, account, cancellationToken);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task OpenAsync(SmtpClient client, KindleAccount account, CancellationToken cancellationToken)
    {
        var security = account.Settings.Security == KindleSettingsStore.Ssl
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;
        try
        {
            await client.ConnectAsync(account.Settings.SmtpHost, account.Settings.SmtpPort, security, cancellationToken);
        }
        catch (NotSupportedException ex)
        {
            throw new KindleMailException(
                KindleMailFailure.Tls,
                "El servidor SMTP no ofrece una conexión cifrada (TLS). No se ha enviado la contraseña.",
                ex);
        }
        catch (SslHandshakeException ex)
        {
            throw new KindleMailException(
                KindleMailFailure.Tls,
                "No se pudo establecer una conexión cifrada: revisa el puerto, el modo de seguridad y el certificado del servidor. No se ha enviado la contraseña.",
                ex);
        }
        catch (Exception ex) when (ex is SmtpCommandException || IsConnectionError(ex))
        {
            throw ConnectionFailure(account, ex);
        }
    }

    private static async Task AuthenticateAsync(SmtpClient client, KindleAccount account, CancellationToken cancellationToken)
    {
        try
        {
            await client.AuthenticateAsync(account.Settings.UserName, account.Password, cancellationToken);
        }
        catch (Exception ex) when (ex is AuthenticationException or SmtpCommandException or NotSupportedException)
        {
            throw CredentialsFailure(ex);
        }
        catch (Exception ex) when (IsConnectionError(ex))
        {
            throw ConnectionFailure(account, ex);
        }
    }

    private static async Task DisconnectAsync(SmtpClient client)
    {
        try
        {
            await client.DisconnectAsync(quit: true, CancellationToken.None);
        }
        catch (Exception ex) when (ex is SmtpCommandException || IsConnectionError(ex))
        {
            // The work is already done: a failed goodbye must not turn a sent book into a failed one.
        }
    }

    private static void EnsureFits(long encodedBytes, long maxBytes)
    {
        if (encodedBytes > maxBytes)
        {
            throw TooLarge(null);
        }
    }

    private static KindleMailException MapRejection(SmtpCommandException ex)
    {
        var text = ex.Message;
        bool Mentions(string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);

        if (ex.StatusCode is SmtpStatusCode.AuthenticationRequired
            or SmtpStatusCode.AuthenticationInvalidCredentials
            or SmtpStatusCode.TemporaryAuthenticationFailure)
        {
            return CredentialsFailure(ex);
        }

        if (Mentions("5.3.4") || (ex.StatusCode == SmtpStatusCode.ExceededStorageAllocation && Mentions("size")))
        {
            return TooLarge(ex);
        }

        // There is no standard reply for a sending quota: providers use different codes and wording.
        if (ex.StatusCode is SmtpStatusCode.ServiceNotAvailable or SmtpStatusCode.InsufficientStorage
            || Mentions("5.4.5") || Mentions("quota") || Mentions("limit exceeded") || Mentions("rate limit") || Mentions("too many"))
        {
            return new KindleMailException(
                KindleMailFailure.Quota,
                "El servidor de correo no acepta más envíos por ahora. Inténtalo más tarde.",
                ex);
        }

        return new KindleMailException(KindleMailFailure.Rejected, $"El servidor de correo rechazó el envío: {text}", ex);
    }

    private static KindleMailException TooLarge(Exception? ex) => new(
        KindleMailFailure.TooLarge,
        "El libro es demasiado grande para enviarlo por correo. Puedes subirlo desde la web Send to Kindle de Amazon.",
        ex);

    private static KindleMailException CredentialsFailure(Exception ex) => new(
        KindleMailFailure.Credentials,
        "El servidor de correo rechazó el usuario o la contraseña. Algunos proveedores, como Gmail, exigen una contraseña de aplicación.",
        ex);

    private static KindleMailException ConnectionFailure(KindleAccount account, Exception ex) => new(
        KindleMailFailure.Connection,
        $"No se pudo conectar con {account.Settings.SmtpHost}:{account.Settings.SmtpPort}, o se perdió la conexión.",
        ex);

    private static bool IsConnectionError(Exception ex) =>
        ex is SocketException or IOException or TimeoutException or SmtpProtocolException or ServiceNotConnectedException;
}
