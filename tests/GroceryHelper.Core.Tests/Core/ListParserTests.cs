using GroceryHelper.Core.Parsing;
using GroceryHelper.Core.Shopping.Models;

namespace GroceryHelper.Core.Tests.Core;

public class ListParserTests
{
    private const string Sample = """
        Завтрак
        1. Бутер с намазкой из сердца и яиц х3
        2. Шакшука с беконом и хумусом х2
        3. Гранола с молоком х2

        Обед
        1. Куриные ножки с картошкой/Франц мясо с гречкой из курицы х2
        2. Паэлья с курицей х3

        Ужин
        4. Паста с креветками х1
        """;

    [Fact]
    public void Parses_sample_list_skipping_headers_and_numbering()
    {
        var result = ListParser.Parse(Sample);

        Assert.Equal(new[]
        {
            new ParsedLine("Бутер с намазкой из сердца и яиц", 3),
            new ParsedLine("Шакшука с беконом и хумусом", 2),
            new ParsedLine("Гранола с молоком", 2),
            new ParsedLine("Куриные ножки с картошкой", 2),
            new ParsedLine("Франц мясо с гречкой из курицы", 2),
            new ParsedLine("Паэлья с курицей", 3),
            new ParsedLine("Паста с креветками", 1),
        }, result);
    }

    [Theory]
    [InlineData("Борщ х3", 3)]
    [InlineData("Борщ x3", 3)]
    [InlineData("Борщ X3", 3)]
    [InlineData("Борщ ×3", 3)]
    [InlineData("Борщ х 3", 3)]
    [InlineData("Борщх3", 3)]
    [InlineData("Борщ", 1)]
    public void Accepts_multiplier_spellings(string line, int meals)
    {
        var result = Assert.Single(ListParser.Parse(line));
        Assert.Equal("Борщ", result.Name);
        Assert.Equal(meals, result.Meals);
    }

    [Fact]
    public void Zero_multiplier_skips_the_dish()
        => Assert.Empty(ListParser.Parse("Борщ х0"));

    [Fact]
    public void Absurd_multiplier_is_not_applied_and_does_not_throw()
    {
        var result = Assert.Single(ListParser.Parse("Борщ х99999999999"));
        Assert.Equal(1, result.Meals);
        Assert.Equal("Борщ х99999999999", result.Name);
    }

    [Fact]
    public void Header_with_colon_and_bullets_are_handled()
    {
        var result = ListParser.Parse("Обед:\n- Борщ х2\n• Плов");
        Assert.Equal(new[] { new ParsedLine("Борщ", 2), new ParsedLine("Плов", 1) }, result);
    }

    [Fact]
    public void Blank_text_gives_empty_list()
        => Assert.Empty(ListParser.Parse(" \n\n "));
}
