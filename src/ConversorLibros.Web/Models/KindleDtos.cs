namespace ConversorLibros.Web.Models;

/// <summary>Non-secret Kindle configuration, stored in <c>kindle.json</c>.</summary>
/// <param name="Security"><c>starttls</c> or <c>ssl</c> (TLS from the start).</param>
public sealed record KindleSettings(
    string KindleAddress,
    string SenderAddress,
    string SmtpHost,
    int SmtpPort,
    string Security,
    string UserName);

/// <summary>A class, not a record, so that its string form never includes the password.</summary>
public sealed class KindleSettingsRequest
{
    public string? KindleAddress { get; init; }

    public string? SenderAddress { get; init; }

    public string? SmtpHost { get; init; }

    public int SmtpPort { get; init; }

    public string? Security { get; init; }

    public string? UserName { get; init; }

    /// <summary>Null or empty keeps the stored password.</summary>
    public string? Password { get; init; }
}

public sealed record KindleSettingsResponse(
    string KindleAddress,
    string SenderAddress,
    string SmtpHost,
    int SmtpPort,
    string Security,
    string UserName,
    bool HasPassword,
    bool IsConfigured);

public sealed record KindleTestResponse(bool Connected, string Message);
