using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ConversorLibros.Web.Services.Library;

/// <summary>Copies the catalog into <c>&lt;OutputRoot&gt;/.library-backups</c>.</summary>
public static class LibraryBackup
{
    public const string FolderName = ".library-backups";
    public const int DailyCopiesToKeep = 14;
    private const string DateFormat = "yyyy-MM-dd";

    public static string GetFolder(string dbPath) => Path.Combine(Path.GetDirectoryName(dbPath)!, FolderName);

    /// <summary>Keeps the first copy of the day and deletes the oldest daily copies.</summary>
    public static void CreateDaily(SqliteConnection connection, string dbPath, DateOnly today)
    {
        var folder = GetFolder(dbPath);
        var target = Path.Combine(folder, $"library-{Format(today)}.db");
        if (!File.Exists(target))
        {
            Copy(connection, target);
        }

        // Schema copies are named library-vN-<date>.db, so the date check leaves them alone.
        var outdated = Directory.EnumerateFiles(folder, "library-*.db")
            .Where(file => DateOnly.TryParseExact(
                Path.GetFileNameWithoutExtension(file)["library-".Length..],
                DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .OrderByDescending(file => file, StringComparer.Ordinal)
            .Skip(DailyCopiesToKeep)
            .ToList();
        outdated.ForEach(File.Delete);
    }

    /// <summary>Copies the catalog before an upgrade. These copies are never deleted automatically.</summary>
    public static void CreateBeforeUpgrade(SqliteConnection connection, string dbPath, int version, DateOnly today) =>
        Copy(connection, Path.Combine(GetFolder(dbPath), $"library-v{version}-{Format(today)}.db"));

    private static string Format(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static void Copy(SqliteConnection connection, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = target + ".partial";
        File.Delete(partial);

        // Unlike a file copy, this includes the changes that are still in the WAL file.
        using var command = connection.CreateCommand();
        command.CommandText = "VACUUM INTO $target;";
        command.Parameters.AddWithValue("$target", partial);
        command.ExecuteNonQuery();
        File.Move(partial, target, overwrite: true);
    }
}
