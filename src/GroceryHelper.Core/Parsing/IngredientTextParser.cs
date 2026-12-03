using System.Globalization;
using System.Text.RegularExpressions;
using GroceryHelper.Core.Catalog;

namespace GroceryHelper.Core.Parsing;

public static class IngredientTextParser
{
    private static readonly Regex Bullet = new(
        @"^\s*(?:\d+\s*[.)]|[-–—•*])\s*",
        RegexOptions.Compiled);

    private static readonly Regex WithQuantity = new(
        @"^(?<name>.+?)\s+(?:[хx×]\s*)?(?<q>\d+(?:[.,]\d+)?)\s*(?<unit>кг|гр|г|мл|л|шт|уп)?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<Ingredient> Parse(string text)
    {
        var result = new List<Ingredient>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = Bullet.Replace(rawLine.Trim(), "").Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var match = WithQuantity.Match(line);
            if (match.Success &&
                decimal.TryParse(
                    match.Groups["q"].Value.Replace(',', '.'),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var quantity) &&
                quantity > 0)
            {
                result.Add(new Ingredient(
                    match.Groups["name"].Value.Trim(),
                    quantity,
                    NormalizeUnit(match.Groups["unit"].Value)));
            }
            else
            {
                result.Add(new Ingredient(line, null));
            }
        }

        return result;
    }

    public static string Format(IEnumerable<Ingredient> ingredients)
        => string.Join("\n", ingredients.Select(ingredient =>
        {
            if (ingredient.Quantity is not { } quantity)
            {
                return ingredient.Product;
            }

            var formattedQuantity = quantity.ToString("0.############################", CultureInfo.InvariantCulture);
            return ingredient.Unit is null
                ? $"{ingredient.Product} {formattedQuantity}"
                : $"{ingredient.Product} {formattedQuantity} {ingredient.Unit}";
        }));

    private static string? NormalizeUnit(string unit)
        => unit.ToLowerInvariant() switch
        {
            "" or "шт" => null,
            "гр" => "г",
            var normalized => normalized,
        };
}
