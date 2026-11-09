using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class ShoppingListFormatterTests
{
    private static readonly string[] Order =
        { "Овощи", "Молочка", ShoppingListBuilder.Uncategorized };

    private static ShoppingList L(params ShoppingItem[] items) => new(items, Order);

    private static ShoppingItem Q(string name, string cat, decimal total, params Source[] rest)
        => new(name, cat, new[] { new Amount(total, null) }, rest);

    private static ShoppingItem U(string name, string cat, params Source[] sources)
        => new(name, cat, Array.Empty<Amount>(), sources);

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
        Assert.All(messages, message =>
        {
            Assert.True(message.Length <= 4096, $"message too long: {message.Length}");
            Assert.Equal(Count(message, "<blockquote expandable>"), Count(message, "</blockquote>"));
        });
        Assert.Contains(messages, message => message.Contains("Продукт номер 299"));
        Assert.Contains(messages, message => message.Contains("Безымянный 299"));
    }

    private static int Count(string value, string needle)
    {
        var count = 0;
        for (var i = value.IndexOf(needle, StringComparison.Ordinal);
             i >= 0;
             i = value.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
