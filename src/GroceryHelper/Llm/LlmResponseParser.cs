using System.Text.Json;
using GroceryHelper.Core;

namespace GroceryHelper.Llm;

public static class LlmResponseParser
{
    private const int MaxIngredientLines = 15;

    public static string? ExtractContent(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var choices = document.RootElement.GetProperty("choices");
            if (choices.GetArrayLength() == 0) return null;
            return choices[0].GetProperty("message").GetProperty("content").GetString();
        }
        catch (Exception exception) when (
            exception is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public static string? CleanIngredients(string content)
    {
        var withoutFences = string.Join(
            "\n",
            content.Split('\n')
                .Where(line => !line.TrimStart().StartsWith("```", StringComparison.Ordinal)));
        var ingredients = IngredientTextParser.Parse(withoutFences)
            .Take(MaxIngredientLines)
            .ToList();
        return ingredients.Count == 0 ? null : IngredientTextParser.Format(ingredients);
    }

    public static string? PickCategory(string answer, IReadOnlyList<string> categories)
    {
        var lowerAnswer = answer.ToLowerInvariant();
        return categories
            .Where(category => lowerAnswer.Contains(category.ToLowerInvariant(), StringComparison.Ordinal))
            .OrderByDescending(category => category.Length)
            .FirstOrDefault();
    }
}
