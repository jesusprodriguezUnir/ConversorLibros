using ConversorLibros.Web.Services.Library;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class LibrarySchemaTests : IDisposable
{
    // Frozen copy of the version 1 schema. Do not update it when the schema evolves.
    private const string Version1Ddl = """
        CREATE TABLE books (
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
        CREATE TABLE tags (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE
        );
        CREATE TABLE book_tags (
            book_id TEXT NOT NULL REFERENCES books(id) ON DELETE CASCADE,
            tag_id INTEGER NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
            PRIMARY KEY (book_id, tag_id)
        );
        CREATE TABLE conversion_jobs (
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
        CREATE INDEX idx_books_sha256 ON books(source_sha256);
        CREATE INDEX idx_books_epub_path ON books(epub_path);
        CREATE INDEX idx_books_author ON books(author);
        CREATE INDEX idx_books_series ON books(series);
        CREATE INDEX idx_jobs_status ON conversion_jobs(status);
        CREATE INDEX idx_jobs_book_id ON conversion_jobs(book_id);
        PRAGMA user_version = 1;
        """;

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public LibrarySchemaTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void EnsureCreated_NewDatabase_CreatesCurrentVersionAndIsIdempotent()
    {
        LibrarySchema.EnsureCreated(_connection);
        LibrarySchema.EnsureCreated(_connection);

        Assert.Equal(2, LibrarySchema.CurrentVersion);
        Assert.Equal(2L, Scalar("PRAGMA user_version;"));
        Assert.True(HasOriginColumn());
        Assert.True(Exists("index", "idx_books_origin_sha256"));
        Assert.True(Exists("table", "kindle_deliveries"));
    }

    [Fact]
    public void EnsureCreated_Version1Database_UpgradesAndKeepsData()
    {
        SeedVersion1();

        LibrarySchema.EnsureCreated(_connection);

        Assert.Equal(2L, Scalar("PRAGMA user_version;"));
        Assert.Equal("Dune", Scalar("SELECT title FROM books WHERE id = 'b1';"));
        Assert.Equal(4L, Scalar("SELECT reading_chapter FROM books WHERE id = 'b1';"));
        Assert.Equal(37.5, Scalar("SELECT reading_percent FROM books WHERE id = 'b1';"));
        Assert.Equal(DBNull.Value, Scalar("SELECT origin_sha256 FROM books WHERE id = 'b1';"));
        Assert.Equal("Clásico", Scalar(
            "SELECT t.name FROM tags t JOIN book_tags bt ON bt.tag_id = t.id WHERE bt.book_id = 'b1';"));
        Assert.Equal("completed", Scalar("SELECT status FROM conversion_jobs WHERE id = 'j1' AND book_id = 'b1';"));
    }

    [Fact]
    public void EnsureCreated_FailedStep_KeepsPreviousVersion()
    {
        SeedVersion1();
        BlockVersion2Step();

        Assert.Throws<SqliteException>(() => LibrarySchema.EnsureCreated(_connection));

        Assert.Equal(1L, Scalar("PRAGMA user_version;"));
        Assert.False(HasOriginColumn());
        Assert.Equal("Dune", Scalar("SELECT title FROM books WHERE id = 'b1';"));
    }

    [Fact]
    public void EnsureCreated_FailedLaterStep_RollsBackEarlierSteps()
    {
        BlockVersion2Step();

        Assert.Throws<SqliteException>(() => LibrarySchema.EnsureCreated(_connection));

        Assert.Equal(0L, Scalar("PRAGMA user_version;"));
        Assert.False(Exists("table", "books"));
    }

    [Fact]
    public void EnsureCreated_DeletingBook_CascadesKindleDeliveries()
    {
        SeedVersion1();
        LibrarySchema.EnsureCreated(_connection);
        Execute("""
            INSERT INTO kindle_deliveries (id, book_id, epub_sha256, recipient, status, created_at)
            VALUES ('d1', 'b1', 'sha', 'reader@example.com', 'queued', '2026-01-01T00:00:00Z');
            DELETE FROM books WHERE id = 'b1';
            """);

        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM kindle_deliveries;"));
    }

    private void SeedVersion1()
    {
        Execute(Version1Ddl);
        Execute("""
            INSERT INTO books (id, title, sort_title, reading_chapter, reading_percent, created_at, updated_at)
            VALUES ('b1', 'Dune', 'Dune', 4, 37.5, '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
            INSERT INTO tags (id, name) VALUES (1, 'Clásico');
            INSERT INTO book_tags (book_id, tag_id) VALUES ('b1', 1);
            INSERT INTO conversion_jobs (id, book_id, status, options_json, created_at)
            VALUES ('j1', 'b1', 'completed', '{}', '2026-01-01T00:00:00Z');
            """);
    }

    // A conflicting table makes the version 2 step fail after it has altered books.
    private void BlockVersion2Step() => Execute("CREATE TABLE kindle_deliveries (unexpected TEXT);");

    private bool HasOriginColumn() =>
        (long)Scalar("SELECT COUNT(*) FROM pragma_table_info('books') WHERE name = 'origin_sha256';")! == 1;

    private bool Exists(string type, string name) =>
        (long)Scalar($"SELECT COUNT(*) FROM sqlite_master WHERE type = '{type}' AND name = '{name}';")! == 1;

    private void Execute(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
