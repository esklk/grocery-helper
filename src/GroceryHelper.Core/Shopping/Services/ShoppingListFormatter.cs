using System.Globalization;
using System.Text;
using GroceryHelper.Core.Shopping.Models;

namespace GroceryHelper.Core.Shopping.Services;

public static class ShoppingListFormatter
{
    public static IReadOnlyList<string> FormatItems(ShoppingList list)
        => OrderedItems(list).Select(FormatItem).ToList();

    private static IEnumerable<ShoppingItem> OrderedItems(ShoppingList list)
        => list.CategoryOrder.SelectMany(category =>
            list.Items.Where(item => item.Category == category));

    private static string FormatItem(ShoppingItem item)
    {
        var builder = new StringBuilder(item.Product);
        var isSinglePiece = item.Totals.Count == 1 &&
                            item.Totals[0] is { Unit: null, Quantity: 1m };
        if (item.Totals.Count > 0 && !isSinglePiece)
        {
            builder.Append(' ').Append(string.Join(" + ", item.Totals.Select(AmountText)));
        }

        if (item.UnquantifiedIn.Count > 0 && item.Totals.Count > 0)
        {
            builder.Append(" + ещё в: ").Append(string.Join(", ", item.UnquantifiedIn.Select(SourceText)));
        }

        if (item.Totals.Count == 0)
        {
            builder.Append(" (").Append(string.Join(", ", item.UnquantifiedIn.Select(SourceText))).Append(')');
        }

        return builder.ToString();
    }

    private static string AmountText(Amount amount)
        => amount.Unit is null
            ? $"х{Quantity(amount.Quantity)}"
            : $"{Quantity(amount.Quantity)} {amount.Unit}";

    private static string SourceText(Source source)
        => source.Meals > 1 ? $"{source.DishName} х{source.Meals}" : source.DishName;

    private static string Quantity(decimal quantity)
        => quantity.ToString("0.############################", CultureInfo.InvariantCulture).Replace('.', ',');
}
