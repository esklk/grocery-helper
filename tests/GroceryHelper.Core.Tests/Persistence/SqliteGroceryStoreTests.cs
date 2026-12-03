using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Persistence;

namespace GroceryHelper.Core.Tests.Persistence;

public class SqliteGroceryStoreTests
{
    private static SqliteGroceryStore Create() => new(":memory:");

    [Fact]
    public void Default_categories_and_portions()
    {
        using var store = Create();
        Assert.Equal(DefaultCategories.All, store.GetCategoryOrder());
        Assert.Equal(18, store.GetCategoryOrder().Count);
        Assert.Equal(2, store.GetPortions());
    }

    [Fact]
    public void Save_and_get_dish_roundtrip_keeps_decimal_quantities_and_order()
    {
        using var store = Create();
        var id = store.SaveDish(null, "Паэлья с курицей", new[]
        {
            new Ingredient("Рис", null),
            new Ingredient("Бёдра", 2.5m),
            new Ingredient("Перец", 1m),
            new Ingredient("Мука", 500m, "г")
        });

        var dish = store.GetDish(id)!;

        Assert.Equal("Паэлья с курицей", dish.Name);
        Assert.Equal(new[]
        {
            new Ingredient("Рис", null),
            new Ingredient("Бёдра", 2.5m),
            new Ingredient("Перец", 1m),
            new Ingredient("Мука", 500m, "г")
        }, dish.Ingredients);
        Assert.Null(store.GetDish(9999));
    }

    [Fact]
    public void Dish_names_include_primary_name_and_synonyms_normalized()
    {
        using var store = Create();
        var id = store.SaveDish(null, "Паэлья с курицей", Array.Empty<Ingredient>());
        store.AddSynonym(id, "Паэлья!");

        var keys = store.GetDishNames().Select(name => (name.DishId, name.NameKey)).ToList();

        Assert.Contains((id, "паэлья с курицей"), keys);
        Assert.Contains((id, "паэлья"), keys);
    }

    [Fact]
    public void Dish_aliases_preserve_display_names_and_exclude_the_primary_name()
    {
        using var store = Create();
        var id = store.SaveDish(null, "Паэлья с курицей", Array.Empty<Ingredient>());
        store.AddSynonym(id, "Паэлья!");

        Assert.Equal(new[] { new DishAlias("паэлья", "Паэлья!") }, store.GetDishAliases(id));
    }

    [Fact]
    public void Rename_promotes_alias_and_preserves_old_primary_and_ingredients()
    {
        using var store = Create();
        var id = store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
        store.AddSynonym(id, "Красный суп");
        store.AddSynonym(id, "Борщик");

        Assert.True(store.TryRenameDish(id, "Красный суп"));

        Assert.Equal("Красный суп", store.GetDish(id)!.Name);
        Assert.Equal(new[] { new Ingredient("Свёкла", 1m) }, store.GetDish(id)!.Ingredients);
        Assert.Equal(
            new[] { new DishAlias("борщ", "Борщ"), new DishAlias("борщик", "Борщик") },
            store.GetDishAliases(id));
        Assert.Contains((id, "красный суп"), store.GetDishNames().Select(name => (name.DishId, name.NameKey)));
    }

    [Fact]
    public void Rename_adds_new_primary_name_and_rejects_names_owned_by_other_dishes()
    {
        using var store = Create();
        var firstId = store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
        store.AddSynonym(firstId, "Красный суп");
        var secondId = store.SaveDish(null, "Щи", Array.Empty<Ingredient>());

        Assert.True(store.TryRenameDish(firstId, "Борщ украинский"));
        Assert.False(store.TryRenameDish(firstId, "Щи"));
        Assert.False(store.TryRenameDish(firstId, " "));

        Assert.Equal("Борщ украинский", store.GetDish(firstId)!.Name);
        Assert.Equal(new[] { new Ingredient("Свёкла", 1m) }, store.GetDish(firstId)!.Ingredients);
        Assert.Contains(
            new DishAlias("борщ", "Борщ"),
            store.GetDishAliases(firstId));
        Assert.Contains(
            new DishAlias("красный суп", "Красный суп"),
            store.GetDishAliases(firstId));
        Assert.Equal("Щи", store.GetDish(secondId)!.Name);
    }

    [Fact]
    public void Updating_dish_replaces_ingredients_and_primary_name()
    {
        using var store = Create();
        var id = store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
        store.AddSynonym(id, "Красный суп");

        store.SaveDish(id, "Борщ украинский", new[] { new Ingredient("Капуста", null) });

        var dish = store.GetDish(id)!;
        Assert.Equal("Борщ украинский", dish.Name);
        Assert.Equal(new[] { new Ingredient("Капуста", null) }, dish.Ingredients);
        var keys = store.GetDishNames().Where(name => name.DishId == id).Select(name => name.NameKey).ToList();
        Assert.Contains("борщ украинский", keys);
        Assert.Contains("красный суп", keys);
        Assert.DoesNotContain("борщ", keys);
    }

    [Fact]
    public void Delete_dish_removes_names_and_ingredients()
    {
        using var store = Create();
        var id = store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });

        store.DeleteDish(id);

        Assert.Null(store.GetDish(id));
        Assert.Empty(store.GetDishNames());
    }

    [Fact]
    public void List_dishes_filters_by_normalized_substring()
    {
        using var store = Create();
        store.SaveDish(null, "Паэлья с курицей", Array.Empty<Ingredient>());
        store.SaveDish(null, "Борщ", Array.Empty<Ingredient>());

        Assert.Equal(new[] { "Паэлья с курицей" }, store.ListDishes("ПАЭЛЬЯ").Select(dish => dish.Name));
        Assert.Equal(2, store.ListDishes(null).Count);
        Assert.Empty(store.ListDishes("нету"));
    }

    [Fact]
    public void Product_category_is_case_insensitive_and_updatable()
    {
        using var store = Create();
        Assert.Null(store.GetProductCategory("Картошка"));

        store.SetProductCategory("Картошка", "Овощи");
        Assert.Equal("Овощи", store.GetProductCategory("картошка"));

        store.SetProductCategory("КАРТОШКА", "Заморозка");
        Assert.Equal("Заморозка", store.GetProductCategory("Картошка"));

        var product = Assert.Single(store.ListProducts(null));
        Assert.Equal("Картошка", product.Name);
        Assert.Equal(product, store.GetProduct(product.Id));
        Assert.Single(store.ListProducts("карт"));
    }

    [Fact]
    public void Renaming_product_updates_its_dish_ingredients_and_usage()
    {
        using var store = Create();
        var dishId = store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        store.SetProductCategory("Картошка", "Овощи");
        var product = Assert.Single(store.ListProducts(null));

        Assert.Equal(new[] { new DishSummary(dishId, "Драники") }, store.GetDishesUsingProduct(product.Id));
        Assert.True(store.TryRenameProduct(product.Id, "Картофель"));

        Assert.Equal("Картофель", store.GetProduct(product.Id)!.Name);
        Assert.Equal("Картофель", store.GetDish(dishId)!.Ingredients.Single().Product);
        Assert.Equal("Овощи", store.GetProductCategory("картофель"));
        Assert.Equal(new[] { new DishSummary(dishId, "Драники") }, store.GetDishesUsingProduct(product.Id));
    }

    [Fact]
    public void Deleting_product_keeps_dish_ingredients_but_removes_product_from_catalogue()
    {
        using var store = Create();
        var dishId = store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        store.SetProductCategory("Картошка", "Овощи");
        var product = Assert.Single(store.ListProducts(null));

        store.DeleteProduct(product.Id);

        Assert.Null(store.GetProduct(product.Id));
        Assert.Empty(store.ListProducts(null));
        Assert.Equal("Картошка", store.GetDish(dishId)!.Ingredients.Single().Product);
    }

    [Fact]
    public void Batch_product_category_updates_commit_together()
    {
        using var store = Create();

        store.SetProductCategories(new[]
        {
            new ProductCategoryAssignment("Картошка", "Овощи"),
            new ProductCategoryAssignment("Молоко", "Молочка")
        });

        Assert.Equal("Овощи", store.GetProductCategory("Картошка"));
        Assert.Equal("Молочка", store.GetProductCategory("Молоко"));
    }

    [Fact]
    public void Batch_product_category_updates_roll_back_together_on_failure()
    {
        using var store = Create();

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => store.SetProductCategories(new[]
        {
            new ProductCategoryAssignment("Картошка", "Овощи"),
            new ProductCategoryAssignment("Молоко", null!)
        }));

        Assert.Null(store.GetProductCategory("Картошка"));
        Assert.Null(store.GetProductCategory("Молоко"));
    }

    [Fact]
    public void Category_order_can_be_changed()
    {
        using var store = Create();
        var order = store.GetCategoryOrder().Reverse().ToList();

        store.SetCategoryOrder(order);

        Assert.Equal(order, store.GetCategoryOrder());
    }

    [Fact]
    public void Portions_and_settings_persist()
    {
        using var store = Create();
        store.SetPortions(3);
        store.SetSetting("x", "y");

        Assert.Equal(3, store.GetPortions());
        Assert.Equal("y", store.GetSetting("x"));
        Assert.Null(store.GetSetting("nope"));
    }

    [Fact]
    public void Update_is_processed_only_once()
    {
        using var store = Create();
        Assert.True(store.TryMarkUpdateProcessed(100));
        Assert.False(store.TryMarkUpdateProcessed(100));
        Assert.True(store.TryMarkUpdateProcessed(101));
    }

    [Fact]
    public void Pin_enrollment_persists_failures_and_authorized_users()
    {
        using var store = Create();
        store.BeginEnrollment(100);

        Assert.True(store.IsEnrollmentPending(100));
        Assert.Equal(1, store.RecordEnrollmentFailure(100));
        Assert.Equal(2, store.RecordEnrollmentFailure(100));
        Assert.Equal(3, store.RecordEnrollmentFailure(100));
        Assert.True(store.IsEnrollmentBlocked(100));
        Assert.False(store.IsEnrollmentPending(100));

        store.BeginEnrollment(101);
        store.RegisterUser(101);
        Assert.True(store.IsUserAuthorized(101));
        Assert.Equal(new[] { 101L }, store.GetAuthorizedUsers());
        Assert.False(store.IsEnrollmentPending(101));
    }

    [Fact]
    public void Session_save_load_clear()
    {
        using var store = Create();
        Assert.Null(store.LoadSession(1));

        store.SaveSession(1, "{\"a\":1}");
        store.SaveSession(1, "{\"a\":2}");
        Assert.Equal("{\"a\":2}", store.LoadSession(1));

        store.ClearSession(1);
        Assert.Null(store.LoadSession(1));
    }

    [Fact]
    public void Checklist_save_load_replace_and_clear()
    {
        using var store = Create();
        Assert.Null(store.LoadChecklist(1));

        store.SaveChecklist(1, "{\"token\":\"old\"}");
        store.SaveChecklist(1, "{\"token\":\"new\"}");
        Assert.Equal("{\"token\":\"new\"}", store.LoadChecklist(1));

        store.ClearChecklist(1);
        Assert.Null(store.LoadChecklist(1));
    }

    [Fact]
    public void Reopening_a_file_database_keeps_data_and_schema_version()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gh-reopen-{Guid.NewGuid():N}.db");
        try
        {
            using (var store = new SqliteGroceryStore(path))
                store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });

            using var reopened = new SqliteGroceryStore(path);
            Assert.Equal("Борщ", Assert.Single(reopened.ListDishes(null)).Name);
            Assert.Equal(18, reopened.GetCategoryOrder().Count);
            Assert.False(File.Exists($"{path}.bak-v{Migrations.Scripts.Count}"));
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
                File.Delete(file);
        }
    }

    [Fact]
    public void Backup_creates_a_readable_copy()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gb-backup-{Guid.NewGuid():N}.db");
        try
        {
            using (var store = new SqliteGroceryStore(":memory:"))
            {
                store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
                store.BackupTo(path);
            }

            using var copy = new SqliteGroceryStore(path);
            Assert.Equal("Борщ", Assert.Single(copy.ListDishes(null)).Name);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
