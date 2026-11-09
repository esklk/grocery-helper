> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 2: Разбор списка блюд

**Files:**
- Create: `src/GroceryHelper/Core/ListParser.cs`
- Test: `tests/GroceryHelper.Tests/Core/ListParserTests.cs`

**Interfaces:**
- Consumes: `TextNormalizer.Normalize`, `ParsedLine`.
- Produces: `ListParser.Parse(string text) : IReadOnlyList<ParsedLine>` (Name — как написал пользователь, без нумерации и множителя).

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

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
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~ListParserTests"`
Expected: ошибка компиляции — `ListParser` не существует.

- [ ] **Step 3: Реализовать `src/GroceryHelper/Core/ListParser.cs`**

```csharp
using System.Text.RegularExpressions;

namespace GroceryHelper.Core;

public static class ListParser
{
    private static readonly HashSet<string> Headers = new()
    {
        "завтрак", "обед", "ужин", "перекус", "перекусы", "полдник"
    };

    private static readonly Regex Numbering = new(
        @"^\s*(?:\d+\s*[.)]|[-–—•*])\s*", RegexOptions.Compiled);

    // х = Cyrillic "х", × = "×"
    private static readonly Regex Multiplier = new(
        @"\s+[хx×]\s*(\d+)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<ParsedLine> Parse(string text)
    {
        var result = new List<ParsedLine>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            if (Headers.Contains(TextNormalizer.Normalize(line))) continue;

            line = Numbering.Replace(line, "").Trim();
            if (line.Length == 0) continue;

            var meals = 1;
            var m = Multiplier.Match(line);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n) && n <= 99)
            {
                if (n == 0) continue;
                meals = n;
                line = line[..m.Index].Trim();
            }

            foreach (var part in line.Split('/'))
            {
                var name = part.Trim();
                if (name.Length > 0) result.Add(new ParsedLine(name, meals));
            }
        }
        return result;
    }
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~ListParserTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: parse weekly dish list

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
