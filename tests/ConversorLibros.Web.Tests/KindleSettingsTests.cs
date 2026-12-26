using System.Net;
using System.Net.Http.Json;
using System.Text;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services.Kindle;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class KindleSettingsTests : IDisposable
{
    private const string Password = "s3cret-app-password";

    private readonly string _tempRoot = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private readonly FakeSender _sender = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public KindleSettingsTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(new KindleCredentialStore(CredentialPath));
            services.AddSingleton<IKindleMailSender>(_sender);
            services.AddSingleton(sp => new KindleSettingsStore(sp.GetRequiredService<KindleCredentialStore>(), SettingsPath));
        }));
        _client = _factory.CreateClient();
    }

    private string SettingsPath => Path.Combine(_tempRoot, "kindle.json");

    private string CredentialPath => Path.Combine(_tempRoot, "kindle.credential");

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task Get_NothingStored_ReturnsDefaults()
    {
        var settings = await _client.GetFromJsonAsync<KindleSettingsResponse>("/api/kindle/settings");

        Assert.Equal(new KindleSettingsResponse("", "", "", 587, "starttls", "", HasPassword: false, IsConfigured: false), settings);
    }

    [Fact]
    public async Task Put_ValidSettings_RoundTripWithoutThePassword()
    {
        using var put = await PutAsync(Request(kindleAddress: "  reader_1@kindle.com "));
        var body = await put.Content.ReadAsStringAsync();
        var get = await _client.GetStringAsync("/api/kindle/settings");

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.DoesNotContain(Password, body);
        Assert.DoesNotContain(Password, get);
        Assert.Equal(
            new KindleSettingsResponse("reader_1@kindle.com", "me@example.com", "smtp.example.com", 465, "ssl", "me", HasPassword: true, IsConfigured: true),
            await _client.GetFromJsonAsync<KindleSettingsResponse>("/api/kindle/settings"));
    }

    [Fact]
    public async Task Put_Password_IsOnlyStoredEncrypted()
    {
        using var put = await PutAsync(Request());

        foreach (var file in Directory.GetFiles(_tempRoot))
        {
            var bytes = await File.ReadAllBytesAsync(file);
            Assert.DoesNotContain(Password, Encoding.UTF8.GetString(bytes));
            Assert.DoesNotContain(Password, Encoding.Unicode.GetString(bytes));
        }

        Assert.Equal(Password, new KindleCredentialStore(CredentialPath).Read());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Put_WithoutPassword_KeepsTheStoredOne(string? password)
    {
        using var first = await PutAsync(Request());
        using var second = await PutAsync(Request(password: password));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(Password, new KindleCredentialStore(CredentialPath).Read());
    }

    [Theory]
    [InlineData("reader@gmail.com")]
    [InlineData("reader@notkindle.com")]
    [InlineData("reader@kindle.com.evil.com")]
    [InlineData("Reader <reader@kindle.com>")]
    [InlineData("reader@kindle.com,other@example.com")]
    [InlineData("reader@kindle.com\r\nBcc: other@example.com")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Put_InvalidKindleAddress_Returns400AndKeepsTheStoredSettings(string? address)
    {
        using var valid = await PutAsync(Request());
        var before = await File.ReadAllTextAsync(SettingsPath);

        using var response = await PutAsync(Request(kindleAddress: address, password: "another"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Kindle", (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        Assert.Equal(before, await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(Password, new KindleCredentialStore(CredentialPath).Read());
    }

    [Fact]
    public async Task Put_KindleSubdomain_IsAccepted()
    {
        using var response = await PutAsync(Request(kindleAddress: "reader@free.kindle.com"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("not-an-address", "smtp.example.com", 587, "starttls", "me")]
    [InlineData("me@example.com", "", 587, "starttls", "me")]
    [InlineData("me@example.com", "https://smtp.example.com", 587, "starttls", "me")]
    [InlineData("me@example.com", "smtp.example.com", 0, "starttls", "me")]
    [InlineData("me@example.com", "smtp.example.com", 65536, "starttls", "me")]
    [InlineData("me@example.com", "smtp.example.com", 25, "none", "me")]
    [InlineData("me@example.com", "smtp.example.com", 587, "starttls", " ")]
    public async Task Put_InvalidSmtpAccount_Returns400(string sender, string host, int port, string security, string user)
    {
        using var response = await PutAsync(new
        {
            kindleAddress = "reader@kindle.com",
            senderAddress = sender,
            smtpHost = host,
            smtpPort = port,
            security,
            userName = user,
            password = Password,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(File.Exists(SettingsPath));
        Assert.False(File.Exists(CredentialPath));
    }

    [Fact]
    public async Task Test_ValidAccount_ReportsConnected()
    {
        using var put = await PutAsync(Request());

        var result = await TestConnectionAsync();

        Assert.True(result.Connected);
        Assert.Equal(Password, _sender.LastAccount!.Password);
        Assert.Equal("smtp.example.com", _sender.LastAccount.Settings.SmtpHost);
    }

    [Fact]
    public async Task Test_SenderFails_Returns200WithItsMessage()
    {
        using var put = await PutAsync(Request());
        _sender.Error = new KindleMailException(KindleMailFailure.Credentials, "Credenciales incorrectas.");

        Assert.Equal(new KindleTestResponse(false, "Credenciales incorrectas."), await TestConnectionAsync());
    }

    [Fact]
    public async Task Test_NotConfigured_DoesNotConnect()
    {
        var result = await TestConnectionAsync();

        Assert.False(result.Connected);
        Assert.Contains("Ajustes", result.Message);
        Assert.Null(_sender.LastAccount);
    }

    [Fact]
    public async Task Test_CredentialThatCannotBeDecrypted_AsksForThePasswordAgain()
    {
        using var put = await PutAsync(Request());
        await File.WriteAllBytesAsync(CredentialPath, [1, 2, 3, 4]);

        var result = await TestConnectionAsync();

        Assert.False(result.Connected);
        Assert.Contains("contraseña", result.Message);
        Assert.Null(_sender.LastAccount);
    }

    [Fact]
    public void PasswordCarriers_DoNotPrintThePassword()
    {
        var request = new KindleSettingsRequest { Password = Password };
        var account = new KindleAccount(new KindleSettings("a@kindle.com", "b@example.com", "h", 1, "ssl", "u"), Password);

        Assert.DoesNotContain(Password, request.ToString());
        Assert.DoesNotContain(Password, account.ToString());
    }

    private static object Request(string? kindleAddress = "reader@kindle.com", string? password = Password) => new
    {
        kindleAddress,
        senderAddress = "me@example.com",
        smtpHost = "smtp.example.com",
        smtpPort = 465,
        security = "ssl",
        userName = "me",
        password,
    };

    private Task<HttpResponseMessage> PutAsync(object request) => _client.PutAsJsonAsync("/api/kindle/settings", request);

    private async Task<KindleTestResponse> TestConnectionAsync()
    {
        using var response = await _client.PostAsync("/api/kindle/test", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<KindleTestResponse>())!;
    }

    private sealed class FakeSender : IKindleMailSender
    {
        public KindleAccount? LastAccount { get; private set; }

        public KindleMailException? Error { get; set; }

        public Task TestConnectionAsync(KindleAccount account, CancellationToken cancellationToken = default)
        {
            LastAccount = account;
            return Error is null ? Task.CompletedTask : Task.FromException(Error);
        }

        public Task SendAsync(KindleAccount account, string title, string epubPath, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Settings must not send messages.");
    }
}
