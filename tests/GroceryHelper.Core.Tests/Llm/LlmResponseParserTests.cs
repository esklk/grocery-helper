using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Llm.Services;

namespace GroceryHelper.Core.Tests.Llm;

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

    [Fact]
    public void Parses_complete_batch_and_returns_canonical_names_in_input_order()
    {
        var result = LlmResponseParser.ParseProductCategories(
            """{"categories":[{"product":"молоко","category":"молочка"},{"product":"КАРТОШКА","category":"овощи"}]}""",
            new[] { "Картошка", "Молоко" },
            new[] { "Овощи", "Молочка" });

        Assert.Equal(
            new[]
            {
                new ProductCategoryAssignment("Картошка", "Овощи"),
                new ProductCategoryAssignment("Молоко", "Молочка")
            },
            result);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"categories":[{"product":"Картошка","category":"Овощи"}]}""")]
    [InlineData("""{"categories":[{"product":"Картошка","category":"Овощи"},{"product":"картошка","category":"Хлеб"}]}""")]
    [InlineData("""{"categories":[{"product":"Картошка","category":"Неизвестно"},{"product":"Молоко","category":"Молочка"}]}""")]
    [InlineData("""{"categories":[{"product":"Картошка","category":"Овощи"},{"product":"Молоко","category":"Молочка"},{"product":"Лук","category":"Овощи"}]}""")]
    public void Invalid_batch_responses_give_null(string response)
        => Assert.Null(LlmResponseParser.ParseProductCategories(
            response,
            new[] { "Картошка", "Молоко" },
            new[] { "Овощи", "Молочка", "Хлеб" }));
}
