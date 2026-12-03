using GroceryHelper.Core.Shopping.Models;

namespace GroceryHelper.Core.Shopping.Services;

internal sealed class ShoppingListAccumulator
{
    private readonly Dictionary<string, decimal> _amounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _sources = new(StringComparer.Ordinal);

    public ShoppingListAccumulator(string product)
    {
        Product = product;
    }

    public string Product { get; }

    public void AddAmount(string? unit, decimal value)
    {
        var key = unit ?? "";
        _amounts[key] = _amounts.GetValueOrDefault(key) + value;
    }

    public void AddSource(string dish, int meals)
    {
        _sources[dish] = _sources.GetValueOrDefault(dish) + meals;
    }

    public IReadOnlyList<Amount> Totals()
        => _amounts
            .OrderBy(pair => pair.Key.Length == 0 ? 0 : 1)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new Amount(pair.Value, pair.Key.Length == 0 ? null : pair.Key))
            .ToList();

    public IReadOnlyList<Source> Sources()
        => _sources.Select(pair => new Source(pair.Key, pair.Value)).ToList();
}
