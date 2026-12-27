using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ConversorLibros.Web.Services.Library;

public sealed class LibraryContext(
    JsonSettingsStore settingsStore,
    ILogger<LibraryContext>? logger = null,
    TimeProvider? timeProvider = null) : ILibraryContext
{
    public const string CacheFolderName = ".library-cache";
    private readonly object _initGate = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private string? _initializedDbPath;
    private DateOnly _lastBackupDay;

    public string OutputRoot => settingsStore.Get().OutputRoot;

    public string BooksRoot => settingsStore.Get().BooksRoot;

    public string DatabasePath => Path.Combine(OutputRoot, "library.db");

    public string GetBookCacheDir(string bookId) => Path.Combine(OutputRoot, CacheFolderName, bookId);

    public void EnsureInitialized()
    {
        var dbPath = DatabasePath;
        lock (_initGate)
        {
            var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
            var initialized = string.Equals(_initializedDbPath, dbPath, StringComparison.OrdinalIgnoreCase) && File.Exists(dbPath);
            if (initialized && _lastBackupDay == today)
            {
                return;
            }

            var dir = Path.GetDirectoryName(dbPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var conn = CreateRawConnection(dbPath);
            conn.Open();
            var isNew = false;
            if (!initialized)
            {
                var version = LibrarySchema.GetVersion(conn);
                isNew = version == 0;
                if (!isNew && version < LibrarySchema.CurrentVersion)
                {
                    // A failure here stops the upgrade on purpose: it must not run without a copy.
                    LibraryBackup.CreateBeforeUpgrade(conn, dbPath, version, today);
                }

                LibrarySchema.EnsureCreated(conn);
                _initializedDbPath = dbPath;
            }

            // Set before copying, so a failing backup is not retried on every connection.
            _lastBackupDay = today;
            if (!isNew)
            {
                TryCreateDailyBackup(conn, dbPath, today);
            }
        }
    }

    private void TryCreateDailyBackup(SqliteConnection conn, string dbPath, DateOnly today)
    {
        try
        {
            LibraryBackup.CreateDaily(conn, dbPath, today);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            logger?.LogWarning(ex, "The daily library backup failed.");
        }
    }

    public SqliteConnection OpenConnection()
    {
        EnsureInitialized();
        var conn = CreateRawConnection(DatabasePath);
        conn.Open();
        RegisterUnicodeHelpers(conn);
        using var fk = conn.CreateCommand();
        fk.CommandText = "PRAGMA foreign_keys = ON;";
        fk.ExecuteNonQuery();
        return conn;
    }

    private static void RegisterUnicodeHelpers(SqliteConnection conn)
    {
        var compareInfo = CultureInfo.InvariantCulture.CompareInfo;
        conn.CreateCollation("UNICODE_NOCASE", (a, b) =>
            compareInfo.Compare(a ?? string.Empty, b ?? string.Empty, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace));
        conn.CreateFunction<string?, string?, bool>("CONTAINS_TEXT", (haystack, needle) =>
        {
            if (string.IsNullOrEmpty(needle))
            {
                return true;
            }

            if (string.IsNullOrEmpty(haystack))
            {
                return false;
            }

            return compareInfo.IndexOf(haystack, needle, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        });
    }

    private static SqliteConnection CreateRawConnection(string dbPath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        return new SqliteConnection(builder.ToString());
    }
}
