using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Llm;

public class LlmResponseParserTests
{
    [Fact]
    public void Extracts_message_content()
        => Assert.Equal("привет", LlmResponseParser.ExtractContent("""{"choices":[{"message":{"content":"привет"}}]}"""));

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"error":"x"}""")]
    public void Bad_payloads_give_null(string json)
        => Assert.Null(LlmResponseParser.ExtractContent(json));

    [Fact]
    public void Cleans_fences_numbering_and_limits_lines()
    {
        var content = "```\n1. Картошка 2\n2. Лук\n```";
        Assert.Equal("Картошка 2\nЛук", LlmResponseParser.CleanIngredients(content));
    }

    [Fact]
    public void Empty_ingredients_give_null()
        => Assert.Null(LlmResponseParser.CleanIngredients("```\n```"));

    [Fact]
    public void Ingredients_are_capped_at_15_lines()
    {
        var content = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"Продукт{i}"));
        Assert.Equal(15, LlmResponseParser.CleanIngredients(content)!.Split('\n').Length);
    }

    private static readonly string[] Categories = { "Фрукты", "Овощи", "Рыба и морепродукты", "Хлеб" };

    [Theory]
    [InlineData("Овощи.", "Овощи")]
    [InlineData("  рыба и морепродукты ", "Рыба и морепродукты")]
    [InlineData("Категория: Хлеб", "Хлеб")]
    public void Picks_category_mentioned_in_answer(string answer, string expected)
        => Assert.Equal(expected, LlmResponseParser.PickCategory(answer, Categories));

    [Fact]
    public void Unknown_answer_gives_null()
        => Assert.Null(LlmResponseParser.PickCategory("Не знаю", Categories));
}
