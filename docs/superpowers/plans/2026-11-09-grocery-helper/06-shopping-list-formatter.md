> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 6: Форматирование списка для Telegram

**Files:**
- Create: `src/GroceryHelper/Core/ShoppingListFormatter.cs`
- Test: `tests/GroceryHelper.Tests/Core/ShoppingListFormatterTests.cs`

**Interfaces:**
- Consumes: `ShoppingList`, `ShoppingItem`, `Source`.
- Produces: `ShoppingListFormatter.Format(ShoppingList list, int maxLen = 3500) : IReadOnlyList<string>` (HTML для `parse_mode=HTML`). Пустой список → одно сообщение `"Список пуст."`. Позиции с непустым `Totals` — основной блок по категориям (штуки как `хN`, при единственной сумме в 1 штуку без «х1»; другие единицы как `500 г`; суммы через ` + `; затем суффикс ` + ещё в: блюда`); позиции с пустым `Totals` — в `<blockquote expandable>` после заголовка «Количество не указано», строки вида `Картошка (борщ х3, драники х2)`.

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class ShoppingListFormatterTests
{
    private static readonly string[] Order = { "Овощи", "Молочка", ShoppingListBuilder.Uncategorized };

    private static ShoppingList L(params ShoppingItem[] items) => new(items, Order);

    private static ShoppingItem Q(string name, string cat, decimal total, params Source[] rest)
        => new(name, cat, new[] { new Amount(total, null) }, rest);

    private static ShoppingItem U(string name, string cat, params Source[] src)
        => new(name, cat, Array.Empty<Amount>(), src);

    [Fact]
    public void Empty_list_message()
        => Assert.Equal(new[] { "Список пуст." }, ShoppingListFormatter.Format(L()));

    [Fact]
    public void Quantified_items_grouped_by_category_in_order()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Картошка", "Овощи", 8m),
            Q("Лимон", "Овощи", 1m),
            Q("Молоко", "Молочка", 0.5m))));

        Assert.Contains("<b>Овощи</b>\nКартошка х8\nЛимон\n", text);
        Assert.Contains("Молоко х0,5", text);
        Assert.True(text.IndexOf("Овощи", StringComparison.Ordinal) < text.IndexOf("Молочка", StringComparison.Ordinal));
        Assert.DoesNotContain("х1", text);
    }

    [Fact]
    public void Item_with_both_quantity_and_unquantified_sources_shows_extra()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Помидоры", "Овощи", 6m, new Source("салат", 1), new Source("шакшука", 2)))));

        Assert.Contains("Помидоры х6 + ещё в: салат, шакшука х2", text);
    }

    [Fact]
    public void Mixed_pieces_and_units_are_joined_with_plus()
    {
        var item = new ShoppingItem("Картошка", "Овощи",
            new[] { new Amount(2m, null), new Amount(500m, "г") },
            new[] { new Source("суп", 1) });

        var text = Assert.Single(ShoppingListFormatter.Format(L(item)));

        Assert.Contains("Картошка х2 + 500 г + ещё в: суп", text);
    }

    [Fact]
    public void Single_unit_amount_is_shown_even_when_it_is_one()
    {
        var item = new ShoppingItem("Молоко", "Молочка", new[] { new Amount(1m, "л") }, Array.Empty<Source>());

        var text = Assert.Single(ShoppingListFormatter.Format(L(item)));

        Assert.Contains("Молоко 1 л", text);
    }

    [Fact]
    public void Unquantified_items_go_into_expandable_blockquote_after_heading()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Лимон", "Овощи", 2m),
            U("Картошка", "Овощи", new Source("борщ", 3), new Source("драники", 2)))));

        Assert.Contains("<b>Количество не указано</b>\n<blockquote expandable>", text);
        Assert.Contains("Картошка (борщ х3, драники х2)", text);
        Assert.True(text.IndexOf("Лимон", StringComparison.Ordinal) < text.IndexOf("Количество не указано", StringComparison.Ordinal));
    }

    [Fact]
    public void Html_special_characters_are_escaped()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Мак & сыр <3", "Овощи", 2m),
            U("Соус <острый>", "Овощи", new Source("блюдо & Ко", 2)))));

        Assert.Contains("Мак &amp; сыр &lt;3 х2", text);
        Assert.Contains("Соус &lt;острый&gt; (блюдо &amp; Ко х2)", text);
        Assert.DoesNotContain("<3", text);
    }

    [Fact]
    public void Long_list_is_split_and_blockquotes_stay_balanced()
    {
        var items = new List<ShoppingItem>();
        for (var i = 0; i < 300; i++) items.Add(Q($"Продукт номер {i}", "Овощи", 2m));
        for (var i = 0; i < 300; i++) items.Add(U($"Безымянный {i}", "Молочка", new Source("борщ", 2)));

        var messages = ShoppingListFormatter.Format(L(items.ToArray()));

        Assert.True(messages.Count > 2);
        Assert.All(messages, m =>
        {
            Assert.True(m.Length <= 4096, $"message too long: {m.Length}");
            Assert.Equal(Count(m, "<blockquote expandable>"), Count(m, "</blockquote>"));
        });
        Assert.Contains(messages, m => m.Contains("Продукт номер 299"));
        Assert.Contains(messages, m => m.Contains("Безымянный 299"));
    }

    private static int Count(string s, string needle)
    {
        var count = 0;
        for (var i = s.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = s.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListFormatterTests"`
Expected: ошибка компиляции.

- [ ] **Step 3: Реализовать `src/GroceryHelper/Core/ShoppingListFormatter.cs`**

```csharp
using System.Globalization;
using System.Net;
using System.Text;

namespace GroceryHelper.Core;

public static class ShoppingListFormatter
{
    public const int MaxMessageLength = 3500;

    public static IReadOnlyList<string> Format(ShoppingList list, int maxLen = MaxMessageLength)
    {
        if (list.Items.Count == 0) return new[] { "Список пуст." };

        var messages = new List<string>();
        var cur = new StringBuilder();

        void Flush()
        {
            var t = cur.ToString().TrimEnd();
            if (t.Length > 0) messages.Add(t);
            cur.Clear();
        }

        void Append(string block)
        {
            if (cur.Length > 0 && cur.Length + block.Length > maxLen) Flush();
            cur.Append(block);
        }

        foreach (var cat in list.CategoryOrder)
        {
            var items = list.Items.Where(i => i.Category == cat && i.Totals.Count > 0).ToList();
            if (items.Count == 0) continue;

            foreach (var block in Pack($"<b>{Esc(cat)}</b>\n", items.Select(MainLine).ToList(), maxLen))
                Append(block);
        }

        var sections = new List<string>();
        foreach (var cat in list.CategoryOrder)
        {
            var items = list.Items.Where(i => i.Category == cat && i.Totals.Count == 0).ToList();
            if (items.Count == 0) continue;

            var lines = items.Select(i =>
                $"{Esc(i.Product)} ({string.Join(", ", i.UnquantifiedIn.Select(SourceText))})").ToList();
            sections.AddRange(Pack($"<b>{Esc(cat)}</b>\n", lines, maxLen - 100));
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

            foreach (var sec in sections)
            {
                if (chunk.Length > 0 && chunk.Length + sec.Length > maxLen - 100) FlushChunk();
                chunk.Append(sec);
            }
            FlushChunk();
        }

        Flush();
        return messages;
    }

    /// <summary>Splits one category into blocks no longer than maxLen, repeating the header in each block.</summary>
    private static IEnumerable<string> Pack(string header, IReadOnlyList<string> lines, int maxLen)
    {
        var sb = new StringBuilder(header);
        var hasLine = false;
        foreach (var line in lines)
        {
            if (hasLine && sb.Length + line.Length + 2 > maxLen)
            {
                yield return sb.Append('\n').ToString();
                sb.Clear().Append(header);
                hasLine = false;
            }
            sb.Append(line).Append('\n');
            hasLine = true;
        }
        if (hasLine) yield return sb.Append('\n').ToString();
    }

    private static string MainLine(ShoppingItem i)
    {
        var sb = new StringBuilder(Esc(i.Product));
        var soleSinglePiece = i.Totals.Count == 1 && i.Totals[0] is { Unit: null, Quantity: 1m };
        if (!soleSinglePiece)
            sb.Append(' ').Append(string.Join(" + ", i.Totals.Select(AmountText)));
        if (i.UnquantifiedIn.Count > 0)
            sb.Append(" + ещё в: ").Append(string.Join(", ", i.UnquantifiedIn.Select(SourceText)));
        return sb.ToString();
    }

    private static string AmountText(Amount a)
        => a.Unit is null ? $"х{Qty(a.Quantity)}" : $"{Qty(a.Quantity)} {Esc(a.Unit)}";

    private static string SourceText(Source s)
        => s.Meals > 1 ? $"{Esc(s.DishName)} х{s.Meals}" : Esc(s.DishName);

    private static string Qty(decimal q)
        => q.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Esc(string s) => WebUtility.HtmlEncode(s);
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListFormatterTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: format shopping list for Telegram with collapsible block

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
