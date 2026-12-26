using System.Globalization;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services.Library;
using Microsoft.Data.Sqlite;

namespace ConversorLibros.Web.Services.Kindle;

/// <summary>
/// Persistence of the delivery queue. Synchronous because <see cref="KindleDeliveryService"/> calls it under its
/// lock, and SQLite has no real asynchronous I/O.
/// </summary>
public sealed class KindleDeliveryRepository(ILibraryContext context)
{
    public string DatabasePath => context.DatabasePath;

    public void Enqueue(IReadOnlyList<(string BookId, string EpubSha256)> books, string recipient)
    {
        using var connection = context.OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var (bookId, sha256) in books)
        {
            // The book may have been deleted while its file was being hashed.
            using var command = CreateCommand(
                connection,
                """
                INSERT INTO kindle_deliveries (id, book_id, epub_sha256, recipient, status, created_at)
                SELECT @id, id, @sha, @recipient, 'queued', @now FROM books WHERE id = @bookId;
                """,
                ("@id", Guid.NewGuid().ToString("N")),
                ("@bookId", bookId),
                ("@sha", sha256),
                ("@recipient", recipient),
                ("@now", Now()));
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <returns>All deliveries in the order they were queued.</returns>
    public IReadOnlyList<KindleDeliveryDto> List()
    {
        using var connection = context.OpenConnection();
        using var command = CreateCommand(
            connection,
            """
            SELECT d.id, d.book_id, b.title, d.status, d.error_message, d.created_at, d.finished_at
            FROM kindle_deliveries d JOIN books b ON b.id = d.book_id
            ORDER BY d.rowid;
            """);
        using var reader = command.ExecuteReader();
        var deliveries = new List<KindleDeliveryDto>();
        while (reader.Read())
        {
            deliveries.Add(new KindleDeliveryDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                ParseDate(reader.GetString(5)),
                reader.IsDBNull(6) ? null : ParseDate(reader.GetString(6))));
        }

        return deliveries;
    }

    public (string Id, string BookId)? FindNextQueued()
    {
        using var connection = context.OpenConnection();
        using var command = CreateCommand(
            connection,
            "SELECT id, book_id FROM kindle_deliveries WHERE status = 'queued' ORDER BY rowid LIMIT 1;");
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetString(0), reader.GetString(1)) : null;
    }

    public HashSet<string> GetPendingBookIds() =>
        ReadStrings("SELECT book_id FROM kindle_deliveries WHERE status IN ('queued', 'sending');");

    /// <returns>Hashes of the library EPUBs already sent to an address.</returns>
    public HashSet<string> GetSentHashes(string recipient) =>
        ReadStrings(
            "SELECT epub_sha256 FROM kindle_deliveries WHERE status = 'sent' AND recipient = @recipient COLLATE NOCASE;",
            ("@recipient", recipient));

    /// <summary>Records what is about to be sent, which may have changed since the book was queued.</summary>
    /// <returns><c>false</c> when the delivery is no longer queued.</returns>
    public bool TryMarkSending(string id, string epubSha256, string recipient) =>
        Execute(
            "UPDATE kindle_deliveries SET status = 'sending', epub_sha256 = @sha, recipient = @recipient WHERE id = @id AND status = 'queued';",
            ("@id", id),
            ("@sha", epubSha256),
            ("@recipient", recipient)) == 1;

    /// <summary>Ends a pending delivery. One that was cancelled meanwhile keeps its state.</summary>
    public void Finish(string id, string status, string? error = null) =>
        Execute(
            """
            UPDATE kindle_deliveries SET status = @status, error_message = @error, finished_at = @now
            WHERE id = @id AND status IN ('queued', 'sending');
            """,
            ("@id", id),
            ("@status", status),
            ("@error", error),
            ("@now", Now()));

    public void Requeue(string id) =>
        Execute("UPDATE kindle_deliveries SET status = 'queued' WHERE id = @id AND status = 'sending';", ("@id", id));

    public void CancelQueued() =>
        Execute("UPDATE kindle_deliveries SET status = 'cancelled', finished_at = @now WHERE status = 'queued';", ("@now", Now()));

    public void FailSending(string error) =>
        Execute(
            "UPDATE kindle_deliveries SET status = 'failed', error_message = @error, finished_at = @now WHERE status = 'sending';",
            ("@error", error),
            ("@now", Now()));

    private int Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        using var connection = context.OpenConnection();
        using var command = CreateCommand(connection, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private HashSet<string> ReadStrings(string sql, params (string Name, object? Value)[] parameters)
    {
        using var connection = context.OpenConnection();
        using var command = CreateCommand(connection, sql, parameters);
        using var reader = command.ExecuteReader();
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static SqliteCommand CreateCommand(
        SqliteConnection connection,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
