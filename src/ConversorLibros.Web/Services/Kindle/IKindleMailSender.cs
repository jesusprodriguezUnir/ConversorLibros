using ConversorLibros.Web.Models;

namespace ConversorLibros.Web.Services.Kindle;

/// <summary>Sends books by email. Failures are reported as <see cref="KindleMailException"/>.</summary>
public interface IKindleMailSender
{
    /// <summary>Connects and authenticates without sending any message.</summary>
    Task TestConnectionAsync(KindleAccount account, CancellationToken cancellationToken = default);

    /// <summary>Sends one book. Returns once the SMTP server has accepted the message.</summary>
    Task SendAsync(KindleAccount account, string title, string epubPath, CancellationToken cancellationToken = default);
}

/// <summary>A class, not a record, so that its string form never includes the password.</summary>
public sealed class KindleAccount(KindleSettings settings, string password)
{
    public KindleSettings Settings { get; } = settings;

    public string Password { get; } = password;
}

public enum KindleMailFailure
{
    NotConfigured,
    Connection,

    /// <summary>The connection was lost while sending, so the message may have been accepted.</summary>
    Interrupted,
    Tls,
    Credentials,
    Quota,
    TooLarge,
    Rejected,
}

/// <summary>A failure whose message is in Spanish and can be shown to the user.</summary>
public sealed class KindleMailException(KindleMailFailure failure, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public KindleMailFailure Failure { get; } = failure;
}
