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
    public void Item_formatting_omits_category_headings_and_preserves_category_order()
    {
        var list = L(
            Q("Молоко", "Молочка", 0.5m),
            Q("Лимон", "Овощи", 1m),
            Q("Картошка", "Овощи", 8m));

        var items = ShoppingListFormatter.FormatItems(list);

        Assert.Equal(new[] { "Лимон", "Картошка х8", "Молоко х0,5" }, items);
        Assert.DoesNotContain(items, item => item.Contains("Овощи", StringComparison.Ordinal));
        Assert.DoesNotContain(items, item => item.Contains("Молочка", StringComparison.Ordinal));
    }

    [Fact]
    public void Copy_messages_wrap_checkbox_items_in_pre_and_escape_html()
    {
        var messages = ShoppingListFormatter.FormatCopyMessages(new[]
        {
            "Мак & сыр <3",
            "Соус"
        });

        Assert.Equal(
            "<pre>☐ Мак &amp; сыр &lt;3\n☐ Соус</pre>",
            Assert.Single(messages));
    }

    [Fact]
    public void Copy_messages_split_only_between_complete_items()
    {
        var messages = ShoppingListFormatter.FormatCopyMessages(new[] { "Первый", "Второй", "Третий" }, 10);

        Assert.Equal(
            new[] { "<pre>☐ Первый</pre>", "<pre>☐ Второй</pre>", "<pre>☐ Третий</pre>" },
            messages);
    }

    [Fact]
    public void Item_with_both_quantity_and_unquantified_sources_shows_extra()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Помидоры", "Овощи", 6m, new Source("салат", 1), new Source("шакшука", 2)))));

        Assert.Equal("Помидоры х6 + ещё в: салат, шакшука х2", text);
    }

    [Fact]
    public void Mixed_pieces_and_units_are_joined_with_plus()
    {
        var item = new ShoppingItem("Картошка", "Овощи",
            new[] { new Amount(2m, null), new Amount(500m, "г") },
            new[] { new Source("суп", 1) });

        var text = Assert.Single(ShoppingListFormatter.Format(L(item)));

        Assert.Equal("Картошка х2 + 500 г + ещё в: суп", text);
    }

    [Fact]
    public void Single_unit_amount_is_shown_even_when_it_is_one()
    {
        var item = new ShoppingItem("Молоко", "Молочка", new[] { new Amount(1m, "л") }, Array.Empty<Source>());

        var text = Assert.Single(ShoppingListFormatter.Format(L(item)));

        Assert.Equal("Молоко 1 л", text);
    }

    [Fact]
    public void Unquantified_items_are_flat_and_keep_their_sources()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Лимон", "Овощи", 2m),
            U("Картошка", "Овощи", new Source("борщ", 3), new Source("драники", 2)))));

        Assert.Equal("Лимон х2\nКартошка (борщ х3, драники х2)", text);
        Assert.DoesNotContain("Количество не указано", text);
        Assert.DoesNotContain("<blockquote", text);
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
    public void Long_list_is_split_without_section_names()
    {
        var items = new List<ShoppingItem>();
        for (var i = 0; i < 300; i++) items.Add(Q($"Продукт номер {i}", "Овощи", 2m));
        for (var i = 0; i < 300; i++) items.Add(U($"Безымянный {i}", "Молочка", new Source("борщ", 2)));

        var messages = ShoppingListFormatter.Format(L(items.ToArray()));

        Assert.True(messages.Count > 2);
        Assert.All(messages, message =>
        {
            Assert.True(message.Length <= 4096, $"message too long: {message.Length}");
            Assert.DoesNotContain("<b>", message);
            Assert.DoesNotContain("Количество не указано", message);
        });
        Assert.Contains(messages, message => message.Contains("Продукт номер 299"));
        Assert.Contains(messages, message => message.Contains("Безымянный 299"));
    }
}
