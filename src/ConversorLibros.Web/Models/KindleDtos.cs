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

/// <summary>Either some books or the whole library. The recipient is always the configured Kindle.</summary>
/// <param name="Resend">Also queues the listed books that were already sent.</param>
/// <param name="DryRun">Only counts the books, so that the user can confirm before anything is queued.</param>
public sealed record KindleDeliveryRequest(
    IReadOnlyList<string>? BookIds = null,
    bool All = false,
    bool Resend = false,
    bool DryRun = false);

/// <param name="NoEpub">Books that are unknown or whose EPUB is missing or unreadable.</param>
public sealed record KindleEnqueueResponse(int Queued, int AlreadySent, int AlreadyQueued, int NoEpub);

/// <param name="Status"><c>queued</c>, <c>sending</c>, <c>sent</c>, <c>failed</c>, <c>too_large</c> or <c>cancelled</c>.</param>
public sealed record KindleDeliveryDto(
    string Id,
    string BookId,
    string Title,
    string Status,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? FinishedAt);

/// <param name="State"><c>idle</c>, <c>sending</c> or <c>paused</c>.</param>
/// <param name="Deliveries">Pending and finished deliveries, oldest first.</param>
public sealed record KindleQueueDto(string State, string? PauseReason, IReadOnlyList<KindleDeliveryDto> Deliveries);
