using Microsoft.Data.Sqlite;

namespace GroceryHelper.Core.Persistence;

public static class Migrator
{
    /// <summary>
    /// Upgrades the database to <paramref name="scripts"/>.Count. Existing databases that need
    /// migration are backed up to "{prefix}.bak-v{oldVersion}" before any script is applied.
    /// Each script runs in its own transaction.
    /// </summary>
    public static int Apply(
        SqliteConnection db,
        IReadOnlyList<string> scripts,
        string? backupPathPrefix = null)
    {
        var current = (int)GetVersion(db);
        if (current > scripts.Count)
        {
            throw new InvalidOperationException(
                $"Database schema version {current} is newer than this application supports ({scripts.Count}).");
        }

        if (current == scripts.Count)
        {
            return current;
        }

        if (current > 0 && backupPathPrefix is not null)
        {
            var backupPath = $"{backupPathPrefix}.bak-v{current}";
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }

            Execute(db, "VACUUM INTO @path", ("@path", backupPath));
        }

        for (var version = current; version < scripts.Count; version++)
        {
            using var transaction = db.BeginTransaction();
            Execute(db, scripts[version]);
            Execute(db, $"PRAGMA user_version = {version + 1}");
            transaction.Commit();
        }

        return scripts.Count;
    }

    private static long GetVersion(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return (long)command.ExecuteScalar()!;
    }

    private static void Execute(
        SqliteConnection db,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }
}
