using Microsoft.Data.Sqlite;

namespace ConversorLibros.Web.Services.Library;

public static class LibrarySchema
{
    // Step N upgrades the schema from version N-1 to version N. Never edit a released step: add a new one.
    private static readonly string[] Steps = [Version1, Version2];

    public static int CurrentVersion => Steps.Length;

    public static int GetVersion(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public static void EnsureCreated(SqliteConnection connection)
    {
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";
        pragma.ExecuteNonQuery();

        // The version is read inside the write transaction so concurrent openings cannot repeat a step.
        using var tx = connection.BeginTransaction();
        var version = GetVersion(connection, tx);

        if (version >= CurrentVersion)
        {
            return;
        }

        using var ddl = connection.CreateCommand();
        ddl.Transaction = tx;
        foreach (var step in Steps.Skip(version))
        {
            ddl.CommandText = step;
            ddl.ExecuteNonQuery();
        }

        ddl.CommandText = $"PRAGMA user_version = {CurrentVersion};";
        ddl.ExecuteNonQuery();
        tx.Commit();
    }

    private const string Version1 = """
        CREATE TABLE IF NOT EXISTS books (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            sort_title TEXT NOT NULL,
            author TEXT,
            series TEXT,
            series_index REAL,
            publisher TEXT,
            published_date TEXT,
            isbn TEXT,
            description TEXT,
            language TEXT,
            epub_path TEXT,
            epub_last_write_utc TEXT,
            source_sha256 TEXT,
            folder_path TEXT,
            is_legacy INTEGER NOT NULL DEFAULT 0,
            has_epub INTEGER NOT NULL DEFAULT 0,
            has_cover INTEGER NOT NULL DEFAULT 0,
            audio_status TEXT NOT NULL DEFAULT 'none',
            audio_format TEXT,
            audio_duration_ms INTEGER,
            chapter_count INTEGER NOT NULL DEFAULT 0,
            voice_used TEXT,
            reading_chapter INTEGER,
            reading_percent REAL NOT NULL DEFAULT 0,
            last_read_at TEXT,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS tags (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE
        );

        CREATE TABLE IF NOT EXISTS book_tags (
            book_id TEXT NOT NULL REFERENCES books(id) ON DELETE CASCADE,
            tag_id INTEGER NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
            PRIMARY KEY (book_id, tag_id)
        );

        CREATE TABLE IF NOT EXISTS conversion_jobs (
            id TEXT PRIMARY KEY,
            book_id TEXT NOT NULL REFERENCES books(id) ON DELETE CASCADE,
            status TEXT NOT NULL,
            options_json TEXT NOT NULL,
            progress_percent REAL NOT NULL DEFAULT 0,
            current_stage TEXT,
            error_message TEXT,
            created_at TEXT NOT NULL,
            started_at TEXT,
            finished_at TEXT
        );

        CREATE INDEX IF NOT EXISTS idx_books_sha256 ON books(source_sha256);
        CREATE INDEX IF NOT EXISTS idx_books_epub_path ON books(epub_path);
        CREATE INDEX IF NOT EXISTS idx_books_author ON books(author);
        CREATE INDEX IF NOT EXISTS idx_books_series ON books(series);
        CREATE INDEX IF NOT EXISTS idx_jobs_status ON conversion_jobs(status);
        CREATE INDEX IF NOT EXISTS idx_jobs_book_id ON conversion_jobs(book_id);
        """;

    private const string Version2 = """
        ALTER TABLE books ADD COLUMN origin_sha256 TEXT;
        CREATE INDEX idx_books_origin_sha256 ON books(origin_sha256);

        CREATE TABLE kindle_deliveries (
            id TEXT PRIMARY KEY,
            book_id TEXT NOT NULL REFERENCES books(id) ON DELETE CASCADE,
            epub_sha256 TEXT NOT NULL,
            recipient TEXT NOT NULL,
            status TEXT NOT NULL,
            error_message TEXT,
            created_at TEXT NOT NULL,
            finished_at TEXT
        );

        CREATE INDEX idx_kindle_deliveries_status ON kindle_deliveries(status);
        CREATE INDEX idx_kindle_deliveries_book_id ON kindle_deliveries(book_id);
        CREATE INDEX idx_kindle_deliveries_sha256_recipient ON kindle_deliveries(epub_sha256, recipient);
        """;
}
