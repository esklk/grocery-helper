using GroceryHelper.Core.Shopping.Models;
using GroceryHelper.Core.Shopping.Services;

namespace GroceryHelper.Core.Tests.Core;

public class ShoppingListFormatterTests
{
    [Fact]
    public void Item_formatting_omits_category_headings_and_preserves_category_order()
    {
        var list = new ShoppingList(
            new[]
            {
                new ShoppingItem("Молоко", "Молочка", new[] { new Amount(0.5m, null) }, Array.Empty<Source>()),
                new ShoppingItem("Лимон", "Овощи", new[] { new Amount(1m, null) }, Array.Empty<Source>()),
                new ShoppingItem("Картошка", "Овощи", new[] { new Amount(8m, null) }, Array.Empty<Source>())
            },
            new[] { "Овощи", "Молочка", ShoppingListBuilder.Uncategorized });

        var items = ShoppingListFormatter.FormatItems(list);

        Assert.Equal(new[] { "Лимон", "Картошка х8", "Молоко х0,5" }, items);
        Assert.DoesNotContain(items, item => item.Contains("Овощи", StringComparison.Ordinal));
        Assert.DoesNotContain(items, item => item.Contains("Молочка", StringComparison.Ordinal));
    }
}
