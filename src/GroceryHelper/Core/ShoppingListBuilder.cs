namespace GroceryHelper.Core;

public sealed record Source(string DishName, int Meals);

/// <summary>Unit null = pieces.</summary>
public sealed record Amount(decimal Quantity, string? Unit);

public sealed record ShoppingItem(
    string Product,
    string Category,
    IReadOnlyList<Amount> Totals,
    IReadOnlyList<Source> UnquantifiedIn);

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
        var products = new Dictionary<string, Acc>(StringComparer.Ordinal);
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
                    products[key] = accumulator = new Acc(ingredient.Product);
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

    private sealed class Acc
    {
        private readonly Dictionary<string, decimal> _amounts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _sources = new(StringComparer.Ordinal);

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
                .OrderBy(pair => pair.Key.Length == 0 ? 0 : 1)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new Amount(pair.Value, pair.Key.Length == 0 ? null : pair.Key))
                .ToList();

        public IReadOnlyList<Source> Sources()
            => _sources.Select(pair => new Source(pair.Key, pair.Value)).ToList();
    }
}
