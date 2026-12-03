using GroceryHelper.Core.Parsing;
using GroceryHelper.Core.Shopping.Models;

namespace GroceryHelper.Core.Shopping.Services;

public static class ShoppingListBuilder
{
    public const string Uncategorized = "Без категории";

    public static ShoppingList Build(
        IReadOnlyList<PlannedDish> plan,
        int portionsPerMeal,
        IReadOnlyList<string> categoryOrder,
        Func<string, string?> categoryOf)
    {
        var products = new Dictionary<string, ShoppingListAccumulator>(StringComparer.Ordinal);
        foreach (var plannedDish in plan)
        {
            var unquantifiedProducts = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ingredient in plannedDish.Dish.Ingredients)
            {
                var key = TextNormalizer.Normalize(ingredient.Product);
                if (key.Length == 0)
                {
                    continue;
                }

                if (!products.TryGetValue(key, out var accumulator))
                {
                    products[key] = accumulator = new ShoppingListAccumulator(ingredient.Product);
                }

                if (ingredient.Quantity is { } quantity)
                {
                    accumulator.AddAmount(ingredient.Unit, quantity * plannedDish.Meals * portionsPerMeal);
                }
                else if (unquantifiedProducts.Add(key))
                {
                    accumulator.AddSource(plannedDish.Dish.Name, plannedDish.Meals);
                }
            }
        }

        var fullOrder = categoryOrder
            .Where(category => category != Uncategorized)
            .Append(Uncategorized)
            .ToList();
        var items = products.Values
            .Select(accumulator =>
            {
                var category = categoryOf(accumulator.Product);
                if (category is null || !fullOrder.Contains(category))
                {
                    category = Uncategorized;
                }

                return new ShoppingItem(
                    accumulator.Product,
                    category,
                    accumulator.Totals(),
                    accumulator.Sources());
            })
            .OrderBy(item => fullOrder.IndexOf(item.Category))
            .ThenBy(item => item.Product, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ShoppingList(items, fullOrder);
    }
}
