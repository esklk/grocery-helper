using System.Globalization;
using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Parsing;
using Microsoft.Data.Sqlite;

namespace GroceryHelper.Core.Persistence;

public sealed class SqliteGroceryStore :
    IDishRepository,
    IProductRepository,
    ICategoryRepository,
    ISettingsStore,
    ISessionStore,
    IChecklistStore,
    IAuthorizationStore,
    IUpdateReceiptStore,
    IDatabaseBackup,
    IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public SqliteGroceryStore(string dataSource)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = dataSource }.ToString();
        _db = new SqliteConnection(connectionString);
        try
        {
            _db.Open();
            Exec("PRAGMA journal_mode=DELETE;");
            Exec("PRAGMA foreign_keys=ON;");
            Migrator.Apply(_db, Migrations.Scripts, dataSource == ":memory:" ? null : dataSource);
            SeedCategories();
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    public void Dispose() => _db.Dispose();

    public IReadOnlyList<DishNameEntry> GetDishNames()
    {
        lock (_gate)
        {
            var names = new List<DishNameEntry>();
            using var command = Cmd("SELECT dish_id, name_key FROM dish_names");
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(new DishNameEntry(reader.GetInt64(0), reader.GetString(1)));
            return names;
        }
    }

    public IReadOnlyList<DishAlias> GetDishAliases(long dishId)
    {
        lock (_gate)
        {
            var aliases = new List<DishAlias>();
            using var command = Cmd(
                "SELECT name_key, display_name FROM dish_names WHERE dish_id=@dishId AND is_primary=0 ORDER BY display_name COLLATE NOCASE",
                ("@dishId", dishId));
            using var reader = command.ExecuteReader();
            while (reader.Read()) aliases.Add(new DishAlias(reader.GetString(0), reader.GetString(1)));
            return aliases;
        }
    }

    public Dish? GetDish(long id)
    {
        lock (_gate)
        {
            string name;
            using (var command = Cmd("SELECT name FROM dishes WHERE id=@id", ("@id", id)))
            {
                var value = command.ExecuteScalar();
                if (value is null)
                {
                    return null;
                }

                name = (string)value;
            }

            var ingredients = new List<Ingredient>();
            using (var command = Cmd(
                       "SELECT product, quantity, unit FROM ingredients WHERE dish_id=@id ORDER BY position",
                       ("@id", id)))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    ingredients.Add(new Ingredient(
                        reader.GetString(0),
                        reader.IsDBNull(1) ? null : decimal.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
                        reader.IsDBNull(2) ? null : reader.GetString(2)));
                }
            }

            return new Dish(id, name, ingredients);
        }
    }

    public IReadOnlyList<DishSummary> ListDishes(string? search)
    {
        lock (_gate)
        {
            var all = new List<DishSummary>();
            using (var command = Cmd("SELECT id, name FROM dishes"))
            using (var reader = command.ExecuteReader())
                while (reader.Read()) all.Add(new DishSummary(reader.GetInt64(0), reader.GetString(1)));

            var query = string.IsNullOrWhiteSpace(search) ? "" : TextNormalizer.Normalize(search);
            return all
                .Where(dish => query.Length == 0 ||
                               TextNormalizer.Normalize(dish.Name).Contains(query, StringComparison.Ordinal))
                .OrderBy(dish => dish.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public long SaveDish(long? id, string name, IReadOnlyList<Ingredient> ingredients)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            long dishId;
            if (id is null)
            {
                Exec("INSERT INTO dishes(name) VALUES(@name)", ("@name", name));
                using var command = Cmd("SELECT last_insert_rowid()");
                dishId = (long)command.ExecuteScalar()!;
            }
            else
            {
                dishId = id.Value;
                Exec("UPDATE dishes SET name=@name WHERE id=@id", ("@name", name), ("@id", dishId));
                Exec("DELETE FROM dish_names WHERE dish_id=@id AND is_primary=1", ("@id", dishId));
                Exec("DELETE FROM ingredients WHERE dish_id=@id", ("@id", dishId));
            }

            var nameKey = TextNormalizer.Normalize(name);
            using (var command = Cmd(
                       """
                       INSERT INTO dish_names(name_key, dish_id, is_primary, display_name)
                       VALUES(@key,@dishId,1,@name)
                       ON CONFLICT(name_key) DO UPDATE SET is_primary=1, display_name=excluded.display_name
                       WHERE dish_id=excluded.dish_id
                       """,
                       ("@key", nameKey),
                       ("@dishId", dishId),
                       ("@name", name)))
            {
                if (command.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException($"Dish name '{name}' is already assigned to another dish.");
                }
            }

            for (var position = 0; position < ingredients.Count; position++)
            {
                var ingredient = ingredients[position];
                Exec(
                    "INSERT INTO ingredients(dish_id, position, product, quantity, unit) VALUES(@dishId,@position,@product,@quantity,@unit)",
                    ("@dishId", dishId),
                    ("@position", position),
                    ("@product", ingredient.Product),
                    ("@quantity", ingredient.Quantity?.ToString(CultureInfo.InvariantCulture)),
                    ("@unit", ingredient.Unit));
            }

            transaction.Commit();
            return dishId;
        }
    }

    public bool TryRenameDish(long id, string name)
    {
        var displayName = name.Trim();
        var nameKey = TextNormalizer.Normalize(displayName);
        if (nameKey.Length == 0)
        {
            return false;
        }

        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            using (var command = Cmd("SELECT 1 FROM dishes WHERE id=@id", ("@id", id)))
                if (command.ExecuteScalar() is null)
                {
                    return false;
                }

            using (var command = Cmd("SELECT dish_id FROM dish_names WHERE name_key=@key", ("@key", nameKey)))
            {
                var existingDishId = command.ExecuteScalar();
                if (existingDishId is not null &&
                    Convert.ToInt64(existingDishId, CultureInfo.InvariantCulture) != id)
                {
                    return false;
                }
            }

            Exec("UPDATE dish_names SET is_primary=0 WHERE dish_id=@id AND is_primary=1", ("@id", id));
            Exec(
                """
                INSERT INTO dish_names(name_key, dish_id, is_primary, display_name)
                VALUES(@key,@dishId,1,@displayName)
                ON CONFLICT(name_key) DO UPDATE SET is_primary=1, display_name=excluded.display_name
                WHERE dish_id=excluded.dish_id
                """,
                ("@key", nameKey),
                ("@dishId", id),
                ("@displayName", displayName));
            Exec("UPDATE dishes SET name=@name WHERE id=@id", ("@name", displayName), ("@id", id));

            transaction.Commit();
            return true;
        }
    }

    public void AddSynonym(long dishId, string synonym)
    {
        lock (_gate)
        {
            var nameKey = TextNormalizer.Normalize(synonym);
            using var command = Cmd(
                "INSERT OR IGNORE INTO dish_names(name_key, dish_id, is_primary, display_name) VALUES(@key,@dishId,0,@displayName)",
                ("@key", nameKey),
                ("@dishId", dishId),
                ("@displayName", synonym));
            command.ExecuteNonQuery();
        }
    }

    public void DeleteDish(long id)
    {
        lock (_gate) Exec("DELETE FROM dishes WHERE id=@id", ("@id", id));
    }

    public string? GetProductCategory(string product)
    {
        lock (_gate)
        {
            using var command = Cmd(
                "SELECT category FROM products WHERE name_key=@key",
                ("@key", TextNormalizer.Normalize(product)));
            return command.ExecuteScalar() as string;
        }
    }

    public void SetProductCategory(string product, string category)
    {
        lock (_gate)
        {
            UpsertProductCategory(product, category);
        }
    }

    public void SetProductCategories(IReadOnlyList<ProductCategoryAssignment> assignments)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            foreach (var assignment in assignments)
                UpsertProductCategory(assignment.Product, assignment.Category);
            transaction.Commit();
        }
    }

    private void UpsertProductCategory(string product, string category)
        => Exec(
            """
            INSERT INTO products(name_key, name, category) VALUES(@key,@name,@category)
            ON CONFLICT(name_key) DO UPDATE SET category=excluded.category
            """,
            ("@key", TextNormalizer.Normalize(product)),
            ("@name", product.Trim()),
            ("@category", category));

    public IReadOnlyList<ProductInfo> ListProducts(string? search)
    {
        lock (_gate)
        {
            var all = new List<ProductInfo>();
            using (var command = Cmd("SELECT id, name, category FROM products"))
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                    all.Add(new ProductInfo(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));

            var query = string.IsNullOrWhiteSpace(search) ? "" : TextNormalizer.Normalize(search);
            return all
                .Where(product => query.Length == 0 ||
                                 TextNormalizer.Normalize(product.Name).Contains(query, StringComparison.Ordinal))
                .OrderBy(product => product.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public ProductInfo? GetProduct(long id)
    {
        lock (_gate)
        {
            using var command = Cmd(
                "SELECT id, name, category FROM products WHERE id=@id",
                ("@id", id));
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new ProductInfo(reader.GetInt64(0), reader.GetString(1), reader.GetString(2))
                : null;
        }
    }

    public IReadOnlyList<DishSummary> GetDishesUsingProduct(long productId)
    {
        lock (_gate)
        {
            using var productCommand = Cmd("SELECT name_key FROM products WHERE id=@id", ("@id", productId));
            var nameKey = productCommand.ExecuteScalar() as string;
            if (nameKey is null)
            {
                return Array.Empty<DishSummary>();
            }

            var dishes = new Dictionary<long, DishSummary>();
            using var command = Cmd(
                "SELECT d.id, d.name, i.product FROM dishes d JOIN ingredients i ON i.dish_id=d.id ORDER BY d.name COLLATE NOCASE");
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (TextNormalizer.Normalize(reader.GetString(2)) == nameKey)
                {
                    dishes.TryAdd(reader.GetInt64(0), new DishSummary(reader.GetInt64(0), reader.GetString(1)));
                }
            }
            return dishes.Values.ToList();
        }
    }

    public bool TryRenameProduct(long id, string name)
    {
        var displayName = name.Trim();
        var nameKey = TextNormalizer.Normalize(displayName);
        if (nameKey.Length == 0)
        {
            return false;
        }

        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            string oldNameKey;
            using (var command = Cmd("SELECT name_key FROM products WHERE id=@id", ("@id", id)))
            {
                oldNameKey = command.ExecuteScalar() as string ?? "";
                if (oldNameKey.Length == 0)
                {
                    return false;
                }
            }

            using (var command = Cmd("SELECT id FROM products WHERE name_key=@key", ("@key", nameKey)))
            {
                var existingId = command.ExecuteScalar();
                if (existingId is not null && Convert.ToInt64(existingId, CultureInfo.InvariantCulture) != id)
                {
                    return false;
                }
            }

            Exec("UPDATE products SET name_key=@key, name=@name WHERE id=@id", ("@key", nameKey), ("@name", displayName), ("@id", id));
            var affectedIngredients = new List<(long DishId, int Position)>();
            using (var command = Cmd("SELECT dish_id, position, product FROM ingredients"))
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                    if (TextNormalizer.Normalize(reader.GetString(2)) == oldNameKey)
                    {
                        affectedIngredients.Add((reader.GetInt64(0), reader.GetInt32(1)));
                    }

            foreach (var ingredient in affectedIngredients)
                Exec("UPDATE ingredients SET product=@name WHERE dish_id=@dishId AND position=@position",
                    ("@name", displayName), ("@dishId", ingredient.DishId), ("@position", ingredient.Position));

            transaction.Commit();
            return true;
        }
    }

    public void DeleteProduct(long id)
    {
        lock (_gate) Exec("DELETE FROM products WHERE id=@id", ("@id", id));
    }

    public IReadOnlyList<string> GetCategoryOrder()
    {
        lock (_gate)
        {
            var categories = new List<string>();
            using var command = Cmd("SELECT name FROM categories ORDER BY position");
            using var reader = command.ExecuteReader();
            while (reader.Read()) categories.Add(reader.GetString(0));
            return categories;
        }
    }

    public void SetCategoryOrder(IReadOnlyList<string> order)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            Exec("DELETE FROM categories");
            for (var position = 0; position < order.Count; position++)
                Exec(
                    "INSERT INTO categories(position, name) VALUES(@position,@name)",
                    ("@position", position + 1),
                    ("@name", order[position]));
            transaction.Commit();
        }
    }

    public int GetPortions()
        => int.TryParse(GetSetting("portions"), out var portions) && portions > 0 ? portions : 2;

    public void SetPortions(int portions)
        => SetSetting("portions", portions.ToString(CultureInfo.InvariantCulture));

    public string? GetSetting(string key)
    {
        lock (_gate)
        {
            using var command = Cmd("SELECT v FROM settings WHERE k=@key", ("@key", key));
            return command.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (_gate)
        {
            Exec(
                "INSERT INTO settings(k, v) VALUES(@key,@value) ON CONFLICT(k) DO UPDATE SET v=excluded.v",
                ("@key", key),
                ("@value", value));
        }
    }

    public bool TryMarkUpdateProcessed(long updateId)
    {
        lock (_gate)
        {
            using var command = Cmd(
                "INSERT OR IGNORE INTO processed_updates(update_id) VALUES(@updateId)",
                ("@updateId", updateId));
            return command.ExecuteNonQuery() == 1;
        }
    }

    public bool IsUserAuthorized(long userId)
    {
        lock (_gate)
        {
            using var command = Cmd(
                "SELECT EXISTS(SELECT 1 FROM authorized_users WHERE user_id=@userId)",
                ("@userId", userId));
            return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
        }
    }

    public IReadOnlyList<long> GetAuthorizedUsers()
    {
        lock (_gate)
        {
            var userIds = new List<long>();
            using var command = Cmd("SELECT user_id FROM authorized_users ORDER BY user_id");
            using var reader = command.ExecuteReader();
            while (reader.Read()) userIds.Add(reader.GetInt64(0));
            return userIds;
        }
    }

    public bool IsEnrollmentBlocked(long userId)
    {
        lock (_gate)
        {
            using var command = Cmd(
                "SELECT EXISTS(SELECT 1 FROM pin_enrollments WHERE user_id=@userId AND blocked=1)",
                ("@userId", userId));
            return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
        }
    }

    public bool IsEnrollmentPending(long userId)
    {
        lock (_gate)
        {
            using var command = Cmd(
                "SELECT EXISTS(SELECT 1 FROM pin_enrollments WHERE user_id=@userId AND blocked=0)",
                ("@userId", userId));
            return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
        }
    }

    public void BeginEnrollment(long userId)
    {
        lock (_gate)
        {
            Exec(
                "INSERT OR IGNORE INTO pin_enrollments(user_id) VALUES(@userId)",
                ("@userId", userId));
        }
    }

    public int RecordEnrollmentFailure(long userId)
    {
        lock (_gate)
        {
            Exec(
                """
                UPDATE pin_enrollments
                SET failed_attempts=failed_attempts+1,
                    blocked=CASE WHEN failed_attempts+1 >= 3 THEN 1 ELSE blocked END
                WHERE user_id=@userId AND blocked=0
                """,
                ("@userId", userId));
            using var command = Cmd(
                "SELECT failed_attempts FROM pin_enrollments WHERE user_id=@userId",
                ("@userId", userId));
            var value = command.ExecuteScalar();
            return value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
    }

    public void RegisterUser(long userId)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            Exec("INSERT OR IGNORE INTO authorized_users(user_id) VALUES(@userId)", ("@userId", userId));
            Exec("DELETE FROM pin_enrollments WHERE user_id=@userId", ("@userId", userId));
            transaction.Commit();
        }
    }

    public string? LoadChecklist(long chatId)
    {
        lock (_gate)
        {
            using var command = Cmd("SELECT json FROM shopping_checklists WHERE chat_id=@chatId", ("@chatId", chatId));
            return command.ExecuteScalar() as string;
        }
    }

    public void SaveChecklist(long chatId, string json)
    {
        lock (_gate)
        {
            Exec(
                """
                INSERT INTO shopping_checklists(chat_id, json) VALUES(@chatId,@json)
                ON CONFLICT(chat_id) DO UPDATE SET json=excluded.json
                """,
                ("@chatId", chatId),
                ("@json", json));
        }
    }

    public void ClearChecklist(long chatId)
    {
        lock (_gate) Exec("DELETE FROM shopping_checklists WHERE chat_id=@chatId", ("@chatId", chatId));
    }

    public string? LoadSession(long chatId)
    {
        lock (_gate)
        {
            using var command = Cmd("SELECT json FROM sessions WHERE chat_id=@chatId", ("@chatId", chatId));
            return command.ExecuteScalar() as string;
        }
    }

    public void SaveSession(long chatId, string json)
    {
        lock (_gate)
        {
            Exec(
                "INSERT INTO sessions(chat_id, json) VALUES(@chatId,@json) ON CONFLICT(chat_id) DO UPDATE SET json=excluded.json",
                ("@chatId", chatId),
                ("@json", json));
        }
    }

    public void ClearSession(long chatId)
    {
        lock (_gate) Exec("DELETE FROM sessions WHERE chat_id=@chatId", ("@chatId", chatId));
    }

    public void BackupTo(string path)
    {
        lock (_gate)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            Exec("VACUUM INTO @path", ("@path", path));
        }
    }

    private void SeedCategories()
    {
        lock (_gate)
        {
            using var command = Cmd("SELECT COUNT(*) FROM categories");
            if ((long)command.ExecuteScalar()! > 0)
            {
                return;
            }
        }

        SetCategoryOrder(DefaultCategories.All);
    }

    private SqliteCommand Cmd(string sql, params (string Name, object? Value)[] parameters)
    {
        var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private void Exec(string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Cmd(sql, parameters);
        command.ExecuteNonQuery();
    }
}
