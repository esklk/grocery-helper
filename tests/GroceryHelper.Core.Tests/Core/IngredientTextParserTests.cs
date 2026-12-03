using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Parsing;

namespace GroceryHelper.Core.Tests.Core;

public class IngredientTextParserTests
{
    [Fact]
    public void Parses_names_quantities_and_units()
    {
        var result = IngredientTextParser.Parse(
            "Куриные ножки 4\nЧеснок\nМолоко 0,5 л\n- Тортилья х6\n\n3) Лук 1.5\nМука 500г\nСахар 200 гр\nЯйца 3 шт\nПицца 4 сыра");

        Assert.Equal(new[]
        {
            new Ingredient("Куриные ножки", 4m),
            new Ingredient("Чеснок", null),
            new Ingredient("Молоко", 0.5m, "л"),
            new Ingredient("Тортилья", 6m),
            new Ingredient("Лук", 1.5m),
            new Ingredient("Мука", 500m, "г"),
            new Ingredient("Сахар", 200m, "г"),
            new Ingredient("Яйца", 3m),
            new Ingredient("Пицца 4 сыра", null),
        }, result);
    }

    [Fact]
    public void Blank_text_gives_empty_list()
        => Assert.Empty(IngredientTextParser.Parse("  \n "));

    [Fact]
    public void Format_then_parse_roundtrips()
    {
        var items = new[]
        {
            new Ingredient("Авокадо", 2m),
            new Ingredient("Лимон", null),
            new Ingredient("Молоко", 0.5m, "л"),
            new Ingredient("Мука", 500m, "г"),
            new Ingredient("Вода", 0.125m, "л"),
        };

        var text = IngredientTextParser.Format(items);
        Assert.Equal("Авокадо 2\nЛимон\nМолоко 0.5 л\nМука 500 г\nВода 0.125 л", text);
        Assert.Equal(items, IngredientTextParser.Parse(text));
    }
}
