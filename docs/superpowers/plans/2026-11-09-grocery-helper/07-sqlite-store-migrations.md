> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 7: Хранилище SQLite и миграции схемы

**Files:**
- Create: `src/GroceryHelper/Data/DefaultCategories.cs`, `src/GroceryHelper/Data/Migrations.cs`, `src/GroceryHelper/Data/IGroceryStore.cs`, `src/GroceryHelper/Data/SqliteGroceryStore.cs`
- Test: `tests/GroceryHelper.Tests/Data/MigratorTests.cs`, `tests/GroceryHelper.Tests/Data/SqliteGroceryStoreTests.cs`

**Interfaces:**
- Consumes: модели из Task 1, `TextNormalizer`.
- Produces: `DefaultCategories.All : IReadOnlyList<string>`; `IGroceryStore`:

```csharp
IReadOnlyList<DishNameEntry> GetDishNames();
Dish? GetDish(long id);
IReadOnlyList<DishSummary> ListDishes(string? search);          // до 30, по названию
long SaveDish(long? id, string name, IReadOnlyList<Ingredient> ingredients);
void AddSynonym(long dishId, string synonym);
void DeleteDish(long id);
string? GetProductCategory(string product);
void SetProductCategory(string product, string category);
IReadOnlyList<ProductInfo> ListProducts(string? search);        // до 30
ProductInfo? GetProduct(long id);
IReadOnlyList<string> GetCategoryOrder();
void SetCategoryOrder(IReadOnlyList<string> order);
int GetPortions();                                              // по умолчанию 2
void SetPortions(int portions);
string? GetSetting(string key);
void SetSetting(string key, string value);
bool TryMarkUpdateProcessed(long updateId);                     // false, если уже было
string? LoadSession(long chatId);
void SaveSession(long chatId, string json);
void ClearSession(long chatId);
void BackupTo(string path);                                     // VACUUM INTO
```

`SqliteGroceryStore(string dataSource)` — конструктор принимает путь к файлу или `":memory:"`.

- [ ] **Step 1: Создать `src/GroceryHelper/Data/DefaultCategories.cs`**

```csharp
namespace GroceryHelper.Data;

public static class DefaultCategories
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "Фрукты", "Овощи", "Полуфабрикаты", "Молочка", "Печенье и вафли", "Сыры",
        "Копчёности", "Рыба и морепродукты", "Свежее мясо и птица", "Заморозка",
        "Специи, соль, сахар, мука", "Хлеб", "Яйца", "Консервы и закатки",
        "Сухие завтраки и гранола", "Крупы", "Детский раздел", "Напитки и алкоголь",
    };
}
```

- [ ] **Step 2: Создать `src/GroceryHelper/Data/IGroceryStore.cs`** с интерфейсом из блока Interfaces выше (`using GroceryHelper.Core; namespace GroceryHelper.Data;`, `public interface IGroceryStore { ... }` — сигнатуры скопировать дословно).

- [ ] **Step 3: Написать падающие тесты миграций `tests/GroceryHelper.Tests/Data/MigratorTests.cs`**

```csharp
using GroceryHelper.Data;
using Microsoft.Data.Sqlite;

namespace GroceryHelper.Tests.Data;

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
        using var c = db.CreateCommand();
        c.CommandText = "PRAGMA user_version";
        return (long)c.ExecuteScalar()!;
    }

    private static object? Scalar(SqliteConnection db, string sql)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        return c.ExecuteScalar();
    }

    private static string TempDb() => Path.Combine(Path.GetTempPath(), $"gh-mig-{Guid.NewGuid():N}.db");

    private static void Cleanup(string path)
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*")) File.Delete(f);
    }

    private static readonly string[] V1 = { "CREATE TABLE a(x INTEGER); INSERT INTO a(x) VALUES (7);" };
    private static readonly string[] V2 = { V1[0], "ALTER TABLE a ADD COLUMN y INTEGER DEFAULT 5;" };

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
```

- [ ] **Step 4: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~MigratorTests"`
Expected: ошибка компиляции — `Migrator` не существует.

- [ ] **Step 5: Создать `src/GroceryHelper/Data/Migrations.cs`**

```csharp
using Microsoft.Data.Sqlite;

namespace GroceryHelper.Data;

/// <summary>
/// Schema versioning via PRAGMA user_version. Scripts[i] upgrades the database to version i+1.
/// RULES: never edit a released script; to change the schema append a new script at the end.
/// </summary>
public static class Migrations
{
    public static readonly IReadOnlyList<string> Scripts = new[]
    {
        // v1: initial schema
        """
        CREATE TABLE categories(position INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
        CREATE TABLE products(
            id INTEGER PRIMARY KEY AUTOINCREMENT, name_key TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL, category TEXT NOT NULL);
        CREATE TABLE dishes(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL);
        CREATE TABLE dish_names(
            name_key TEXT PRIMARY KEY,
            dish_id INTEGER NOT NULL REFERENCES dishes(id) ON DELETE CASCADE,
            is_primary INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE ingredients(
            dish_id INTEGER NOT NULL REFERENCES dishes(id) ON DELETE CASCADE,
            position INTEGER NOT NULL, product TEXT NOT NULL,
            quantity TEXT NULL, unit TEXT NULL,
            PRIMARY KEY(dish_id, position));
        CREATE TABLE settings(k TEXT PRIMARY KEY, v TEXT NOT NULL);
        CREATE TABLE processed_updates(update_id INTEGER PRIMARY KEY);
        CREATE TABLE sessions(chat_id INTEGER PRIMARY KEY, json TEXT NOT NULL);
        """,
    };
}

public static class Migrator
{
    /// <summary>
    /// Brings the database to <paramref name="scripts"/>.Count. When a file database that already has
    /// data is about to be migrated and <paramref name="backupPathPrefix"/> is given, a copy
    /// "{prefix}.bak-v{oldVersion}" is made first. Each script runs in its own transaction.
    /// </summary>
    public static int Apply(SqliteConnection db, IReadOnlyList<string> scripts, string? backupPathPrefix = null)
    {
        var current = (int)GetVersion(db);
        if (current > scripts.Count)
            throw new InvalidOperationException(
                $"Database schema version {current} is newer than this application supports ({scripts.Count}).");
        if (current == scripts.Count) return current;

        if (current > 0 && backupPathPrefix is not null)
        {
            var backup = $"{backupPathPrefix}.bak-v{current}";
            if (File.Exists(backup)) File.Delete(backup);
            Exec(db, "VACUUM INTO @p", ("@p", backup));
        }

        for (var v = current; v < scripts.Count; v++)
        {
            using var tx = db.BeginTransaction();
            Exec(db, scripts[v]);
            Exec(db, $"PRAGMA user_version = {v + 1}");
            tx.Commit();
        }
        return scripts.Count;
    }

    private static long GetVersion(SqliteConnection db)
    {
        using var c = db.CreateCommand();
        c.CommandText = "PRAGMA user_version";
        return (long)c.ExecuteScalar()!;
    }

    private static void Exec(SqliteConnection db, string sql, params (string Name, object Value)[] args)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in args) c.Parameters.AddWithValue(n, v);
        c.ExecuteNonQuery();
    }
}
```

- [ ] **Step 6: Запустить тесты миграций**

Run: `dotnet test --filter "FullyQualifiedName~MigratorTests"`
Expected: все passed. Если `VACUUM INTO @p` с параметром не принимается, подставьте путь литералом с экранированием `'` → `''` в `Migrator` (то же сделайте в `SqliteGroceryStore.BackupTo`).

- [ ] **Step 7: Написать падающие тесты `tests/GroceryHelper.Tests/Data/SqliteGroceryStoreTests.cs`**

```csharp
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Tests.Data;

public class SqliteGroceryStoreTests
{
    private static SqliteGroceryStore Create() => new(":memory:");

    [Fact]
    public void Default_categories_and_portions()
    {
        using var s = Create();
        Assert.Equal(DefaultCategories.All, s.GetCategoryOrder());
        Assert.Equal(18, s.GetCategoryOrder().Count);
        Assert.Equal(2, s.GetPortions());
    }

    [Fact]
    public void Save_and_get_dish_roundtrip_keeps_decimal_quantities_and_order()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Паэлья с курицей", new[]
        {
            new Ingredient("Рис", null), new Ingredient("Бёдра", 2.5m), new Ingredient("Перец", 1m), new Ingredient("Мука", 500m, "г")
        });

        var dish = s.GetDish(id)!;

        Assert.Equal("Паэлья с курицей", dish.Name);
        Assert.Equal(new[] { new Ingredient("Рис", null), new Ingredient("Бёдра", 2.5m), new Ingredient("Перец", 1m), new Ingredient("Мука", 500m, "г") },
            dish.Ingredients);
        Assert.Null(s.GetDish(9999));
    }

    [Fact]
    public void Dish_names_include_primary_name_and_synonyms_normalized()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Паэлья с курицей", Array.Empty<Ingredient>());
        s.AddSynonym(id, "Паэлья!");

        var keys = s.GetDishNames().Select(n => (n.DishId, n.NameKey)).ToList();

        Assert.Contains((id, "паэлья с курицей"), keys);
        Assert.Contains((id, "паэлья"), keys);
    }

    [Fact]
    public void Updating_dish_replaces_ingredients_and_primary_name()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
        s.AddSynonym(id, "Красный суп");

        s.SaveDish(id, "Борщ украинский", new[] { new Ingredient("Капуста", null) });

        var dish = s.GetDish(id)!;
        Assert.Equal("Борщ украинский", dish.Name);
        Assert.Equal(new[] { new Ingredient("Капуста", null) }, dish.Ingredients);
        var keys = s.GetDishNames().Where(n => n.DishId == id).Select(n => n.NameKey).ToList();
        Assert.Contains("борщ украинский", keys);
        Assert.Contains("красный суп", keys);
        Assert.DoesNotContain("борщ", keys);
    }

    [Fact]
    public void Delete_dish_removes_names_and_ingredients()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });

        s.DeleteDish(id);

        Assert.Null(s.GetDish(id));
        Assert.Empty(s.GetDishNames());
    }

    [Fact]
    public void List_dishes_filters_by_normalized_substring()
    {
        using var s = Create();
        s.SaveDish(null, "Паэлья с курицей", Array.Empty<Ingredient>());
        s.SaveDish(null, "Борщ", Array.Empty<Ingredient>());

        Assert.Equal(new[] { "Паэлья с курицей" }, s.ListDishes("ПАЭЛЬЯ").Select(d => d.Name));
        Assert.Equal(2, s.ListDishes(null).Count);
        Assert.Empty(s.ListDishes("нету"));
    }

    [Fact]
    public void Product_category_is_case_insensitive_and_updatable()
    {
        using var s = Create();
        Assert.Null(s.GetProductCategory("Картошка"));

        s.SetProductCategory("Картошка", "Овощи");
        Assert.Equal("Овощи", s.GetProductCategory("картошка"));

        s.SetProductCategory("КАРТОШКА", "Заморозка");
        Assert.Equal("Заморозка", s.GetProductCategory("Картошка"));

        var product = Assert.Single(s.ListProducts(null));
        Assert.Equal("Картошка", product.Name);
        Assert.Equal(product, s.GetProduct(product.Id));
        Assert.Single(s.ListProducts("карт"));
    }

    [Fact]
    public void Category_order_can_be_changed()
    {
        using var s = Create();
        var order = s.GetCategoryOrder().Reverse().ToList();

        s.SetCategoryOrder(order);

        Assert.Equal(order, s.GetCategoryOrder());
    }

    [Fact]
    public void Portions_and_settings_persist()
    {
        using var s = Create();
        s.SetPortions(3);
        s.SetSetting("x", "y");

        Assert.Equal(3, s.GetPortions());
        Assert.Equal("y", s.GetSetting("x"));
        Assert.Null(s.GetSetting("nope"));
    }

    [Fact]
    public void Update_is_processed_only_once()
    {
        using var s = Create();
        Assert.True(s.TryMarkUpdateProcessed(100));
        Assert.False(s.TryMarkUpdateProcessed(100));
        Assert.True(s.TryMarkUpdateProcessed(101));
    }

    [Fact]
    public void Session_save_load_clear()
    {
        using var s = Create();
        Assert.Null(s.LoadSession(1));

        s.SaveSession(1, "{\"a\":1}");
        s.SaveSession(1, "{\"a\":2}");
        Assert.Equal("{\"a\":2}", s.LoadSession(1));

        s.ClearSession(1);
        Assert.Null(s.LoadSession(1));
    }

    [Fact]
    public void Reopening_a_file_database_keeps_data_and_schema_version()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gh-reopen-{Guid.NewGuid():N}.db");
        try
        {
            using (var s = new SqliteGroceryStore(path))
                s.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });

            using var again = new SqliteGroceryStore(path);
            Assert.Equal("Борщ", Assert.Single(again.ListDishes(null)).Name);
            Assert.Equal(18, again.GetCategoryOrder().Count);
            Assert.False(File.Exists($"{path}.bak-v{Migrations.Scripts.Count}"));
        }
        finally
        {
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*")) File.Delete(f);
        }
    }

    [Fact]
    public void Backup_creates_a_readable_copy()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gb-backup-{Guid.NewGuid():N}.db");
        try
        {
            using (var s = new SqliteGroceryStore(":memory:"))
            {
                s.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
                s.BackupTo(path);
            }

            using var copy = new SqliteGroceryStore(path);
            Assert.Equal("Борщ", Assert.Single(copy.ListDishes(null)).Name);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
```

- [ ] **Step 8: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~SqliteGroceryStoreTests"`
Expected: ошибка компиляции.

- [ ] **Step 9: Реализовать `src/GroceryHelper/Data/SqliteGroceryStore.cs`**

```csharp
using System.Globalization;
using GroceryHelper.Core;
using Microsoft.Data.Sqlite;

namespace GroceryHelper.Data;

public sealed class SqliteGroceryStore : IGroceryStore, IDisposable
{
    private const int ListLimit = 30;

    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public SqliteGroceryStore(string dataSource)
    {
        _db = new SqliteConnection($"Data Source={dataSource}");
        _db.Open();
        Exec("PRAGMA journal_mode=DELETE;");
        Exec("PRAGMA foreign_keys=ON;");
        Migrator.Apply(_db, Migrations.Scripts, dataSource == ":memory:" ? null : dataSource);
        SeedCategories();
    }

    public void Dispose() => _db.Dispose();

    // ---- dishes ----

    public IReadOnlyList<DishNameEntry> GetDishNames()
    {
        lock (_gate)
        {
            var list = new List<DishNameEntry>();
            using var c = Cmd("SELECT dish_id, name_key FROM dish_names");
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add(new DishNameEntry(r.GetInt64(0), r.GetString(1)));
            return list;
        }
    }

    public Dish? GetDish(long id)
    {
        lock (_gate)
        {
            string name;
            using (var c = Cmd("SELECT name FROM dishes WHERE id=@id", ("@id", id)))
            {
                var o = c.ExecuteScalar();
                if (o is null) return null;
                name = (string)o;
            }

            var ings = new List<Ingredient>();
            using (var c = Cmd("SELECT product, quantity, unit FROM ingredients WHERE dish_id=@id ORDER BY position", ("@id", id)))
            using (var r = c.ExecuteReader())
            {
                while (r.Read())
                    ings.Add(new Ingredient(r.GetString(0),
                        r.IsDBNull(1) ? null : decimal.Parse(r.GetString(1), CultureInfo.InvariantCulture),
                        r.IsDBNull(2) ? null : r.GetString(2)));
            }
            return new Dish(id, name, ings);
        }
    }

    public IReadOnlyList<DishSummary> ListDishes(string? search)
    {
        lock (_gate)
        {
            var all = new List<DishSummary>();
            using (var c = Cmd("SELECT id, name FROM dishes"))
            using (var r = c.ExecuteReader())
                while (r.Read()) all.Add(new DishSummary(r.GetInt64(0), r.GetString(1)));

            var q = string.IsNullOrWhiteSpace(search) ? "" : TextNormalizer.Normalize(search);
            return all
                .Where(d => q.Length == 0 || TextNormalizer.Normalize(d.Name).Contains(q, StringComparison.Ordinal))
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .Take(ListLimit)
                .ToList();
        }
    }

    public long SaveDish(long? id, string name, IReadOnlyList<Ingredient> ingredients)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            long dishId;
            if (id is null)
            {
                Exec("INSERT INTO dishes(name) VALUES(@n)", ("@n", name));
                using var c = Cmd("SELECT last_insert_rowid()");
                dishId = (long)c.ExecuteScalar()!;
            }
            else
            {
                dishId = id.Value;
                Exec("UPDATE dishes SET name=@n WHERE id=@id", ("@n", name), ("@id", dishId));
                Exec("DELETE FROM dish_names WHERE dish_id=@id AND is_primary=1", ("@id", dishId));
                Exec("DELETE FROM ingredients WHERE dish_id=@id", ("@id", dishId));
            }

            Exec("INSERT OR IGNORE INTO dish_names(name_key, dish_id, is_primary) VALUES(@k,@d,1)",
                ("@k", TextNormalizer.Normalize(name)), ("@d", dishId));

            for (var i = 0; i < ingredients.Count; i++)
            {
                var ing = ingredients[i];
                Exec("INSERT INTO ingredients(dish_id, position, product, quantity, unit) VALUES(@d,@p,@n,@q,@u)",
                    ("@d", dishId), ("@p", i), ("@n", ing.Product),
                    ("@q", ing.Quantity?.ToString(CultureInfo.InvariantCulture)), ("@u", ing.Unit));
            }

            tx.Commit();
            return dishId;
        }
    }

    public void AddSynonym(long dishId, string synonym)
    {
        lock (_gate)
            Exec("INSERT OR IGNORE INTO dish_names(name_key, dish_id, is_primary) VALUES(@k,@d,0)",
                ("@k", TextNormalizer.Normalize(synonym)), ("@d", dishId));
    }

    public void DeleteDish(long id)
    {
        lock (_gate) Exec("DELETE FROM dishes WHERE id=@id", ("@id", id));
    }

    // ---- products ----

    public string? GetProductCategory(string product)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT category FROM products WHERE name_key=@k",
                ("@k", TextNormalizer.Normalize(product)));
            return c.ExecuteScalar() as string;
        }
    }

    public void SetProductCategory(string product, string category)
    {
        lock (_gate)
            Exec("""
                INSERT INTO products(name_key, name, category) VALUES(@k,@n,@c)
                ON CONFLICT(name_key) DO UPDATE SET category=excluded.category
                """,
                ("@k", TextNormalizer.Normalize(product)), ("@n", product.Trim()), ("@c", category));
    }

    public IReadOnlyList<ProductInfo> ListProducts(string? search)
    {
        lock (_gate)
        {
            var all = new List<ProductInfo>();
            using (var c = Cmd("SELECT id, name, category FROM products"))
            using (var r = c.ExecuteReader())
                while (r.Read()) all.Add(new ProductInfo(r.GetInt64(0), r.GetString(1), r.GetString(2)));

            var q = string.IsNullOrWhiteSpace(search) ? "" : TextNormalizer.Normalize(search);
            return all
                .Where(p => q.Length == 0 || TextNormalizer.Normalize(p.Name).Contains(q, StringComparison.Ordinal))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Take(ListLimit)
                .ToList();
        }
    }

    public ProductInfo? GetProduct(long id)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT id, name, category FROM products WHERE id=@id", ("@id", id));
            using var r = c.ExecuteReader();
            return r.Read() ? new ProductInfo(r.GetInt64(0), r.GetString(1), r.GetString(2)) : null;
        }
    }

    // ---- categories / settings ----

    public IReadOnlyList<string> GetCategoryOrder()
    {
        lock (_gate)
        {
            var list = new List<string>();
            using var c = Cmd("SELECT name FROM categories ORDER BY position");
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    public void SetCategoryOrder(IReadOnlyList<string> order)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            Exec("DELETE FROM categories");
            for (var i = 0; i < order.Count; i++)
                Exec("INSERT INTO categories(position, name) VALUES(@p,@n)", ("@p", i + 1), ("@n", order[i]));
            tx.Commit();
        }
    }

    public int GetPortions()
        => int.TryParse(GetSetting("portions"), out var n) && n > 0 ? n : 2;

    public void SetPortions(int portions) => SetSetting("portions", portions.ToString(CultureInfo.InvariantCulture));

    public string? GetSetting(string key)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT v FROM settings WHERE k=@k", ("@k", key));
            return c.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (_gate)
            Exec("INSERT INTO settings(k, v) VALUES(@k,@v) ON CONFLICT(k) DO UPDATE SET v=excluded.v",
                ("@k", key), ("@v", value));
    }

    // ---- updates / sessions / backup ----

    public bool TryMarkUpdateProcessed(long updateId)
    {
        lock (_gate)
        {
            using var c = Cmd("INSERT OR IGNORE INTO processed_updates(update_id) VALUES(@u)", ("@u", updateId));
            return c.ExecuteNonQuery() == 1;
        }
    }

    public string? LoadSession(long chatId)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT json FROM sessions WHERE chat_id=@c", ("@c", chatId));
            return c.ExecuteScalar() as string;
        }
    }

    public void SaveSession(long chatId, string json)
    {
        lock (_gate)
            Exec("INSERT INTO sessions(chat_id, json) VALUES(@c,@j) ON CONFLICT(chat_id) DO UPDATE SET json=excluded.json",
                ("@c", chatId), ("@j", json));
    }

    public void ClearSession(long chatId)
    {
        lock (_gate) Exec("DELETE FROM sessions WHERE chat_id=@c", ("@c", chatId));
    }

    public void BackupTo(string path)
    {
        lock (_gate)
        {
            if (File.Exists(path)) File.Delete(path);
            Exec("VACUUM INTO @p", ("@p", path));
        }
    }

    // ---- helpers ----

    private void SeedCategories()
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT COUNT(*) FROM categories");
            if ((long)c.ExecuteScalar()! > 0) return;
        }
        SetCategoryOrder(DefaultCategories.All);
    }

    private SqliteCommand Cmd(string sql, params (string Name, object? Value)[] args)
    {
        var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in args) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    private void Exec(string sql, params (string Name, object? Value)[] args)
    {
        using var c = Cmd(sql, args);
        c.ExecuteNonQuery();
    }
}
```

Примечание исполнителю: команды внутри `BeginTransaction()` должны автоматически привязываться к текущей транзакции соединения (так ведёт себя Microsoft.Data.Sqlite). Если тесты `Save_and_get_dish_roundtrip...` или `Category_order_can_be_changed` падают с ошибкой про транзакцию, передайте `tx` в `Cmd` и выставьте `c.Transaction = tx` явно.

Примечание исполнителю: если `VACUUM INTO @p` с параметром не принимается вашей версией SQLite, подставьте путь литералом с экранированием `'` → `''`; тест `Backup_creates_a_readable_copy` проверит результат.

- [ ] **Step 10: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~SqliteGroceryStoreTests"`
Expected: все passed.

- [ ] **Step 11: Commit**

```bash
git add -A
git commit -m "feat: SQLite store for dishes, products, categories, sessions

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
