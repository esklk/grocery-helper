using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Persistence;
using Microsoft.Data.Sqlite;

namespace GroceryHelper.Core.Tests.Persistence;

public class MigratorTests
{
    private static SqliteConnection Open(string dataSource)
    {
        var db = new SqliteConnection($"Data Source={dataSource}");
        db.Open();
        return db;
    }

    private static long Version(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return (long)command.ExecuteScalar()!;
    }

    private static object? Scalar(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static string TempDb() => Path.Combine(Path.GetTempPath(), $"gh-mig-{Guid.NewGuid():N}.db");

    private static void Cleanup(string path)
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
            File.Delete(file);
    }

    private static readonly string[] V1 =
        { "CREATE TABLE a(x INTEGER); INSERT INTO a(x) VALUES (7);" };
    private static readonly string[] V2 =
        { V1[0], "ALTER TABLE a ADD COLUMN y INTEGER DEFAULT 5;" };

    [Fact]
    public void Fresh_database_gets_all_scripts_and_version()
    {
        using var db = Open(":memory:");

        var version = Migrator.Apply(db, V2);

        Assert.Equal(2, version);
        Assert.Equal(2L, Version(db));
        Assert.Equal(5L, Scalar(db, "SELECT y FROM a"));
    }

    [Fact]
    public void Applying_again_does_nothing()
    {
        using var db = Open(":memory:");
        Migrator.Apply(db, V2);

        Assert.Equal(2, Migrator.Apply(db, V2));
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM a"));
    }

    [Fact]
    public void Pending_migration_keeps_data_and_creates_a_backup_of_the_old_version()
    {
        var path = TempDb();
        try
        {
            using (var db = Open(path)) Migrator.Apply(db, V1, path);

            using (var db = Open(path))
            {
                Assert.Equal(2, Migrator.Apply(db, V2, path));
                Assert.Equal(7L, Scalar(db, "SELECT x FROM a"));
                Assert.Equal(5L, Scalar(db, "SELECT y FROM a"));
            }

            Assert.True(File.Exists($"{path}.bak-v1"));
            using var backup = Open($"{path}.bak-v1");
            Assert.Equal(1L, Version(backup));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Dish_display_name_migration_backfills_primary_and_aliases()
    {
        var path = TempDb();
        try
        {
            using (var db = Open(path))
            {
                Migrator.Apply(db, Migrations.Scripts.Take(3).ToArray(), path);
                using var command = db.CreateCommand();
                command.CommandText =
                    """
                    INSERT INTO dishes(name) VALUES('Борщ');
                    INSERT INTO dish_names(name_key, dish_id, is_primary) VALUES('борщ', 1, 1);
                    INSERT INTO dish_names(name_key, dish_id, is_primary) VALUES('красный суп', 1, 0);
                    """;
                command.ExecuteNonQuery();
            }

            using var store = new SqliteGroceryStore(path);

            Assert.Equal(
                new[] { new DishAlias("красный суп", "красный суп") },
                store.GetDishAliases(1));
            Assert.True(File.Exists($"{path}.bak-v3"));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Fresh_file_database_does_not_create_a_backup()
    {
        var path = TempDb();
        try
        {
            using (var db = Open(path)) Migrator.Apply(db, V2, path);
            Assert.Empty(Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + ".bak*"));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Failing_migration_is_rolled_back_and_version_stays()
    {
        using var db = Open(":memory:");
        var scripts = new[] { V1[0], "ALTER TABLE a ADD COLUMN y INTEGER; THIS IS NOT SQL;" };

        Assert.ThrowsAny<SqliteException>(() => Migrator.Apply(db, scripts));

        Assert.Equal(1L, Version(db));
        Assert.ThrowsAny<SqliteException>(() => Scalar(db, "SELECT y FROM a"));
    }

    [Fact]
    public void Database_newer_than_the_app_is_rejected()
    {
        using var db = Open(":memory:");
        Migrator.Apply(db, V2);

        Assert.Throws<InvalidOperationException>(() => Migrator.Apply(db, V1));
    }
}
