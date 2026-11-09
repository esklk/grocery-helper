> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 4: Текстовый формат ингредиентов

**Files:**
- Create: `src/GroceryHelper/Core/IngredientTextParser.cs`
- Test: `tests/GroceryHelper.Tests/Core/IngredientTextParserTests.cs`

**Interfaces:**
- Consumes: `Ingredient`.
- Produces: `IngredientTextParser.Parse(string) : IReadOnlyList<Ingredient>`, `IngredientTextParser.Format(IEnumerable<Ingredient>) : string`. Формат строки: `Название`, `Название N` (штуки) или `Название N ед`, где ед ∈ {кг, гр, г, мл, л, шт, уп}. Перед числом допускается «х», разделитель дроби — запятая или точка. «гр» нормализуется в «г», «шт» — в штуки (`Unit = null`). Любой другой хвост после числа (например, «Пицца 4 сыра») остаётся частью названия.

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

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
        };
        var text = IngredientTextParser.Format(items);
        Assert.Equal("Авокадо 2\nЛимон\nМолоко 0.5 л\nМука 500 г", text);
        Assert.Equal(items, IngredientTextParser.Parse(text));
    }
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~IngredientTextParserTests"`
Expected: ошибка компиляции.

- [ ] **Step 3: Реализовать `src/GroceryHelper/Core/IngredientTextParser.cs`**

```csharp
using System.Globalization;
using System.Text.RegularExpressions;

namespace GroceryHelper.Core;

public static class IngredientTextParser
{
    private static readonly Regex Bullet = new(
        @"^\s*(?:\d+\s*[.)]|[-–—•*])\s*", RegexOptions.Compiled);

    // х = Cyrillic "х", × = "×". Order matters in the unit alternation: "гр" before "г".
    private static readonly Regex WithQuantity = new(
        @"^(?<name>.+?)\s+(?:[хx×]\s*)?(?<q>\d+(?:[.,]\d+)?)\s*(?<unit>кг|гр|г|мл|л|шт|уп)?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<Ingredient> Parse(string text)
    {
        var result = new List<Ingredient>();
        foreach (var raw in text.Split('\n'))
        {
            var line = Bullet.Replace(raw.Trim(), "").Trim();
            if (line.Length == 0) continue;

            var m = WithQuantity.Match(line);
            if (m.Success
                && decimal.TryParse(m.Groups["q"].Value.Replace(',', '.'),
                    NumberStyles.Number, CultureInfo.InvariantCulture, out var q)
                && q > 0)
            {
                result.Add(new Ingredient(m.Groups["name"].Value.Trim(), q, NormalizeUnit(m.Groups["unit"].Value)));
            }
            else
            {
                result.Add(new Ingredient(line, null));
            }
        }
        return result;
    }

    public static string Format(IEnumerable<Ingredient> ingredients)
        => string.Join("\n", ingredients.Select(i =>
        {
            if (i.Quantity is not { } q) return i.Product;
            var qty = q.ToString("0.##", CultureInfo.InvariantCulture);
            return i.Unit is null ? $"{i.Product} {qty}" : $"{i.Product} {qty} {i.Unit}";
        }));

    private static string? NormalizeUnit(string unit)
    {
        var u = unit.ToLowerInvariant();
        return u switch
        {
            "" or "шт" => null,
            "гр" => "г",
            _ => u,
        };
    }
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~IngredientTextParserTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: parse and format ingredient text with units

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
