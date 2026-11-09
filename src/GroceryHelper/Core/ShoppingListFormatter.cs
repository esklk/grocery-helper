using System.Globalization;
using System.Net;
using System.Text;

namespace GroceryHelper.Core;

public static class ShoppingListFormatter
{
    public const int MaxMessageLength = 3500;

    public static IReadOnlyList<string> Format(ShoppingList list, int maxLen = MaxMessageLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLen);
        if (list.Items.Count == 0) return new[] { "Список пуст." };

        var messages = new List<string>();
        var current = new StringBuilder();

        void Flush()
        {
            var message = current.ToString().TrimEnd();
            if (message.Length > 0) messages.Add(message);
            current.Clear();
        }

        void Append(string block)
        {
            if (current.Length > 0 && current.Length + block.Length > maxLen)
                Flush();
            current.Append(block);
        }

        foreach (var category in list.CategoryOrder)
        {
            var items = list.Items
                .Where(item => item.Category == category && item.Totals.Count > 0)
                .ToList();
            if (items.Count == 0) continue;

            foreach (var block in Pack($"<b>{Esc(category)}</b>\n", items.Select(MainLine).ToList(), maxLen))
                Append(block);
        }

        var sections = new List<string>();
        foreach (var category in list.CategoryOrder)
        {
            var items = list.Items
                .Where(item => item.Category == category && item.Totals.Count == 0)
                .ToList();
            if (items.Count == 0) continue;

            var lines = items.Select(item =>
                $"{Esc(item.Product)} ({string.Join(", ", item.UnquantifiedIn.Select(SourceText))})").ToList();
            sections.AddRange(Pack($"<b>{Esc(category)}</b>\n", lines, maxLen - 100));
        }

        if (sections.Count > 0)
        {
            var chunk = new StringBuilder();
            var first = true;

            void FlushChunk()
            {
                if (chunk.Length == 0) return;
                var heading = first ? "<b>Количество не указано</b>\n" : "";
                Append(heading + "<blockquote expandable>" + chunk.ToString().TrimEnd() + "</blockquote>\n");
                chunk.Clear();
                first = false;
            }

            foreach (var section in sections)
            {
                if (chunk.Length > 0 && chunk.Length + section.Length > maxLen - 100)
                    FlushChunk();
                chunk.Append(section);
            }

            FlushChunk();
        }

        Flush();
        return messages;
    }

    private static IEnumerable<string> Pack(string header, IReadOnlyList<string> lines, int maxLen)
    {
        var builder = new StringBuilder(header);
        var hasLine = false;
        foreach (var line in lines)
        {
            if (hasLine && builder.Length + line.Length + 2 > maxLen)
            {
                yield return builder.Append('\n').ToString();
                builder.Clear().Append(header);
                hasLine = false;
            }

            builder.Append(line).Append('\n');
            hasLine = true;
        }

        if (hasLine) yield return builder.Append('\n').ToString();
    }

    private static string MainLine(ShoppingItem item)
    {
        var builder = new StringBuilder(Esc(item.Product));
        var isSinglePiece = item.Totals.Count == 1 &&
                            item.Totals[0] is { Unit: null, Quantity: 1m };
        if (!isSinglePiece)
            builder.Append(' ').Append(string.Join(" + ", item.Totals.Select(AmountText)));
        if (item.UnquantifiedIn.Count > 0)
            builder.Append(" + ещё в: ").Append(string.Join(", ", item.UnquantifiedIn.Select(SourceText)));
        return builder.ToString();
    }

    private static string AmountText(Amount amount)
        => amount.Unit is null
            ? $"х{Quantity(amount.Quantity)}"
            : $"{Quantity(amount.Quantity)} {Esc(amount.Unit)}";

    private static string SourceText(Source source)
        => source.Meals > 1 ? $"{Esc(source.DishName)} х{source.Meals}" : Esc(source.DishName);

    private static string Quantity(decimal quantity)
        => quantity.ToString("0.############################", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
