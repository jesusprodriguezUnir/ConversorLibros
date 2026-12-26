using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services.Kindle;
using Xunit;

namespace ConversorLibros.Web.Tests;

/// <summary>Runs the real MailKit sender against a scripted SMTP server on the loopback interface.</summary>
public sealed class MailKitKindleMailSenderTests : IDisposable
{
    private readonly string _epubPath = Path.GetTempFileName();

    public MailKitKindleMailSenderTests() => File.WriteAllBytes(_epubPath, RandomNumberGenerator.GetBytes(3000));

    public void Dispose() => File.Delete(_epubPath);

    [Fact]
    public async Task ServerWithoutTls_FailsBeforeSendingCredentials()
    {
        await using var server = new FakeSmtpServer(implicitTls: false);

        var error = await FailAsync(server, "starttls");

        Assert.Equal(KindleMailFailure.Tls, error.Failure);
        Assert.DoesNotContain(server.Commands, c => c.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task UntrustedCertificate_FailsBeforeSendingCredentials()
    {
        await using var server = new FakeSmtpServer();

        var error = await Assert.ThrowsAsync<KindleMailException>(
            () => new MailKitKindleMailSender().TestConnectionAsync(Account(server, "ssl")));

        Assert.Equal(KindleMailFailure.Tls, error.Failure);
        Assert.Contains("certificado", error.Message);
        Assert.Empty(server.Commands);
    }

    [Fact]
    public async Task TestConnection_AuthenticatesWithoutSendingAMessage()
    {
        await using var server = new FakeSmtpServer();

        await TrustingSender().TestConnectionAsync(Account(server, "ssl"));

        Assert.Contains(server.Commands, c => c.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(server.Commands, c => c.StartsWith("MAIL", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WrongPassword_ReportsCredentials()
    {
        await using var server = new FakeSmtpServer { AuthReply = "535 5.7.8 Bad credentials" };

        Assert.Equal(KindleMailFailure.Credentials, (await FailAsync(server)).Failure);
    }

    [Fact]
    public async Task Send_AttachesTheEpubForTheConfiguredKindle()
    {
        await using var server = new FakeSmtpServer();

        await TrustingSender().SendAsync(Account(server, "ssl"), "La plaza: vacía\r\nBcc: x@example.com", _epubPath);

        Assert.Single(server.Commands, c => c.StartsWith("RCPT TO:<reader@kindle.com>", StringComparison.OrdinalIgnoreCase));
        Assert.Single(server.Commands, c => c.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase));
        using var message = await MimeKit.MimeMessage.LoadAsync(new MemoryStream(Encoding.Latin1.GetBytes(server.Data)));
        Assert.Empty(message.Bcc);
        var attachment = Assert.IsType<MimeKit.MimePart>(Assert.Single(message.Attachments));
        Assert.Equal("application/epub+zip", attachment.ContentType.MimeType);
        Assert.StartsWith("La plaza", attachment.FileName);
        Assert.Contains("vacía", attachment.FileName);
        Assert.EndsWith(".epub", attachment.FileName);
        using var content = new MemoryStream();
        await attachment.Content!.DecodeToAsync(content);
        Assert.Equal(await File.ReadAllBytesAsync(_epubPath), content.ToArray());
    }

    [Fact]
    public async Task EncodedMessageOverTheAnnouncedLimit_IsNotTransmitted()
    {
        // The 3000-byte file fits in 3500 bytes, but its Base64 form does not.
        await using var server = new FakeSmtpServer { SizeLimit = 3500 };

        var error = await FailAsync(server);

        Assert.Equal(KindleMailFailure.TooLarge, error.Failure);
        Assert.Contains("Send to Kindle", error.Message);
        Assert.DoesNotContain(server.Commands, c => c.StartsWith("MAIL", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MessageOverAmazonsLimit_DoesNotEvenConnect()
    {
        await using var server = new FakeSmtpServer();
        await using (var file = File.OpenWrite(_epubPath))
        {
            file.SetLength(40_000_000);
        }

        Assert.Equal(KindleMailFailure.TooLarge, (await FailAsync(server)).Failure);
        Assert.Empty(server.Commands);
    }

    [Theory]
    [InlineData("550 5.4.5 Daily user sending limit exceeded", KindleMailFailure.Quota)]
    [InlineData("554 5.2.0 SubmissionQuotaExceededException", KindleMailFailure.Quota)]
    [InlineData("421 4.7.0 Try again later", KindleMailFailure.Quota)]
    [InlineData("552 5.3.4 Message size exceeds fixed limit", KindleMailFailure.TooLarge)]
    [InlineData("554 5.6.0 Content rejected", KindleMailFailure.Rejected)]
    public async Task ServerRejectsTheMessage_ReportsWhy(string reply, KindleMailFailure expected)
    {
        await using var server = new FakeSmtpServer { DataReply = reply };

        Assert.Equal(expected, (await FailAsync(server)).Failure);
    }

    [Fact]
    public async Task ServerUnreachable_ReportsConnection()
    {
        var server = new FakeSmtpServer();
        await server.DisposeAsync();

        Assert.Equal(KindleMailFailure.Connection, (await FailAsync(server)).Failure);
    }

    [Fact]
    public async Task ConnectionLostAfterTheMessage_ReportsInterrupted()
    {
        await using var server = new FakeSmtpServer { DataReply = null };

        Assert.Equal(KindleMailFailure.Interrupted, (await FailAsync(server)).Failure);
    }

    [Fact]
    public async Task Cancelled_ThrowsOperationCanceled()
    {
        await using var server = new FakeSmtpServer();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TrustingSender().SendAsync(Account(server, "ssl"), "Libro", _epubPath, new CancellationToken(canceled: true)));
    }

    private static MailKitKindleMailSender TrustingSender() => new((_, _, _, _) => true);

    private static KindleAccount Account(FakeSmtpServer server, string security) =>
        new(new KindleSettings("reader@kindle.com", "me@example.com", "127.0.0.1", server.Port, security, "me"), "secret");

    private Task<KindleMailException> FailAsync(FakeSmtpServer server, string security = "ssl") =>
        Assert.ThrowsAsync<KindleMailException>(() => TrustingSender().SendAsync(Account(server, security), "Libro", _epubPath));

    private sealed class FakeSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly bool _implicitTls;
        private readonly Task _loop;

        public FakeSmtpServer(bool implicitTls = true)
        {
            _implicitTls = implicitTls;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _loop = AcceptAsync();
        }

        public int Port { get; }

        public string AuthReply { get; init; } = "235 2.7.0 Accepted";

        /// <summary>Null hangs up instead of replying.</summary>
        public string? DataReply { get; init; } = "250 2.0.0 OK";

        public int SizeLimit { get; init; } = 100_000_000;

        public ConcurrentQueue<string> Commands { get; } = new();

        public string Data { get; private set; } = "";

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            await _loop;
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    try
                    {
                        await ServeAsync(client.GetStream());
                    }
                    catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
                    {
                        // The client hung up, for example after refusing the certificate.
                    }
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                // Listener stopped.
            }
        }

        private async Task ServeAsync(Stream stream)
        {
            if (_implicitTls)
            {
                var tls = new SslStream(stream);
                using var certificate = CreateCertificate();
                await tls.AuthenticateAsServerAsync(certificate);
                stream = tls;
            }

            using var reader = new StreamReader(stream, Encoding.Latin1);
            await using var writer = new StreamWriter(stream, Encoding.Latin1) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 localhost ESMTP");
            while (await reader.ReadLineAsync() is { } command)
            {
                Commands.Enqueue(command);
                switch (command.Split(' ')[0].ToUpperInvariant())
                {
                    case "EHLO":
                        await writer.WriteLineAsync($"250-localhost\r\n250-SIZE {SizeLimit}\r\n250 AUTH PLAIN");
                        break;
                    case "AUTH":
                        await writer.WriteLineAsync(AuthReply);
                        break;
                    case "DATA":
                        await writer.WriteLineAsync("354 Go ahead");
                        var data = new StringBuilder();
                        while (await reader.ReadLineAsync() is { } line && line != ".")
                        {
                            data.Append(line).Append("\r\n");
                        }

                        Data = data.ToString();
                        if (DataReply is null)
                        {
                            return;
                        }

                        await writer.WriteLineAsync(DataReply);
                        break;
                    case "QUIT":
                        await writer.WriteLineAsync("221 Bye");
                        return;
                    default:
                        await writer.WriteLineAsync("250 OK");
                        break;
                }
            }
        }

        private static X509Certificate2 CreateCertificate()
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

            // Windows TLS cannot use the ephemeral key directly.
            return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
        }
    }
}
