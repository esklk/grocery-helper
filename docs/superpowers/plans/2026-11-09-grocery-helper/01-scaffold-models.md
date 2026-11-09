> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 1: Каркас решения, модели, нормализация

**Files:**
- Create: `GroceryHelper.sln`, `.gitignore`, `src/GroceryHelper/GroceryHelper.csproj`, `src/GroceryHelper/Program.cs`, `src/GroceryHelper/Core/Models.cs`, `src/GroceryHelper/Core/TextNormalizer.cs`, `tests/GroceryHelper.Tests/Core/TextNormalizerTests.cs`

**Interfaces:**
- Produces: `TextNormalizer.Normalize(string) : string`; записи `ParsedLine(string Name,int Meals)`, `Ingredient(string Product,decimal? Quantity,string? Unit = null)`, `Dish(long Id,string Name,IReadOnlyList<Ingredient> Ingredients)`, `DishSummary(long Id,string Name)`, `DishNameEntry(long DishId,string NameKey)`, `PlannedDish(Dish Dish,int Meals)`, `ProductInfo(long Id,string Name,string Category)` в `GroceryHelper.Core`.

- [ ] **Step 1: Создать каркас**

```bash
cd /Users/Yauheni_Sakaliuk/repos/grocery-helper
dotnet new sln -n GroceryHelper
dotnet new worker -n GroceryHelper -o src/GroceryHelper -f net10.0
dotnet new xunit -n GroceryHelper.Tests -o tests/GroceryHelper.Tests -f net10.0
rm -f src/GroceryHelper/Worker.cs tests/GroceryHelper.Tests/UnitTest1.cs
dotnet sln add src/GroceryHelper tests/GroceryHelper.Tests
dotnet add tests/GroceryHelper.Tests reference src/GroceryHelper
dotnet add src/GroceryHelper package Microsoft.Data.Sqlite --version 10.*
dotnet add src/GroceryHelper package Telegram.Bot
mkdir -p src/GroceryHelper/{Core,Data,Llm,Conversation,Telegram} tests/GroceryHelper.Tests/{Support,Core,Data,Llm,Conversation}
```

- [ ] **Step 2: Заменить `src/GroceryHelper/Program.cs` заглушкой и создать `.gitignore`**

`src/GroceryHelper/Program.cs`:

```csharp
Console.WriteLine("GroceryHelper");
```

`.gitignore`:

```
bin/
obj/
*.db
data/
appsettings.Development.json
.vs/
.idea/
```

- [ ] **Step 3: Создать `src/GroceryHelper/Core/Models.cs`**

```csharp
namespace GroceryHelper.Core;

public sealed record ParsedLine(string Name, int Meals);

/// <summary>Quantity is per ONE portion; null = not specified. Unit: null = pieces, otherwise "г", "кг", "мл", "л", "уп".</summary>
public sealed record Ingredient(string Product, decimal? Quantity, string? Unit = null);

public sealed record Dish(long Id, string Name, IReadOnlyList<Ingredient> Ingredients);

public sealed record DishSummary(long Id, string Name);

/// <summary>NameKey is a normalized dish name or synonym.</summary>
public sealed record DishNameEntry(long DishId, string NameKey);

public sealed record PlannedDish(Dish Dish, int Meals);

public sealed record ProductInfo(long Id, string Name, string Category);
```

- [ ] **Step 4: Написать падающий тест `tests/GroceryHelper.Tests/Core/TextNormalizerTests.cs`**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class TextNormalizerTests
{
    [Fact]
    public void Lowercases_trims_and_strips_punctuation()
        => Assert.Equal("паэлья с курицей", TextNormalizer.Normalize("  Паэлья,  с КУРИЦЕЙ! "));

    [Fact]
    public void Replaces_yo_with_ye()
        => Assert.Equal("солено лосось", TextNormalizer.Normalize("Солёно Лосось"));

    [Fact]
    public void Keeps_digits()
        => Assert.Equal("пицца 4 сыра", TextNormalizer.Normalize("Пицца 4 сыра"));

    [Fact]
    public void Empty_and_punctuation_only_give_empty_string()
    {
        Assert.Equal("", TextNormalizer.Normalize("   "));
        Assert.Equal("", TextNormalizer.Normalize("-.,"));
    }
}
```

- [ ] **Step 5: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~TextNormalizerTests"`
Expected: ошибка компиляции — `TextNormalizer` не существует.

- [ ] **Step 6: Реализовать `src/GroceryHelper/Core/TextNormalizer.cs`**

```csharp
using System.Text;

namespace GroceryHelper.Core;

public static class TextNormalizer
{
    public static string Normalize(string input)
    {
        var sb = new StringBuilder(input.Length);
        var pendingSpace = false;
        foreach (var ch in input.ToLowerInvariant())
        {
            var c = ch == 'ё' ? 'е' : ch;
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSpace && sb.Length > 0) sb.Append(' ');
                sb.Append(c);
                pendingSpace = false;
            }
            else
            {
                pendingSpace = true;
            }
        }
        return sb.ToString();
    }
}
```

- [ ] **Step 7: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~TextNormalizerTests"`
Expected: 4 passed.

- [ ] **Step 8: Commit**

```bash
git add -A
git commit -m "chore: scaffold solution, models and text normalizer

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
