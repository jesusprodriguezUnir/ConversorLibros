using System.Net.Mail;
using System.Text.Json;
using ConversorLibros.Web.Models;

namespace ConversorLibros.Web.Services.Kindle;

/// <summary>Validates and persists the Kindle configuration. The password lives in <see cref="KindleCredentialStore"/>.</summary>
public sealed class KindleSettingsStore(KindleCredentialStore credentials, string? settingsPath = null)
{
    public const string StartTls = "starttls";
    public const string Ssl = "ssl";
    public const string NotConfiguredMessage = "El envío al Kindle no está configurado. Complétalo en Ajustes.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly KindleSettings Defaults = new("", "", "", 587, StartTls, "");

    private readonly string _settingsPath = settingsPath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConversorLibros", "kindle.json");

    private readonly object _gate = new();

    public KindleSettingsResponse GetResponse()
    {
        lock (_gate)
        {
            var settings = Load();
            var hasPassword = credentials.HasPassword;
            return new KindleSettingsResponse(
                settings.KindleAddress,
                settings.SenderAddress,
                settings.SmtpHost,
                settings.SmtpPort,
                settings.Security,
                settings.UserName,
                hasPassword,
                hasPassword && Validate(settings) is null);
        }
    }

    /// <returns>A Spanish error message, or null when the configuration was saved.</returns>
    public string? Save(KindleSettingsRequest request)
    {
        var settings = new KindleSettings(
            (request.KindleAddress ?? "").Trim(),
            (request.SenderAddress ?? "").Trim(),
            (request.SmtpHost ?? "").Trim(),
            request.SmtpPort,
            (request.Security ?? "").Trim().ToLowerInvariant(),
            (request.UserName ?? "").Trim());
        if (Validate(settings) is { } error)
        {
            return error;
        }

        lock (_gate)
        {
            if (!string.IsNullOrEmpty(request.Password))
            {
                credentials.Save(request.Password);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var tempPath = _settingsPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tempPath, _settingsPath, overwrite: true);
        }

        return null;
    }

    /// <exception cref="KindleMailException">The Kindle is not configured or the password cannot be read.</exception>
    public KindleAccount GetAccount()
    {
        lock (_gate)
        {
            var settings = Load();
            if (!credentials.HasPassword || Validate(settings) is not null)
            {
                throw new KindleMailException(KindleMailFailure.NotConfigured, NotConfiguredMessage);
            }

            return new KindleAccount(settings, credentials.Read());
        }
    }

    private KindleSettings Load()
    {
        try
        {
            var stored = File.Exists(_settingsPath)
                ? JsonSerializer.Deserialize<KindleSettings>(File.ReadAllText(_settingsPath), JsonOptions)
                : null;

            // Missing keys deserialize as null despite the non-nullable types.
            return stored is null
                ? Defaults
                : new KindleSettings(
                    stored.KindleAddress ?? "",
                    stored.SenderAddress ?? "",
                    stored.SmtpHost ?? "",
                    stored.SmtpPort,
                    stored.Security ?? StartTls,
                    stored.UserName ?? "");
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return Defaults;
        }
    }

    private static string? Validate(KindleSettings settings)
    {
        if (!IsKindleAddress(settings.KindleAddress))
        {
            return "La dirección del Kindle no es válida: debe ser una dirección de kindle.com.";
        }

        if (ParseAddress(settings.SenderAddress) is null)
        {
            return "La dirección del remitente no es válida.";
        }

        if (Uri.CheckHostName(settings.SmtpHost) == UriHostNameType.Unknown)
        {
            return "El servidor SMTP no es válido.";
        }

        if (settings.SmtpPort is < 1 or > 65535)
        {
            return "El puerto SMTP debe estar entre 1 y 65535.";
        }

        if (settings.Security is not (StartTls or Ssl))
        {
            return "El modo de seguridad debe ser STARTTLS o SSL/TLS.";
        }

        return settings.UserName.Length == 0 ? "Escribe el usuario de la cuenta de correo." : null;
    }

    private static bool IsKindleAddress(string value) =>
        ParseAddress(value) is { } address &&
        (address.Host.Equals("kindle.com", StringComparison.OrdinalIgnoreCase) ||
            address.Host.EndsWith(".kindle.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Accepts a bare address only: no display name, list or extra headers.</summary>
    private static MailAddress? ParseAddress(string value) =>
        MailAddress.TryCreate(value, out var address) && address.Address == value ? address : null;
}
