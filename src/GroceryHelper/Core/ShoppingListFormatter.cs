using System.Globalization;
using System.Net;
using System.Text;

namespace GroceryHelper.Core;

public static class ShoppingListFormatter
{
    public const int MaxMessageLength = 3500;

    public static IReadOnlyList<string> FormatItems(ShoppingList list)
        => OrderedItems(list).Select(FormatItem).ToList();

    public static IReadOnlyList<string> FormatCopyMessages(
        IEnumerable<string> items,
        int maxLen = MaxMessageLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLen);

        var messages = new List<string>();
        var current = new List<string>();
        var currentLength = 0;

        void Flush()
        {
            if (current.Count == 0)
            {
                return;
            }

            messages.Add($"<pre>{string.Join('\n', current.Select(Esc))}</pre>");
            current.Clear();
            currentLength = 0;
        }

        foreach (var item in items)
        {
            var line = item;
            if (line.Length > maxLen)
            {
                throw new ArgumentException("A shopping-list item exceeds the Telegram message limit.", nameof(items));
            }

            if (current.Count > 0 && currentLength + line.Length + 1 > maxLen)
            {
                Flush();
            }

            current.Add(line);
            currentLength += line.Length + (current.Count > 1 ? 1 : 0);
        }

        Flush();
        return messages;
    }

    public static IReadOnlyList<string> Format(ShoppingList list, int maxLen = MaxMessageLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLen);
        var items = OrderedItems(list).Select(FormatItemHtml).ToList();
        if (items.Count == 0)
        {
            return new[] { "Список пуст." };
        }

        var messages = new List<string>();
        var current = new StringBuilder();
        foreach (var item in items)
        {
            if (current.Length > 0 && current.Length + item.Length + 1 > maxLen)
            {
                messages.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append('\n');
            }

            current.Append(item);
        }

        if (current.Length > 0)
        {
            messages.Add(current.ToString());
        }

        return messages;
    }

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

    private static string FormatItemHtml(ShoppingItem item)
    {
        var builder = new StringBuilder(Esc(item.Product));
        var isSinglePiece = item.Totals.Count == 1 &&
                            item.Totals[0] is { Unit: null, Quantity: 1m };
        if (item.Totals.Count > 0 && !isSinglePiece)
        {
            builder.Append(' ').Append(string.Join(" + ", item.Totals.Select(AmountTextHtml)));
        }

        if (item.UnquantifiedIn.Count > 0 && item.Totals.Count > 0)
        {
            builder.Append(" + ещё в: ").Append(string.Join(", ", item.UnquantifiedIn.Select(SourceTextHtml)));
        }

        if (item.Totals.Count == 0)
        {
            builder.Append(" (").Append(string.Join(", ", item.UnquantifiedIn.Select(SourceTextHtml))).Append(')');
        }

        return builder.ToString();
    }

    private static string AmountText(Amount amount)
        => amount.Unit is null
            ? $"х{Quantity(amount.Quantity)}"
            : $"{Quantity(amount.Quantity)} {amount.Unit}";

    private static string AmountTextHtml(Amount amount)
        => amount.Unit is null
            ? $"х{Quantity(amount.Quantity)}"
            : $"{Quantity(amount.Quantity)} {Esc(amount.Unit)}";

    private static string SourceText(Source source)
        => source.Meals > 1 ? $"{source.DishName} х{source.Meals}" : source.DishName;

    private static string SourceTextHtml(Source source)
        => source.Meals > 1 ? $"{Esc(source.DishName)} х{source.Meals}" : Esc(source.DishName);

    private static string Quantity(decimal quantity)
        => quantity.ToString("0.############################", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
