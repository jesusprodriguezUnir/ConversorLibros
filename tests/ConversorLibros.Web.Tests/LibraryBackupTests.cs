using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services;
using ConversorLibros.Web.Services.Library;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class LibraryBackupTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"));
    private readonly JsonSettingsStore _settings;
    private readonly FakeTime _time = new();

    public LibraryBackupTests()
    {
        _settings = new JsonSettingsStore(Path.Combine(_tempRoot, "settings.json"));
        _settings.Save(new WebSettings(
            PiperModelDir: "",
            OutputRoot: OutputRoot,
            OllamaUrl: JsonSettingsStore.DefaultOllamaUrl,
            OllamaModel: JsonSettingsStore.DefaultOllamaModel,
            FfmpegOverride: "",
            BooksRoot: Path.Combine(_tempRoot, "books")));
    }

    private string OutputRoot => Path.Combine(_tempRoot, "out");

    private string BackupFolder => Path.Combine(OutputRoot, LibraryBackup.FolderName);

    public void Dispose() => Directory.Delete(_tempRoot, recursive: true);

    [Fact]
    public void NewLibrary_IsNotCopied()
    {
        NewContext().EnsureInitialized();

        Assert.Empty(BackupNames());
    }

    [Fact]
    public void DailyCopy_IsMadeOncePerDayWhileTheAppKeepsRunning()
    {
        var context = NewContext();
        using var open = context.OpenConnection();
        AddTag(open, "one");

        _time.Now = _time.Now.AddDays(1);
        context.EnsureInitialized();
        AddTag(open, "two");
        context.EnsureInitialized();
        NewContext().EnsureInitialized();

        // "one" was still in the WAL file, because its connection stays open.
        Assert.Equal(["library-2026-12-29.db"], BackupNames());
        Assert.Equal(["one"], ReadTags("library-2026-12-29.db"));
    }

    [Fact]
    public void DailyCopies_KeepOnlyTheNewestAndLeaveOtherFilesAlone()
    {
        var context = NewContext();
        context.EnsureInitialized();
        Directory.CreateDirectory(BackupFolder);
        File.WriteAllText(Path.Combine(BackupFolder, "library-v1-2020-01-01.db"), "");
        File.WriteAllText(Path.Combine(BackupFolder, "library-mine.db"), "");

        for (var day = 0; day < LibraryBackup.DailyCopiesToKeep + 2; day++)
        {
            _time.Now = _time.Now.AddDays(1);
            context.EnsureInitialized();
        }

        var names = BackupNames();
        Assert.Equal(LibraryBackup.DailyCopiesToKeep + 2, names.Length);
        Assert.Equal("library-2026-12-31.db", names[0]);
        Assert.Contains("library-v1-2020-01-01.db", names);
        Assert.Contains("library-mine.db", names);
    }

    [Fact]
    public void Upgrade_CopiesThePreviousVersionFirst()
    {
        CreateVersion1Library();

        NewContext().EnsureInitialized();

        Assert.Equal(["library-2026-12-28.db", "library-v1-2026-12-28.db"], BackupNames());
        Assert.Equal(1, ReadVersion(Path.Combine(BackupFolder, "library-v1-2026-12-28.db")));
        Assert.Equal(["old"], ReadTags("library-v1-2026-12-28.db"));
        Assert.Equal(LibrarySchema.CurrentVersion, ReadVersion(Path.Combine(BackupFolder, "library-2026-12-28.db")));
    }

    [Fact]
    public void Upgrade_DoesNotRunWithoutACopy()
    {
        CreateVersion1Library();
        File.WriteAllText(BackupFolder, "blocks the folder");

        Assert.ThrowsAny<IOException>(() => NewContext().EnsureInitialized());

        Assert.Equal(1, ReadVersion(Path.Combine(OutputRoot, "library.db")));
    }

    [Fact]
    public void DailyCopy_FailureDoesNotBlockTheLibrary()
    {
        NewContext().EnsureInitialized();
        File.WriteAllText(BackupFolder, "blocks the folder");

        using var connection = NewContext().OpenConnection();

        AddTag(connection, "works");
    }

    private LibraryContext NewContext() => new(_settings, timeProvider: _time);

    private void CreateVersion1Library()
    {
        using var connection = NewContext().OpenConnection();
        AddTag(connection, "old");
        Execute(connection, """
            DROP TABLE kindle_deliveries;
            DROP INDEX idx_books_origin_sha256;
            ALTER TABLE books DROP COLUMN origin_sha256;
            PRAGMA user_version = 1;
            """);
    }

    private string[] BackupNames() => Directory.Exists(BackupFolder)
        ? [.. Directory.GetFiles(BackupFolder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)]
        : [];

    private string[] ReadTags(string backupName)
    {
        using var connection = OpenReadOnly(Path.Combine(BackupFolder, backupName));
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM tags ORDER BY id;";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return [.. names];
    }

    private static int ReadVersion(string path)
    {
        using var connection = OpenReadOnly(path);
        return LibrarySchema.GetVersion(connection);
    }

    private static SqliteConnection OpenReadOnly(string path)
    {
        var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        connection.Open();
        return connection;
    }

    private static void AddTag(SqliteConnection connection, string name) =>
        Execute(connection, $"INSERT INTO tags (name) VALUES ('{name}');");

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
