using System.Net;
using System.Text;
using GroceryHelper.Core.Shopping.Models;
using GroceryHelper.Core.Shopping.Services;

namespace GroceryHelper.Telegram.Shopping.Services;

public static class TelegramShoppingListFormatter
{
    public const int MaxMessageLength = 3500;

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
            if (item.Length > maxLen)
            {
                throw new ArgumentException("A shopping-list item exceeds the Telegram message limit.", nameof(items));
            }

            if (current.Count > 0 && currentLength + item.Length + 1 > maxLen)
            {
                Flush();
            }

            current.Add(item);
            currentLength += item.Length + (current.Count > 1 ? 1 : 0);
        }

        Flush();
        return messages;
    }

    public static IReadOnlyList<string> Format(ShoppingList list, int maxLen = MaxMessageLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLen);
        var items = ShoppingListFormatter.FormatItems(list).Select(Esc).ToList();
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

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
