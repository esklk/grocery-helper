> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 5: Расчёт списка покупок

**Files:**
- Create: `src/GroceryHelper/Core/ShoppingListBuilder.cs`
- Test: `tests/GroceryHelper.Tests/Core/ShoppingListBuilderTests.cs`

**Interfaces:**
- Consumes: `PlannedDish`, `Dish`, `Ingredient`, `TextNormalizer`.
- Produces:
  - `record Source(string DishName,int Meals)`
  - `record Amount(decimal Quantity,string? Unit)` (Unit null = штуки)
  - `record ShoppingItem(string Product,string Category,IReadOnlyList<Amount> Totals,IReadOnlyList<Source> UnquantifiedIn)` — `Totals` пуст, если количество нигде не указано; иначе по одной записи на единицу (штуки первыми, затем единицы по алфавиту)
  - `record ShoppingList(IReadOnlyList<ShoppingItem> Items,IReadOnlyList<string> CategoryOrder)` — `CategoryOrder` уже включает «Без категории» в конце
  - `ShoppingListBuilder.Uncategorized = "Без категории"`
  - `ShoppingListBuilder.Build(IReadOnlyList<PlannedDish> plan,int portionsPerMeal,IReadOnlyList<string> categoryOrder,Func<string,string?> categoryOf) : ShoppingList`

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class ShoppingListBuilderTests
{
    private static readonly string[] Order = { "Овощи", "Молочка", "Крупы" };

    private static Dish D(string name, params Ingredient[] ings) => new(1, name, ings);

    private static string? Cat(string product) => product.ToLowerInvariant() switch
    {
        "картошка" or "помидоры" or "лук" => "Овощи",
        "молоко" => "Молочка",
        "рис" => "Крупы",
        _ => null
    };

    [Fact]
    public void Multiplies_per_portion_quantity_by_meals_and_portions()
    {
        var plan = new[] { new PlannedDish(D("Драники", new Ingredient("Картошка", 2m)), 2) };

        var list = ShoppingListBuilder.Build(plan, 2, Order, Cat);

        var item = Assert.Single(list.Items);
        Assert.Equal(new[] { new Amount(8m, null) }, item.Totals);
        Assert.Empty(item.UnquantifiedIn);
        Assert.Equal("Овощи", item.Category);
    }

    [Fact]
    public void Merges_quantified_and_unquantified_occurrences()
    {
        var plan = new[]
        {
            new PlannedDish(D("Салат", new Ingredient("Помидоры", 1m)), 3),
            new PlannedDish(D("Шакшука", new Ingredient("помидоры", null)), 2),
        };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        Assert.Equal(new[] { new Amount(6m, null) }, item.Totals);
        Assert.Equal("Помидоры", item.Product);
        Assert.Equal(new[] { new Source("Шакшука", 2) }, item.UnquantifiedIn);
    }

    [Fact]
    public void Different_units_of_one_product_are_kept_separate_pieces_first()
    {
        var plan = new[]
        {
            new PlannedDish(D("Борщ", new Ingredient("Картошка", 2m)), 1),
            new PlannedDish(D("Пюре", new Ingredient("Картошка", 250m, "г")), 2),
            new PlannedDish(D("Суп", new Ingredient("Картошка", null)), 1),
        };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        // pieces: 2*1*2 = 4; grams: 250*2*2 = 1000
        Assert.Equal(new[] { new Amount(4m, null), new Amount(1000m, "г") }, item.Totals);
        Assert.Equal(new[] { new Source("Суп", 1) }, item.UnquantifiedIn);
    }

    [Fact]
    public void Same_unit_from_several_dishes_is_summed()
    {
        var plan = new[]
        {
            new PlannedDish(D("А", new Ingredient("Рис", 100m, "г")), 1),
            new PlannedDish(D("Б", new Ingredient("Рис", 50m, "г")), 1),
        };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        Assert.Equal(new[] { new Amount(300m, "г") }, item.Totals);
    }

    [Fact]
    public void Product_without_any_quantity_has_no_totals_and_all_sources()
    {
        var plan = new[]
        {
            new PlannedDish(D("Борщ", new Ingredient("Картошка", null)), 3),
            new PlannedDish(D("Драники", new Ingredient("Картошка", null)), 2),
        };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        Assert.Empty(item.Totals);
        Assert.Equal(new[] { new Source("Борщ", 3), new Source("Драники", 2) }, item.UnquantifiedIn);
    }

    [Fact]
    public void Same_dish_twice_and_duplicate_ingredient_are_summed()
    {
        var dish = D("Суп", new Ingredient("Лук", 1m), new Ingredient("Лук", 1m));
        var plan = new[] { new PlannedDish(dish, 1), new PlannedDish(dish, 2) };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        // (1+1)*1*2 + (1+1)*2*2 = 4 + 8
        Assert.Equal(new[] { new Amount(12m, null) }, item.Totals);
    }

    [Fact]
    public void Same_dish_twice_merges_unquantified_sources()
    {
        var dish = D("Борщ", new Ingredient("Лук", null));
        var plan = new[] { new PlannedDish(dish, 1), new PlannedDish(dish, 2) };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        Assert.Equal(new[] { new Source("Борщ", 3) }, item.UnquantifiedIn);
    }

    [Fact]
    public void Items_follow_category_order_then_name_and_uncategorized_goes_last()
    {
        var plan = new[]
        {
            new PlannedDish(D("Всё",
                new Ingredient("Рис", 1m),
                new Ingredient("Неизвестное", 1m),
                new Ingredient("Молоко", 1m),
                new Ingredient("Лук", 1m),
                new Ingredient("Картошка", 1m)), 1),
        };

        var list = ShoppingListBuilder.Build(plan, 1, Order, Cat);

        Assert.Equal(new[] { "Картошка", "Лук", "Молоко", "Рис", "Неизвестное" },
            list.Items.Select(i => i.Product).ToArray());
        Assert.Equal("Без категории", list.Items[^1].Category);
        Assert.Equal(new[] { "Овощи", "Молочка", "Крупы", "Без категории" }, list.CategoryOrder);
    }

    [Fact]
    public void Empty_plan_gives_empty_list()
        => Assert.Empty(ShoppingListBuilder.Build(Array.Empty<PlannedDish>(), 2, Order, Cat).Items);
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListBuilderTests"`
Expected: ошибка компиляции.

- [ ] **Step 3: Реализовать `src/GroceryHelper/Core/ShoppingListBuilder.cs`**

```csharp
namespace GroceryHelper.Core;

public sealed record Source(string DishName, int Meals);

/// <summary>Unit null = pieces.</summary>
public sealed record Amount(decimal Quantity, string? Unit);

public sealed record ShoppingItem(
    string Product, string Category, IReadOnlyList<Amount> Totals, IReadOnlyList<Source> UnquantifiedIn);

public sealed record ShoppingList(IReadOnlyList<ShoppingItem> Items, IReadOnlyList<string> CategoryOrder);

public static class ShoppingListBuilder
{
    public const string Uncategorized = "Без категории";

    public static ShoppingList Build(
        IReadOnlyList<PlannedDish> plan,
        int portionsPerMeal,
        IReadOnlyList<string> categoryOrder,
        Func<string, string?> categoryOf)
    {
        var map = new Dictionary<string, Acc>(StringComparer.Ordinal);
        foreach (var planned in plan)
        foreach (var ing in planned.Dish.Ingredients)
        {
            var key = TextNormalizer.Normalize(ing.Product);
            if (key.Length == 0) continue;
            if (!map.TryGetValue(key, out var acc)) map[key] = acc = new Acc(ing.Product);

            if (ing.Quantity is { } q)
                acc.AddAmount(ing.Unit, q * planned.Meals * portionsPerMeal);
            else
                acc.AddSource(planned.Dish.Name, planned.Meals);
        }

        var fullOrder = categoryOrder.Append(Uncategorized).ToList();
        var items = map.Values
            .Select(a =>
            {
                var cat = categoryOf(a.Product);
                if (cat is null || !categoryOrder.Contains(cat)) cat = Uncategorized;
                return new ShoppingItem(a.Product, cat, a.Totals(), a.Sources());
            })
            .OrderBy(i => fullOrder.IndexOf(i.Category))
            .ThenBy(i => i.Product, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ShoppingList(items, fullOrder);
    }

    private sealed class Acc
    {
        // key "" = pieces
        private readonly Dictionary<string, decimal> _amounts = new();
        private readonly Dictionary<string, int> _sources = new();

        public Acc(string product) => Product = product;
        public string Product { get; }

        public void AddAmount(string? unit, decimal value)
        {
            var key = unit ?? "";
            _amounts[key] = _amounts.GetValueOrDefault(key) + value;
        }

        public void AddSource(string dish, int meals)
            => _sources[dish] = _sources.GetValueOrDefault(dish) + meals;

        public IReadOnlyList<Amount> Totals()
            => _amounts
                .OrderBy(kv => kv.Key.Length == 0 ? 0 : 1)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new Amount(kv.Value, kv.Key.Length == 0 ? null : kv.Key))
                .ToList();

        public IReadOnlyList<Source> Sources()
            => _sources.Select(kv => new Source(kv.Key, kv.Value)).ToList();
    }
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListBuilderTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: compute shopping list with per-portion quantities and units

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
