using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Shopping.Models;
using GroceryHelper.Core.Shopping.Services;

namespace GroceryHelper.Core.Tests.Core;

public class ShoppingListBuilderTests
{
    private static readonly string[] Order = { "Овощи", "Молочка", "Крупы" };

    private static Dish D(string name, params Ingredient[] ingredients) => new(1, name, ingredients);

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
    public void Duplicate_unquantified_ingredient_does_not_inflate_source_meals()
    {
        var dish = D("Борщ", new Ingredient("Лук", null), new Ingredient("Лук", null));
        var item = Assert.Single(ShoppingListBuilder.Build(
            new[] { new PlannedDish(dish, 2) }, 2, Order, Cat).Items);

        Assert.Equal(new[] { new Source("Борщ", 2) }, item.UnquantifiedIn);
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
            list.Items.Select(item => item.Product).ToArray());
        Assert.Equal("Без категории", list.Items[^1].Category);
        Assert.Equal(new[] { "Овощи", "Молочка", "Крупы", "Без категории" }, list.CategoryOrder);
    }

    [Fact]
    public void Empty_plan_gives_empty_list()
        => Assert.Empty(ShoppingListBuilder.Build(Array.Empty<PlannedDish>(), 2, Order, Cat).Items);

    [Fact]
    public void Uncategorized_is_always_last_in_category_order()
    {
        var list = ShoppingListBuilder.Build(
            Array.Empty<PlannedDish>(),
            2,
            new[] { ShoppingListBuilder.Uncategorized, "Овощи" },
            Cat);

        Assert.Equal(new[] { "Овощи", "Без категории" }, list.CategoryOrder);
    }
}
