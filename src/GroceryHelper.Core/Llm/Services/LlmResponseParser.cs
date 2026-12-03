using System.Text.Json;
using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Parsing;

namespace GroceryHelper.Core.Llm.Services;

public static class LlmResponseParser
{
    private const int MaxIngredientLines = 15;

    public static string? ExtractContent(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var choices = document.RootElement.GetProperty("choices");
            if (choices.GetArrayLength() == 0)
            {
                return null;
            }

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

    public static IReadOnlyList<ProductCategoryAssignment>? ParseProductCategories(
        string response,
        IReadOnlyList<string> products,
        IReadOnlyList<string> categories)
    {
        var productNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var product in products)
        {
            var key = TextNormalizer.Normalize(product);
            if (key.Length == 0 || !productNames.TryAdd(key, product))
            {
                return null;
            }
        }

        var categoryNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in categories)
        {
            var canonical = category.Trim();
            if (canonical.Length == 0 || !categoryNames.TryAdd(canonical, canonical))
            {
                return null;
            }
        }

        try
        {
            using var document = JsonDocument.Parse(response);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("categories", out var entries) ||
                entries.ValueKind != JsonValueKind.Array ||
                entries.GetArrayLength() != products.Count)
            {
                return null;
            }

            var assigned = new Dictionary<string, ProductCategoryAssignment>(StringComparer.Ordinal);
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object ||
                    !entry.TryGetProperty("product", out var productElement) ||
                    productElement.ValueKind != JsonValueKind.String ||
                    !entry.TryGetProperty("category", out var categoryElement) ||
                    categoryElement.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var productKey = TextNormalizer.Normalize(productElement.GetString()!);
                var categoryValue = categoryElement.GetString()!.Trim();
                if (!productNames.TryGetValue(productKey, out var productName) ||
                    assigned.ContainsKey(productKey) ||
                    !categoryNames.TryGetValue(categoryValue, out var categoryName))
                {
                    return null;
                }

                assigned.Add(productKey, new ProductCategoryAssignment(productName, categoryName));
            }

            return assigned.Count == productNames.Count
                ? products.Select(product => assigned[TextNormalizer.Normalize(product)]).ToList()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
