# Grocery Helper Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Telegram-бот, который принимает недельный список блюд, ищет их в базе «блюдо → продукты» и присылает список покупок, отсортированный по порядку обхода магазина.

**Architecture:** Один .NET 10 Worker-процесс. Чистая логика (разбор списка, сопоставление блюд, расчёт, форматирование) лежит в `Core/` без зависимостей от сети. Данные в SQLite (`Data/`), LLM и Telegram скрыты за интерфейсами (`Llm/`, `Conversation/IMessenger`). Бот работает через long polling (`GetUpdates`), состояние диалога хранится в SQLite. Контейнеризуется Docker-ом.

**Tech Stack:** .NET 10, C#, Microsoft.Data.Sqlite (чистый SQL, без ORM), Telegram.Bot, xUnit, Docker.

**Spec:** `docs/superpowers/specs/2026-11-09-grocery-helper-design.md`

## Global Constraints

- Целевой фреймворк `net10.0` (LTS); на машине установлен SDK 10 (Docker локально не установлен).
- Итог по продукту = количество в рецепте (на 1 порцию) × приёмы пищи («х N») × порции на приём (по умолчанию 2).
- Количество у ингредиента необязательное. Единицы измерения в v1 **не хранятся**: количество — просто число (единицу при желании пишут в название продукта). Это сознательное отступление от строки «единица измерения» в спеке (YAGNI); спека правится в Task 1.
- «/» в строке списка блюд разделяет отдельные блюда; множитель «х N» в конце строки относится ко всем частям.
- Множитель принимается в написаниях «х» (кириллица), «x», «×», с пробелом и без; без множителя = 1.
- Порядок категорий (по умолчанию, настраивается): Фрукты, Овощи, Полуфабрикаты, Молочка, Печенье и вафли, Сыры, Копчёности, Рыба и морепродукты, Свежее мясо и птица, Заморозка, Специи, соль, сахар, мука, Хлеб, Яйца, Консервы и закатки, Сухие завтраки и гранола, Крупы, Детский раздел, Напитки и алкоголь. Продукты без категории — в конце, в группе «Без категории».
- Свёрнутый блок: Telegram HTML `<blockquote expandable>`; заголовок «Количество не указано».
- Сообщение Telegram не длиннее 4096 символов; форматтер делит на сообщения по ≤3500.
- Сопоставление блюд без LLM. LLM только предлагает черновик ингредиентов и категорию для нового продукта; без LLM бот полностью работает.
- Хранилище: SQLite, `journal_mode=DELETE` (не WAL: том может быть сетевым).
- Доступ только у Telegram ID из `Telegram:AllowedUserIds`; остальным бот не отвечает.
- Идентификатор апдейта Telegram запоминается; повторная доставка не обрабатывается.
- Все пользовательские тексты бота — на русском. Буква «х» множителя везде кириллическая (U+0445).
- Коммиты — в ветку `main`, сообщения на английском, оканчиваются строкой `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.

## Review Focus

- Список покупок длиннее 4096 символов: должен делиться на несколько сообщений без обрыва `<blockquote>` (тест в Task 6).
- Множитель «х0» (блюдо пропускается) и огромный «х99999999999» (не падение; множитель не применяется) (тесты в Task 2).
- Спецсимволы HTML (`&`, `<`) в названиях блюд и продуктов: экранируются (тест в Task 6).
- Один продукт дважды в одном блюде и одно блюдо дважды в списке: количества суммируются, источники сливаются (тест в Task 5).
- Повторная доставка того же апдейта после перезапуска: не обрабатывается дважды (тест в Task 7).
- Любое «не список» сообщение («привет») создаёт запрос «Новое блюдо»; кнопка «Пропустить» и `/cancel` должны выводить из него без последствий (тесты в Task 9, 10).
- Недоступность LLM (null) на любом шаге не ломает диалог (тест в Task 9).
- Сообщение от пользователя не из белого списка: игнорируется (тест в Task 11).

---

## File Structure

```
GroceryHelper.sln
.gitignore  .dockerignore  Dockerfile  README.md
src/GroceryHelper/
  GroceryHelper.csproj
  Program.cs                      хост, DI, конфигурация
  appsettings.json
  Core/
    Models.cs                     записи: ParsedLine, Ingredient, Dish, ...
    TextNormalizer.cs             нормализация названий
    ListParser.cs                 разбор списка блюд
    IngredientTextParser.cs       разбор/формат текста ингредиентов
    DishMatcher.cs                точное/похожее совпадение
    ShoppingListBuilder.cs        расчёт итогового списка
    ShoppingListFormatter.cs      Telegram-HTML, деление на сообщения
  Data/
    DefaultCategories.cs
    IGroceryStore.cs
    SqliteGroceryStore.cs
  Llm/
    ILlmClient.cs                 + NullLlmClient
    LlmOptions.cs
    LlmResponseParser.cs
    OpenAiCompatibleLlmClient.cs
  Conversation/
    IMessenger.cs                 + Button, Buttons
    Session.cs                    + SessionStorage
    ConversationEngine.cs         диалог со списком блюд
    CommandHandler.cs             команды и кнопки управления базой
    BackupRunner.cs
    BotController.cs              маршрутизация текст/кнопка
  Telegram/
    TelegramOptions.cs
    TelegramMessenger.cs
    BotService.cs                 long polling
    BackupService.cs              еженедельная копия
tests/GroceryHelper.Tests/
  Support/Fakes.cs
  Core/*Tests.cs  Data/*Tests.cs  Llm/*Tests.cs  Conversation/*Tests.cs
```

---

### Task 1: Каркас решения, модели, нормализация

**Files:**
- Create: `GroceryHelper.sln`, `.gitignore`, `src/GroceryHelper/GroceryHelper.csproj`, `src/GroceryHelper/Program.cs`, `src/GroceryHelper/Core/Models.cs`, `src/GroceryHelper/Core/TextNormalizer.cs`, `tests/GroceryHelper.Tests/Core/TextNormalizerTests.cs`
- Modify: `docs/superpowers/specs/2026-11-09-grocery-helper-design.md` (строка про единицу измерения)

**Interfaces:**
- Produces: `TextNormalizer.Normalize(string) : string`; записи `ParsedLine(string Name,int Meals)`, `Ingredient(string Product,decimal? Quantity)`, `Dish(long Id,string Name,IReadOnlyList<Ingredient> Ingredients)`, `DishSummary(long Id,string Name)`, `DishNameEntry(long DishId,string NameKey)`, `PlannedDish(Dish Dish,int Meals)`, `ProductInfo(long Id,string Name,string Category)` в `GroceryHelper.Core`.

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

/// <summary>Quantity is per ONE portion (one person); null = not specified.</summary>
public sealed record Ingredient(string Product, decimal? Quantity);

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

- [ ] **Step 8: Поправить спеку**

В `docs/superpowers/specs/2026-11-09-grocery-helper-design.md` заменить строку
`- **Продукт:** название, категория, единица измерения («шт», «г» или без единицы).`
на
`- **Продукт:** название, категория. Единица измерения в v1 не хранится: количество — просто число (единицу при необходимости пишут в название продукта).`

- [ ] **Step 9: Commit**

```bash
git add -A
git commit -m "chore: scaffold solution, models and text normalizer

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 2: Разбор списка блюд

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

---

### Task 3: Сопоставление блюд

**Files:**
- Create: `src/GroceryHelper/Core/DishMatcher.cs`
- Test: `tests/GroceryHelper.Tests/Core/DishMatcherTests.cs`

**Interfaces:**
- Consumes: `TextNormalizer`, `DishNameEntry`.
- Produces: `enum MatchKind { Exact, Suggest, None }`, `record MatchCandidate(long DishId,double Score)`, `record MatchResult(MatchKind Kind, IReadOnlyList<MatchCandidate> Candidates)`, `DishMatcher.Match(string rawName, IReadOnlyList<DishNameEntry> names) : MatchResult`, `DishMatcher.Similarity(string a,string b) : double`. Для `Suggest` кандидатов 1–3, по убыванию; для `Exact` один кандидат со Score 1.

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class DishMatcherTests
{
    private static readonly IReadOnlyList<DishNameEntry> Names = new[]
    {
        new DishNameEntry(1, "паэлья с курицей и овощами"),
        new DishNameEntry(1, "паэлья"),
        new DishNameEntry(2, "паста с лососем и творожным сыром"),
        new DishNameEntry(3, "борщ"),
    };

    [Fact]
    public void Exact_match_ignores_case_and_punctuation()
    {
        var r = DishMatcher.Match("  Борщ! ", Names);
        Assert.Equal(MatchKind.Exact, r.Kind);
        Assert.Equal(3, r.Candidates[0].DishId);
    }

    [Fact]
    public void Exact_match_works_through_synonym()
    {
        var r = DishMatcher.Match("Паэлья", Names);
        Assert.Equal(MatchKind.Exact, r.Kind);
        Assert.Equal(1, r.Candidates[0].DishId);
    }

    [Fact]
    public void Similar_name_is_suggested_best_first()
    {
        var r = DishMatcher.Match("Паэлья с курицей", Names);
        Assert.Equal(MatchKind.Suggest, r.Kind);
        Assert.Equal(1, r.Candidates[0].DishId);
        Assert.True(r.Candidates.Count <= 3);
    }

    [Fact]
    public void Candidates_are_unique_per_dish()
    {
        var r = DishMatcher.Match("Паэлья с курицей", Names);
        Assert.Equal(r.Candidates.Count, r.Candidates.Select(c => c.DishId).Distinct().Count());
    }

    [Fact]
    public void Unrelated_name_gives_none()
    {
        var r = DishMatcher.Match("Онигири с авокадо", new[] { new DishNameEntry(3, "борщ") });
        Assert.Equal(MatchKind.None, r.Kind);
        Assert.Empty(r.Candidates);
    }

    [Fact]
    public void Empty_dictionary_gives_none()
        => Assert.Equal(MatchKind.None, DishMatcher.Match("Борщ", Array.Empty<DishNameEntry>()).Kind);

    [Fact]
    public void Similarity_bounds()
    {
        Assert.Equal(1.0, DishMatcher.Similarity("борщ", "борщ"));
        Assert.Equal(0.0, DishMatcher.Similarity("борщ", "плов"));
        Assert.Equal(0.0, DishMatcher.Similarity("а", "б"));
    }
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~DishMatcherTests"`
Expected: ошибка компиляции — `DishMatcher` не существует.

- [ ] **Step 3: Реализовать `src/GroceryHelper/Core/DishMatcher.cs`**

```csharp
namespace GroceryHelper.Core;

public enum MatchKind { Exact, Suggest, None }

public sealed record MatchCandidate(long DishId, double Score);

public sealed record MatchResult(MatchKind Kind, IReadOnlyList<MatchCandidate> Candidates);

public static class DishMatcher
{
    public const double SuggestThreshold = 0.35;
    public const int MaxCandidates = 3;

    public static MatchResult Match(string rawName, IReadOnlyList<DishNameEntry> names)
    {
        var key = TextNormalizer.Normalize(rawName);

        var exact = names.FirstOrDefault(n => n.NameKey == key);
        if (exact is not null)
            return new MatchResult(MatchKind.Exact, new[] { new MatchCandidate(exact.DishId, 1.0) });

        var candidates = names
            .GroupBy(n => n.DishId)
            .Select(g => new MatchCandidate(g.Key, g.Max(n => Similarity(key, n.NameKey))))
            .Where(c => c.Score >= SuggestThreshold)
            .OrderByDescending(c => c.Score)
            .Take(MaxCandidates)
            .ToList();

        return candidates.Count == 0
            ? new MatchResult(MatchKind.None, candidates)
            : new MatchResult(MatchKind.Suggest, candidates);
    }

    /// <summary>Dice coefficient over character bigrams, 0..1.</summary>
    public static double Similarity(string a, string b)
    {
        if (a == b) return 1.0;
        if (a.Length < 2 || b.Length < 2) return 0.0;
        var ba = Bigrams(a);
        var bb = Bigrams(b);
        var common = 0;
        foreach (var (gram, count) in ba)
            if (bb.TryGetValue(gram, out var other)) common += Math.Min(count, other);
        return 2.0 * common / ((a.Length - 1) + (b.Length - 1));
    }

    private static Dictionary<string, int> Bigrams(string s)
    {
        var d = new Dictionary<string, int>();
        for (var i = 0; i < s.Length - 1; i++)
        {
            var g = s.Substring(i, 2);
            d[g] = d.GetValueOrDefault(g) + 1;
        }
        return d;
    }
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~DishMatcherTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: match dish names exactly and by similarity

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 4: Текстовый формат ингредиентов

**Files:**
- Create: `src/GroceryHelper/Core/IngredientTextParser.cs`
- Test: `tests/GroceryHelper.Tests/Core/IngredientTextParserTests.cs`

**Interfaces:**
- Consumes: `Ingredient`.
- Produces: `IngredientTextParser.Parse(string) : IReadOnlyList<Ingredient>`, `IngredientTextParser.Format(IEnumerable<Ingredient>) : string`. Формат строки: `Название` или `Название N` (N — число, допускается «х» перед ним и запятая как разделитель).

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class IngredientTextParserTests
{
    [Fact]
    public void Parses_names_with_and_without_quantity()
    {
        var result = IngredientTextParser.Parse("Куриные ножки 4\nЧеснок\nМолоко 0,5\n- Тортилья х6\n\n3) Лук 1.5");

        Assert.Equal(new[]
        {
            new Ingredient("Куриные ножки", 4m),
            new Ingredient("Чеснок", null),
            new Ingredient("Молоко", 0.5m),
            new Ingredient("Тортилья", 6m),
            new Ingredient("Лук", 1.5m),
        }, result);
    }

    [Fact]
    public void Blank_text_gives_empty_list()
        => Assert.Empty(IngredientTextParser.Parse("  \n "));

    [Fact]
    public void Format_then_parse_roundtrips()
    {
        var items = new[] { new Ingredient("Авокадо", 2m), new Ingredient("Лимон", null), new Ingredient("Молоко", 0.5m) };
        var text = IngredientTextParser.Format(items);
        Assert.Equal("Авокадо 2\nЛимон\nМолоко 0.5", text);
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

    private static readonly Regex WithQuantity = new(
        @"^(?<name>.+?)\s+(?:[хx×]\s*)?(?<q>\d+(?:[.,]\d+)?)\s*$",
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
                result.Add(new Ingredient(m.Groups["name"].Value.Trim(), q));
            }
            else
            {
                result.Add(new Ingredient(line, null));
            }
        }
        return result;
    }

    public static string Format(IEnumerable<Ingredient> ingredients)
        => string.Join("\n", ingredients.Select(i => i.Quantity is { } q
            ? $"{i.Product} {q.ToString("0.##", CultureInfo.InvariantCulture)}"
            : i.Product));
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~IngredientTextParserTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: parse and format ingredient text

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 5: Расчёт списка покупок

**Files:**
- Create: `src/GroceryHelper/Core/ShoppingListBuilder.cs`
- Test: `tests/GroceryHelper.Tests/Core/ShoppingListBuilderTests.cs`

**Interfaces:**
- Consumes: `PlannedDish`, `Dish`, `Ingredient`, `TextNormalizer`.
- Produces:
  - `record Source(string DishName,int Meals)`
  - `record ShoppingItem(string Product,string Category,decimal? Total,IReadOnlyList<Source> UnquantifiedIn)`
  - `record ShoppingList(IReadOnlyList<ShoppingItem> Items,IReadOnlyList<string> CategoryOrder)` — `CategoryOrder` уже включает «Без категории» в конце
  - `ShoppingListBuilder.Uncategorized = "Без категории"`
  - `ShoppingListBuilder.Build(IReadOnlyList<PlannedDish> plan,int portionsPerMeal,IReadOnlyList<string> categoryOrder,Func<string,string?> categoryOf) : ShoppingList`

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class ShoppingListBuilderTests
{
    private static readonly string[] Order = { "Овощи", "Молочка", "Крупы" };

    private static Dish D(string name, params Ingredient[] ings) => new(1, name, ings);

    private static string? Cat(string product) => product.ToLowerInvariant() switch
    {
        "картошка" or "помидоры" or "лук" => "Овощи",
        "молоко" => "Молочка",
        "рис" => "Крупы",
        _ => null
    };

    [Fact]
    public void Multiplies_per_portion_quantity_by_meals_and_portions()
    {
        var plan = new[] { new PlannedDish(D("Драники", new Ingredient("Картошка", 2m)), 2) };

        var list = ShoppingListBuilder.Build(plan, 2, Order, Cat);

        var item = Assert.Single(list.Items);
        Assert.Equal(8m, item.Total);
        Assert.Empty(item.UnquantifiedIn);
        Assert.Equal("Овощи", item.Category);
    }

    [Fact]
    public void Merges_quantified_and_unquantified_occurrences()
    {
        var plan = new[]
        {
            new PlannedDish(D("Салат", new Ingredient("Помидоры", 1m)), 3),
            new PlannedDish(D("Шакшука", new Ingredient("помидоры", null)), 2),
        };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        Assert.Equal(6m, item.Total);
        Assert.Equal("Помидоры", item.Product);
        Assert.Equal(new[] { new Source("Шакшука", 2) }, item.UnquantifiedIn);
    }

    [Fact]
    public void Product_without_any_quantity_has_null_total_and_all_sources()
    {
        var plan = new[]
        {
            new PlannedDish(D("Борщ", new Ingredient("Картошка", null)), 3),
            new PlannedDish(D("Драники", new Ingredient("Картошка", null)), 2),
        };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        Assert.Null(item.Total);
        Assert.Equal(new[] { new Source("Борщ", 3), new Source("Драники", 2) }, item.UnquantifiedIn);
    }

    [Fact]
    public void Same_dish_twice_and_duplicate_ingredient_are_summed()
    {
        var dish = D("Суп", new Ingredient("Лук", 1m), new Ingredient("Лук", 1m));
        var plan = new[] { new PlannedDish(dish, 1), new PlannedDish(dish, 2) };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        // (1+1)*1*2 + (1+1)*2*2 = 4 + 8
        Assert.Equal(12m, item.Total);
    }

    [Fact]
    public void Same_dish_twice_merges_unquantified_sources()
    {
        var dish = D("Борщ", new Ingredient("Лук", null));
        var plan = new[] { new PlannedDish(dish, 1), new PlannedDish(dish, 2) };

        var item = Assert.Single(ShoppingListBuilder.Build(plan, 2, Order, Cat).Items);

        Assert.Equal(new[] { new Source("Борщ", 3) }, item.UnquantifiedIn);
    }

    [Fact]
    public void Items_follow_category_order_then_name_and_uncategorized_goes_last()
    {
        var plan = new[]
        {
            new PlannedDish(D("Всё",
                new Ingredient("Рис", 1m),
                new Ingredient("Неизвестное", 1m),
                new Ingredient("Молоко", 1m),
                new Ingredient("Лук", 1m),
                new Ingredient("Картошка", 1m)), 1),
        };

        var list = ShoppingListBuilder.Build(plan, 1, Order, Cat);

        Assert.Equal(new[] { "Картошка", "Лук", "Молоко", "Рис", "Неизвестное" },
            list.Items.Select(i => i.Product).ToArray());
        Assert.Equal("Без категории", list.Items[^1].Category);
        Assert.Equal(new[] { "Овощи", "Молочка", "Крупы", "Без категории" }, list.CategoryOrder);
    }

    [Fact]
    public void Empty_plan_gives_empty_list()
        => Assert.Empty(ShoppingListBuilder.Build(Array.Empty<PlannedDish>(), 2, Order, Cat).Items);
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListBuilderTests"`
Expected: ошибка компиляции.

- [ ] **Step 3: Реализовать `src/GroceryHelper/Core/ShoppingListBuilder.cs`**

```csharp
namespace GroceryHelper.Core;

public sealed record Source(string DishName, int Meals);

public sealed record ShoppingItem(
    string Product, string Category, decimal? Total, IReadOnlyList<Source> UnquantifiedIn);

public sealed record ShoppingList(IReadOnlyList<ShoppingItem> Items, IReadOnlyList<string> CategoryOrder);

public static class ShoppingListBuilder
{
    public const string Uncategorized = "Без категории";

    public static ShoppingList Build(
        IReadOnlyList<PlannedDish> plan,
        int portionsPerMeal,
        IReadOnlyList<string> categoryOrder,
        Func<string, string?> categoryOf)
    {
        var map = new Dictionary<string, Acc>(StringComparer.Ordinal);
        foreach (var planned in plan)
        foreach (var ing in planned.Dish.Ingredients)
        {
            var key = TextNormalizer.Normalize(ing.Product);
            if (key.Length == 0) continue;
            if (!map.TryGetValue(key, out var acc)) map[key] = acc = new Acc(ing.Product);

            if (ing.Quantity is { } q)
                acc.Total = (acc.Total ?? 0m) + q * planned.Meals * portionsPerMeal;
            else
                acc.AddSource(planned.Dish.Name, planned.Meals);
        }

        var fullOrder = categoryOrder.Append(Uncategorized).ToList();
        var items = map.Values
            .Select(a =>
            {
                var cat = categoryOf(a.Product);
                if (cat is null || !categoryOrder.Contains(cat)) cat = Uncategorized;
                return new ShoppingItem(a.Product, cat, a.Total, a.Sources());
            })
            .OrderBy(i => fullOrder.IndexOf(i.Category))
            .ThenBy(i => i.Product, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ShoppingList(items, fullOrder);
    }

    private sealed class Acc
    {
        private readonly Dictionary<string, int> _sources = new();
        public Acc(string product) => Product = product;
        public string Product { get; }
        public decimal? Total { get; set; }

        public void AddSource(string dish, int meals)
            => _sources[dish] = _sources.GetValueOrDefault(dish) + meals;

        public IReadOnlyList<Source> Sources()
            => _sources.Select(kv => new Source(kv.Key, kv.Value)).ToList();
    }
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListBuilderTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: compute shopping list with per-portion quantities

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 6: Форматирование списка для Telegram

**Files:**
- Create: `src/GroceryHelper/Core/ShoppingListFormatter.cs`
- Test: `tests/GroceryHelper.Tests/Core/ShoppingListFormatterTests.cs`

**Interfaces:**
- Consumes: `ShoppingList`, `ShoppingItem`, `Source`.
- Produces: `ShoppingListFormatter.Format(ShoppingList list, int maxLen = 3500) : IReadOnlyList<string>` (HTML для `parse_mode=HTML`). Пустой список → одно сообщение `"Список пуст."`. Позиции с `Total` — основной блок по категориям (`Название хN`, при N=1 без «х1», с суффиксом ` + ещё в: блюда`); позиции без `Total` — в `<blockquote expandable>` после заголовка «Количество не указано», строки вида `Картошка (борщ х3, драники х2)`.

- [ ] **Step 1: Написать падающие тесты**

```csharp
using GroceryHelper.Core;

namespace GroceryHelper.Tests.Core;

public class ShoppingListFormatterTests
{
    private static readonly string[] Order = { "Овощи", "Молочка", ShoppingListBuilder.Uncategorized };

    private static ShoppingList L(params ShoppingItem[] items) => new(items, Order);

    private static ShoppingItem Q(string name, string cat, decimal total, params Source[] rest)
        => new(name, cat, total, rest);

    private static ShoppingItem U(string name, string cat, params Source[] src)
        => new(name, cat, null, src);

    [Fact]
    public void Empty_list_message()
        => Assert.Equal(new[] { "Список пуст." }, ShoppingListFormatter.Format(L()));

    [Fact]
    public void Quantified_items_grouped_by_category_in_order()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Картошка", "Овощи", 8m),
            Q("Лимон", "Овощи", 1m),
            Q("Молоко", "Молочка", 0.5m))));

        Assert.Contains("<b>Овощи</b>\nКартошка х8\nЛимон\n", text);
        Assert.Contains("Молоко х0,5", text);
        Assert.True(text.IndexOf("Овощи", StringComparison.Ordinal) < text.IndexOf("Молочка", StringComparison.Ordinal));
        Assert.DoesNotContain("х1", text);
    }

    [Fact]
    public void Item_with_both_quantity_and_unquantified_sources_shows_extra()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Помидоры", "Овощи", 6m, new Source("салат", 1), new Source("шакшука", 2)))));

        Assert.Contains("Помидоры х6 + ещё в: салат, шакшука х2", text);
    }

    [Fact]
    public void Unquantified_items_go_into_expandable_blockquote_after_heading()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Лимон", "Овощи", 2m),
            U("Картошка", "Овощи", new Source("борщ", 3), new Source("драники", 2)))));

        Assert.Contains("<b>Количество не указано</b>\n<blockquote expandable>", text);
        Assert.Contains("Картошка (борщ х3, драники х2)", text);
        Assert.True(text.IndexOf("Лимон", StringComparison.Ordinal) < text.IndexOf("Количество не указано", StringComparison.Ordinal));
    }

    [Fact]
    public void Html_special_characters_are_escaped()
    {
        var text = Assert.Single(ShoppingListFormatter.Format(L(
            Q("Мак & сыр <3", "Овощи", 2m),
            U("Соус <острый>", "Овощи", new Source("блюдо & Ко", 2)))));

        Assert.Contains("Мак &amp; сыр &lt;3 х2", text);
        Assert.Contains("Соус &lt;острый&gt; (блюдо &amp; Ко х2)", text);
        Assert.DoesNotContain("<3", text);
    }

    [Fact]
    public void Long_list_is_split_and_blockquotes_stay_balanced()
    {
        var items = new List<ShoppingItem>();
        for (var i = 0; i < 300; i++) items.Add(Q($"Продукт номер {i}", "Овощи", 2m));
        for (var i = 0; i < 300; i++) items.Add(U($"Безымянный {i}", "Молочка", new Source("борщ", 2)));

        var messages = ShoppingListFormatter.Format(L(items.ToArray()));

        Assert.True(messages.Count > 2);
        Assert.All(messages, m =>
        {
            Assert.True(m.Length <= 4096, $"message too long: {m.Length}");
            Assert.Equal(Count(m, "<blockquote expandable>"), Count(m, "</blockquote>"));
        });
        Assert.Contains(messages, m => m.Contains("Продукт номер 299"));
        Assert.Contains(messages, m => m.Contains("Безымянный 299"));
    }

    private static int Count(string s, string needle)
    {
        var count = 0;
        for (var i = s.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = s.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListFormatterTests"`
Expected: ошибка компиляции.

- [ ] **Step 3: Реализовать `src/GroceryHelper/Core/ShoppingListFormatter.cs`**

```csharp
using System.Globalization;
using System.Net;
using System.Text;

namespace GroceryHelper.Core;

public static class ShoppingListFormatter
{
    public const int MaxMessageLength = 3500;

    public static IReadOnlyList<string> Format(ShoppingList list, int maxLen = MaxMessageLength)
    {
        if (list.Items.Count == 0) return new[] { "Список пуст." };

        var messages = new List<string>();
        var cur = new StringBuilder();

        void Flush()
        {
            var t = cur.ToString().TrimEnd();
            if (t.Length > 0) messages.Add(t);
            cur.Clear();
        }

        void Append(string block)
        {
            if (cur.Length > 0 && cur.Length + block.Length > maxLen) Flush();
            cur.Append(block);
        }

        foreach (var cat in list.CategoryOrder)
        {
            var items = list.Items.Where(i => i.Category == cat && i.Total is not null).ToList();
            if (items.Count == 0) continue;

            foreach (var block in Pack($"<b>{Esc(cat)}</b>\n", items.Select(MainLine).ToList(), maxLen))
                Append(block);
        }

        var sections = new List<string>();
        foreach (var cat in list.CategoryOrder)
        {
            var items = list.Items.Where(i => i.Category == cat && i.Total is null).ToList();
            if (items.Count == 0) continue;

            var lines = items.Select(i =>
                $"{Esc(i.Product)} ({string.Join(", ", i.UnquantifiedIn.Select(SourceText))})").ToList();
            sections.AddRange(Pack($"<b>{Esc(cat)}</b>\n", lines, maxLen - 100));
        }

        if (sections.Count > 0)
        {
            var chunk = new StringBuilder();
            var first = true;

            void FlushChunk()
            {
                if (chunk.Length == 0) return;
                var heading = first ? "<b>Количество не указано</b>\n" : "";
                Append(heading + "<blockquote expandable>" + chunk.ToString().TrimEnd() + "</blockquote>\n");
                chunk.Clear();
                first = false;
            }

            foreach (var sec in sections)
            {
                if (chunk.Length > 0 && chunk.Length + sec.Length > maxLen - 100) FlushChunk();
                chunk.Append(sec);
            }
            FlushChunk();
        }

        Flush();
        return messages;
    }

    /// <summary>Splits one category into blocks no longer than maxLen, repeating the header in each block.</summary>
    private static IEnumerable<string> Pack(string header, IReadOnlyList<string> lines, int maxLen)
    {
        var sb = new StringBuilder(header);
        var hasLine = false;
        foreach (var line in lines)
        {
            if (hasLine && sb.Length + line.Length + 2 > maxLen)
            {
                yield return sb.Append('\n').ToString();
                sb.Clear().Append(header);
                hasLine = false;
            }
            sb.Append(line).Append('\n');
            hasLine = true;
        }
        if (hasLine) yield return sb.Append('\n').ToString();
    }

    private static string MainLine(ShoppingItem i)
    {
        var sb = new StringBuilder(Esc(i.Product));
        if (i.Total != 1m) sb.Append(" х").Append(Qty(i.Total!.Value));
        if (i.UnquantifiedIn.Count > 0)
            sb.Append(" + ещё в: ").Append(string.Join(", ", i.UnquantifiedIn.Select(SourceText)));
        return sb.ToString();
    }

    private static string SourceText(Source s)
        => s.Meals > 1 ? $"{Esc(s.DishName)} х{s.Meals}" : Esc(s.DishName);

    private static string Qty(decimal q)
        => q.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Esc(string s) => WebUtility.HtmlEncode(s);
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~ShoppingListFormatterTests"`
Expected: все passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: format shopping list for Telegram with collapsible block

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 7: Хранилище SQLite

**Files:**
- Create: `src/GroceryHelper/Data/DefaultCategories.cs`, `src/GroceryHelper/Data/IGroceryStore.cs`, `src/GroceryHelper/Data/SqliteGroceryStore.cs`
- Test: `tests/GroceryHelper.Tests/Data/SqliteGroceryStoreTests.cs`

**Interfaces:**
- Consumes: модели из Task 1, `TextNormalizer`.
- Produces: `DefaultCategories.All : IReadOnlyList<string>`; `IGroceryStore`:

```csharp
IReadOnlyList<DishNameEntry> GetDishNames();
Dish? GetDish(long id);
IReadOnlyList<DishSummary> ListDishes(string? search);          // до 30, по названию
long SaveDish(long? id, string name, IReadOnlyList<Ingredient> ingredients);
void AddSynonym(long dishId, string synonym);
void DeleteDish(long id);
string? GetProductCategory(string product);
void SetProductCategory(string product, string category);
IReadOnlyList<ProductInfo> ListProducts(string? search);        // до 30
ProductInfo? GetProduct(long id);
IReadOnlyList<string> GetCategoryOrder();
void SetCategoryOrder(IReadOnlyList<string> order);
int GetPortions();                                              // по умолчанию 2
void SetPortions(int portions);
string? GetSetting(string key);
void SetSetting(string key, string value);
bool TryMarkUpdateProcessed(long updateId);                     // false, если уже было
string? LoadSession(long chatId);
void SaveSession(long chatId, string json);
void ClearSession(long chatId);
void BackupTo(string path);                                     // VACUUM INTO
```

`SqliteGroceryStore(string dataSource)` — конструктор принимает путь к файлу или `":memory:"`.

- [ ] **Step 1: Создать `src/GroceryHelper/Data/DefaultCategories.cs`**

```csharp
namespace GroceryHelper.Data;

public static class DefaultCategories
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "Фрукты", "Овощи", "Полуфабрикаты", "Молочка", "Печенье и вафли", "Сыры",
        "Копчёности", "Рыба и морепродукты", "Свежее мясо и птица", "Заморозка",
        "Специи, соль, сахар, мука", "Хлеб", "Яйца", "Консервы и закатки",
        "Сухие завтраки и гранола", "Крупы", "Детский раздел", "Напитки и алкоголь",
    };
}
```

- [ ] **Step 2: Создать `src/GroceryHelper/Data/IGroceryStore.cs`** с интерфейсом из блока Interfaces выше (`using GroceryHelper.Core; namespace GroceryHelper.Data;`, `public interface IGroceryStore { ... }` — сигнатуры скопировать дословно).

- [ ] **Step 3: Написать падающие тесты `tests/GroceryHelper.Tests/Data/SqliteGroceryStoreTests.cs`**

```csharp
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Tests.Data;

public class SqliteGroceryStoreTests
{
    private static SqliteGroceryStore Create() => new(":memory:");

    [Fact]
    public void Default_categories_and_portions()
    {
        using var s = Create();
        Assert.Equal(DefaultCategories.All, s.GetCategoryOrder());
        Assert.Equal(18, s.GetCategoryOrder().Count);
        Assert.Equal(2, s.GetPortions());
    }

    [Fact]
    public void Save_and_get_dish_roundtrip_keeps_decimal_quantities_and_order()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Паэлья с курицей", new[]
        {
            new Ingredient("Рис", null), new Ingredient("Бёдра", 2.5m), new Ingredient("Перец", 1m)
        });

        var dish = s.GetDish(id)!;

        Assert.Equal("Паэлья с курицей", dish.Name);
        Assert.Equal(new[] { new Ingredient("Рис", null), new Ingredient("Бёдра", 2.5m), new Ingredient("Перец", 1m) },
            dish.Ingredients);
        Assert.Null(s.GetDish(9999));
    }

    [Fact]
    public void Dish_names_include_primary_name_and_synonyms_normalized()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Паэлья с курицей", Array.Empty<Ingredient>());
        s.AddSynonym(id, "Паэлья!");

        var keys = s.GetDishNames().Select(n => (n.DishId, n.NameKey)).ToList();

        Assert.Contains((id, "паэлья с курицей"), keys);
        Assert.Contains((id, "паэлья"), keys);
    }

    [Fact]
    public void Updating_dish_replaces_ingredients_and_primary_name()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
        s.AddSynonym(id, "Красный суп");

        s.SaveDish(id, "Борщ украинский", new[] { new Ingredient("Капуста", null) });

        var dish = s.GetDish(id)!;
        Assert.Equal("Борщ украинский", dish.Name);
        Assert.Equal(new[] { new Ingredient("Капуста", null) }, dish.Ingredients);
        var keys = s.GetDishNames().Where(n => n.DishId == id).Select(n => n.NameKey).ToList();
        Assert.Contains("борщ украинский", keys);
        Assert.Contains("красный суп", keys);
        Assert.DoesNotContain("борщ", keys);
    }

    [Fact]
    public void Delete_dish_removes_names_and_ingredients()
    {
        using var s = Create();
        var id = s.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });

        s.DeleteDish(id);

        Assert.Null(s.GetDish(id));
        Assert.Empty(s.GetDishNames());
    }

    [Fact]
    public void List_dishes_filters_by_normalized_substring()
    {
        using var s = Create();
        s.SaveDish(null, "Паэлья с курицей", Array.Empty<Ingredient>());
        s.SaveDish(null, "Борщ", Array.Empty<Ingredient>());

        Assert.Equal(new[] { "Паэлья с курицей" }, s.ListDishes("ПАЭЛЬЯ").Select(d => d.Name));
        Assert.Equal(2, s.ListDishes(null).Count);
        Assert.Empty(s.ListDishes("нету"));
    }

    [Fact]
    public void Product_category_is_case_insensitive_and_updatable()
    {
        using var s = Create();
        Assert.Null(s.GetProductCategory("Картошка"));

        s.SetProductCategory("Картошка", "Овощи");
        Assert.Equal("Овощи", s.GetProductCategory("картошка"));

        s.SetProductCategory("КАРТОШКА", "Заморозка");
        Assert.Equal("Заморозка", s.GetProductCategory("Картошка"));

        var product = Assert.Single(s.ListProducts(null));
        Assert.Equal("Картошка", product.Name);
        Assert.Equal(product, s.GetProduct(product.Id));
        Assert.Single(s.ListProducts("карт"));
    }

    [Fact]
    public void Category_order_can_be_changed()
    {
        using var s = Create();
        var order = s.GetCategoryOrder().Reverse().ToList();

        s.SetCategoryOrder(order);

        Assert.Equal(order, s.GetCategoryOrder());
    }

    [Fact]
    public void Portions_and_settings_persist()
    {
        using var s = Create();
        s.SetPortions(3);
        s.SetSetting("x", "y");

        Assert.Equal(3, s.GetPortions());
        Assert.Equal("y", s.GetSetting("x"));
        Assert.Null(s.GetSetting("nope"));
    }

    [Fact]
    public void Update_is_processed_only_once()
    {
        using var s = Create();
        Assert.True(s.TryMarkUpdateProcessed(100));
        Assert.False(s.TryMarkUpdateProcessed(100));
        Assert.True(s.TryMarkUpdateProcessed(101));
    }

    [Fact]
    public void Session_save_load_clear()
    {
        using var s = Create();
        Assert.Null(s.LoadSession(1));

        s.SaveSession(1, "{\"a\":1}");
        s.SaveSession(1, "{\"a\":2}");
        Assert.Equal("{\"a\":2}", s.LoadSession(1));

        s.ClearSession(1);
        Assert.Null(s.LoadSession(1));
    }

    [Fact]
    public void Backup_creates_a_readable_copy()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gb-backup-{Guid.NewGuid():N}.db");
        try
        {
            using (var s = new SqliteGroceryStore(":memory:"))
            {
                s.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
                s.BackupTo(path);
            }

            using var copy = new SqliteGroceryStore(path);
            Assert.Equal("Борщ", Assert.Single(copy.ListDishes(null)).Name);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
```

- [ ] **Step 4: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~SqliteGroceryStoreTests"`
Expected: ошибка компиляции.

- [ ] **Step 5: Реализовать `src/GroceryHelper/Data/SqliteGroceryStore.cs`**

```csharp
using System.Globalization;
using GroceryHelper.Core;
using Microsoft.Data.Sqlite;

namespace GroceryHelper.Data;

public sealed class SqliteGroceryStore : IGroceryStore, IDisposable
{
    private const int ListLimit = 30;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS categories(position INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
        CREATE TABLE IF NOT EXISTS products(
            id INTEGER PRIMARY KEY AUTOINCREMENT, name_key TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL, category TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS dishes(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS dish_names(
            name_key TEXT PRIMARY KEY,
            dish_id INTEGER NOT NULL REFERENCES dishes(id) ON DELETE CASCADE,
            is_primary INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS ingredients(
            dish_id INTEGER NOT NULL REFERENCES dishes(id) ON DELETE CASCADE,
            position INTEGER NOT NULL, product TEXT NOT NULL, quantity TEXT NULL,
            PRIMARY KEY(dish_id, position));
        CREATE TABLE IF NOT EXISTS settings(k TEXT PRIMARY KEY, v TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS processed_updates(update_id INTEGER PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS sessions(chat_id INTEGER PRIMARY KEY, json TEXT NOT NULL);
        """;

    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public SqliteGroceryStore(string dataSource)
    {
        _db = new SqliteConnection($"Data Source={dataSource}");
        _db.Open();
        Exec("PRAGMA journal_mode=DELETE;");
        Exec("PRAGMA foreign_keys=ON;");
        Exec(Schema);
        SeedCategories();
    }

    public void Dispose() => _db.Dispose();

    // ---- dishes ----

    public IReadOnlyList<DishNameEntry> GetDishNames()
    {
        lock (_gate)
        {
            var list = new List<DishNameEntry>();
            using var c = Cmd("SELECT dish_id, name_key FROM dish_names");
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add(new DishNameEntry(r.GetInt64(0), r.GetString(1)));
            return list;
        }
    }

    public Dish? GetDish(long id)
    {
        lock (_gate)
        {
            string name;
            using (var c = Cmd("SELECT name FROM dishes WHERE id=@id", ("@id", id)))
            {
                var o = c.ExecuteScalar();
                if (o is null) return null;
                name = (string)o;
            }

            var ings = new List<Ingredient>();
            using (var c = Cmd("SELECT product, quantity FROM ingredients WHERE dish_id=@id ORDER BY position", ("@id", id)))
            using (var r = c.ExecuteReader())
            {
                while (r.Read())
                    ings.Add(new Ingredient(r.GetString(0),
                        r.IsDBNull(1) ? null : decimal.Parse(r.GetString(1), CultureInfo.InvariantCulture)));
            }
            return new Dish(id, name, ings);
        }
    }

    public IReadOnlyList<DishSummary> ListDishes(string? search)
    {
        lock (_gate)
        {
            var all = new List<DishSummary>();
            using (var c = Cmd("SELECT id, name FROM dishes"))
            using (var r = c.ExecuteReader())
                while (r.Read()) all.Add(new DishSummary(r.GetInt64(0), r.GetString(1)));

            var q = string.IsNullOrWhiteSpace(search) ? "" : TextNormalizer.Normalize(search);
            return all
                .Where(d => q.Length == 0 || TextNormalizer.Normalize(d.Name).Contains(q, StringComparison.Ordinal))
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .Take(ListLimit)
                .ToList();
        }
    }

    public long SaveDish(long? id, string name, IReadOnlyList<Ingredient> ingredients)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            long dishId;
            if (id is null)
            {
                Exec("INSERT INTO dishes(name) VALUES(@n)", ("@n", name));
                using var c = Cmd("SELECT last_insert_rowid()");
                dishId = (long)c.ExecuteScalar()!;
            }
            else
            {
                dishId = id.Value;
                Exec("UPDATE dishes SET name=@n WHERE id=@id", ("@n", name), ("@id", dishId));
                Exec("DELETE FROM dish_names WHERE dish_id=@id AND is_primary=1", ("@id", dishId));
                Exec("DELETE FROM ingredients WHERE dish_id=@id", ("@id", dishId));
            }

            Exec("INSERT OR IGNORE INTO dish_names(name_key, dish_id, is_primary) VALUES(@k,@d,1)",
                ("@k", TextNormalizer.Normalize(name)), ("@d", dishId));

            for (var i = 0; i < ingredients.Count; i++)
            {
                var ing = ingredients[i];
                Exec("INSERT INTO ingredients(dish_id, position, product, quantity) VALUES(@d,@p,@n,@q)",
                    ("@d", dishId), ("@p", i), ("@n", ing.Product),
                    ("@q", ing.Quantity?.ToString(CultureInfo.InvariantCulture)));
            }

            tx.Commit();
            return dishId;
        }
    }

    public void AddSynonym(long dishId, string synonym)
    {
        lock (_gate)
            Exec("INSERT OR IGNORE INTO dish_names(name_key, dish_id, is_primary) VALUES(@k,@d,0)",
                ("@k", TextNormalizer.Normalize(synonym)), ("@d", dishId));
    }

    public void DeleteDish(long id)
    {
        lock (_gate) Exec("DELETE FROM dishes WHERE id=@id", ("@id", id));
    }

    // ---- products ----

    public string? GetProductCategory(string product)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT category FROM products WHERE name_key=@k",
                ("@k", TextNormalizer.Normalize(product)));
            return c.ExecuteScalar() as string;
        }
    }

    public void SetProductCategory(string product, string category)
    {
        lock (_gate)
            Exec("""
                INSERT INTO products(name_key, name, category) VALUES(@k,@n,@c)
                ON CONFLICT(name_key) DO UPDATE SET category=excluded.category
                """,
                ("@k", TextNormalizer.Normalize(product)), ("@n", product.Trim()), ("@c", category));
    }

    public IReadOnlyList<ProductInfo> ListProducts(string? search)
    {
        lock (_gate)
        {
            var all = new List<ProductInfo>();
            using (var c = Cmd("SELECT id, name, category FROM products"))
            using (var r = c.ExecuteReader())
                while (r.Read()) all.Add(new ProductInfo(r.GetInt64(0), r.GetString(1), r.GetString(2)));

            var q = string.IsNullOrWhiteSpace(search) ? "" : TextNormalizer.Normalize(search);
            return all
                .Where(p => q.Length == 0 || TextNormalizer.Normalize(p.Name).Contains(q, StringComparison.Ordinal))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Take(ListLimit)
                .ToList();
        }
    }

    public ProductInfo? GetProduct(long id)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT id, name, category FROM products WHERE id=@id", ("@id", id));
            using var r = c.ExecuteReader();
            return r.Read() ? new ProductInfo(r.GetInt64(0), r.GetString(1), r.GetString(2)) : null;
        }
    }

    // ---- categories / settings ----

    public IReadOnlyList<string> GetCategoryOrder()
    {
        lock (_gate)
        {
            var list = new List<string>();
            using var c = Cmd("SELECT name FROM categories ORDER BY position");
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    public void SetCategoryOrder(IReadOnlyList<string> order)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            Exec("DELETE FROM categories");
            for (var i = 0; i < order.Count; i++)
                Exec("INSERT INTO categories(position, name) VALUES(@p,@n)", ("@p", i + 1), ("@n", order[i]));
            tx.Commit();
        }
    }

    public int GetPortions()
        => int.TryParse(GetSetting("portions"), out var n) && n > 0 ? n : 2;

    public void SetPortions(int portions) => SetSetting("portions", portions.ToString(CultureInfo.InvariantCulture));

    public string? GetSetting(string key)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT v FROM settings WHERE k=@k", ("@k", key));
            return c.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (_gate)
            Exec("INSERT INTO settings(k, v) VALUES(@k,@v) ON CONFLICT(k) DO UPDATE SET v=excluded.v",
                ("@k", key), ("@v", value));
    }

    // ---- updates / sessions / backup ----

    public bool TryMarkUpdateProcessed(long updateId)
    {
        lock (_gate)
        {
            using var c = Cmd("INSERT OR IGNORE INTO processed_updates(update_id) VALUES(@u)", ("@u", updateId));
            return c.ExecuteNonQuery() == 1;
        }
    }

    public string? LoadSession(long chatId)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT json FROM sessions WHERE chat_id=@c", ("@c", chatId));
            return c.ExecuteScalar() as string;
        }
    }

    public void SaveSession(long chatId, string json)
    {
        lock (_gate)
            Exec("INSERT INTO sessions(chat_id, json) VALUES(@c,@j) ON CONFLICT(chat_id) DO UPDATE SET json=excluded.json",
                ("@c", chatId), ("@j", json));
    }

    public void ClearSession(long chatId)
    {
        lock (_gate) Exec("DELETE FROM sessions WHERE chat_id=@c", ("@c", chatId));
    }

    public void BackupTo(string path)
    {
        lock (_gate)
        {
            if (File.Exists(path)) File.Delete(path);
            Exec("VACUUM INTO @p", ("@p", path));
        }
    }

    // ---- helpers ----

    private void SeedCategories()
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT COUNT(*) FROM categories");
            if ((long)c.ExecuteScalar()! > 0) return;
        }
        SetCategoryOrder(DefaultCategories.All);
    }

    private SqliteCommand Cmd(string sql, params (string Name, object? Value)[] args)
    {
        var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in args) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    private void Exec(string sql, params (string Name, object? Value)[] args)
    {
        using var c = Cmd(sql, args);
        c.ExecuteNonQuery();
    }
}
```

Примечание исполнителю: команды внутри `BeginTransaction()` должны автоматически привязываться к текущей транзакции соединения (так ведёт себя Microsoft.Data.Sqlite). Если тесты `Save_and_get_dish_roundtrip...` или `Category_order_can_be_changed` падают с ошибкой про транзакцию, передайте `tx` в `Cmd` и выставьте `c.Transaction = tx` явно.

Примечание исполнителю: если `VACUUM INTO @p` с параметром не принимается вашей версией SQLite, подставьте путь литералом с экранированием `'` → `''`; тест `Backup_creates_a_readable_copy` проверит результат.

- [ ] **Step 6: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~SqliteGroceryStoreTests"`
Expected: все passed.

- [ ] **Step 7: Commit**

```bash
git add -A
git commit -m "feat: SQLite store for dishes, products, categories, sessions

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 8: LLM-клиент

**Files:**
- Create: `src/GroceryHelper/Llm/ILlmClient.cs`, `src/GroceryHelper/Llm/LlmOptions.cs`, `src/GroceryHelper/Llm/LlmResponseParser.cs`, `src/GroceryHelper/Llm/OpenAiCompatibleLlmClient.cs`
- Test: `tests/GroceryHelper.Tests/Llm/LlmResponseParserTests.cs`, `tests/GroceryHelper.Tests/Llm/OpenAiCompatibleLlmClientTests.cs`

**Interfaces:**
- Consumes: `IngredientTextParser`.
- Produces:
  - `interface ILlmClient { Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct); Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct); }` — оба метода возвращают `null` при любой недоступности или непригодном ответе. Первый возвращает текст в формате `IngredientTextParser`.
  - `NullLlmClient : ILlmClient` (всегда `null`).
  - `LlmOptions { string Url; string ApiKey; string Model; string ApiKeyHeader = "Authorization" }`.
  - `LlmResponseParser.ExtractContent(string json) : string?`, `.CleanIngredients(string content) : string?`, `.PickCategory(string answer, IReadOnlyList<string> categories) : string?`.
  - `OpenAiCompatibleLlmClient(HttpClient http, LlmOptions options, ILogger<OpenAiCompatibleLlmClient>? log = null)`.

- [ ] **Step 1: Создать `ILlmClient.cs` и `LlmOptions.cs`**

```csharp
// ILlmClient.cs
namespace GroceryHelper.Llm;

public interface ILlmClient
{
    Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct);
    Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct);
}

public sealed class NullLlmClient : ILlmClient
{
    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct) => Task.FromResult<string?>(null);
}
```

```csharp
// LlmOptions.cs
namespace GroceryHelper.Llm;

public sealed class LlmOptions
{
    /// <summary>Full chat-completions URL. Empty = LLM disabled.</summary>
    public string Url { get; set; } = "";
    public string ApiKey { get; set; } = "";
    /// <summary>Model name for OpenAI-compatible APIs; leave empty for Azure OpenAI deployments.</summary>
    public string Model { get; set; } = "";
    /// <summary>"Authorization" (Bearer) or e.g. "api-key" for Azure OpenAI.</summary>
    public string ApiKeyHeader { get; set; } = "Authorization";
}
```

- [ ] **Step 2: Написать падающие тесты парсера `LlmResponseParserTests.cs`**

```csharp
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

    private static readonly string[] Cats = { "Фрукты", "Овощи", "Рыба и морепродукты", "Хлеб" };

    [Theory]
    [InlineData("Овощи.", "Овощи")]
    [InlineData("  рыба и морепродукты ", "Рыба и морепродукты")]
    [InlineData("Категория: Хлеб", "Хлеб")]
    public void Picks_category_mentioned_in_answer(string answer, string expected)
        => Assert.Equal(expected, LlmResponseParser.PickCategory(answer, Cats));

    [Fact]
    public void Unknown_answer_gives_null()
        => Assert.Null(LlmResponseParser.PickCategory("Не знаю", Cats));
}
```

- [ ] **Step 3: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~LlmResponseParserTests"`
Expected: ошибка компиляции.

- [ ] **Step 4: Реализовать `LlmResponseParser.cs`**

```csharp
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
            using var doc = JsonDocument.Parse(json);
            var choices = doc.RootElement.GetProperty("choices");
            if (choices.GetArrayLength() == 0) return null;
            return choices[0].GetProperty("message").GetProperty("content").GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string? CleanIngredients(string content)
    {
        var withoutFences = string.Join("\n", content.Split('\n')
            .Where(l => !l.TrimStart().StartsWith("```", StringComparison.Ordinal)));
        var parsed = IngredientTextParser.Parse(withoutFences).Take(MaxIngredientLines).ToList();
        return parsed.Count == 0 ? null : IngredientTextParser.Format(parsed);
    }

    public static string? PickCategory(string answer, IReadOnlyList<string> categories)
    {
        var lower = answer.ToLowerInvariant();
        return categories
            .Where(c => lower.Contains(c.ToLowerInvariant(), StringComparison.Ordinal))
            .OrderByDescending(c => c.Length)
            .FirstOrDefault();
    }
}
```

- [ ] **Step 5: Запустить тесты парсера**

Run: `dotnet test --filter "FullyQualifiedName~LlmResponseParserTests"`
Expected: все passed.

- [ ] **Step 6: Написать падающие тесты клиента `OpenAiCompatibleLlmClientTests.cs`**

```csharp
using System.Net;
using System.Text;
using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Llm;

public class OpenAiCompatibleLlmClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public string? Body;
        public Func<HttpResponseMessage> Respond = () => new HttpResponseMessage(HttpStatusCode.OK);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return Respond();
        }
    }

    private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } }),
            Encoding.UTF8, "application/json")
    };

    [Fact]
    public async Task Suggests_ingredients_and_sends_bearer_header()
    {
        var h = new StubHandler { Respond = () => Ok("1. Картошка 2\nЛук") };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h),
            new LlmOptions { Url = "https://llm.test/v1/chat/completions", ApiKey = "k", Model = "m" });

        var result = await client.SuggestIngredientsAsync("Драники", CancellationToken.None);

        Assert.Equal("Картошка 2\nЛук", result);
        Assert.Equal("https://llm.test/v1/chat/completions", h.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer", h.Request.Headers.Authorization!.Scheme);
        Assert.Equal("k", h.Request.Headers.Authorization.Parameter);
        Assert.Contains("Драники", h.Body);
        Assert.Contains("\"model\":\"m\"", h.Body);
    }

    [Fact]
    public async Task Uses_custom_api_key_header_and_omits_empty_model()
    {
        var h = new StubHandler { Respond = () => Ok("Овощи") };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h),
            new LlmOptions { Url = "https://x.test/c", ApiKey = "secret", ApiKeyHeader = "api-key" });

        var result = await client.SuggestCategoryAsync("Лук", new[] { "Фрукты", "Овощи" }, CancellationToken.None);

        Assert.Equal("Овощи", result);
        Assert.Equal("secret", h.Request!.Headers.GetValues("api-key").Single());
        Assert.DoesNotContain("\"model\"", h.Body);
    }

    [Fact]
    public async Task Http_error_gives_null()
    {
        var h = new StubHandler { Respond = () => new HttpResponseMessage(HttpStatusCode.InternalServerError) };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h), new LlmOptions { Url = "https://x.test/c", ApiKey = "k" });

        Assert.Null(await client.SuggestIngredientsAsync("Борщ", CancellationToken.None));
    }

    [Fact]
    public async Task Exception_gives_null()
    {
        var h = new StubHandler { Respond = () => throw new HttpRequestException("boom") };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h), new LlmOptions { Url = "https://x.test/c", ApiKey = "k" });

        Assert.Null(await client.SuggestIngredientsAsync("Борщ", CancellationToken.None));
    }
}
```

- [ ] **Step 7: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~OpenAiCompatibleLlmClientTests"`
Expected: ошибка компиляции.

- [ ] **Step 8: Реализовать `OpenAiCompatibleLlmClient.cs`**

```csharp
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace GroceryHelper.Llm;

public sealed class OpenAiCompatibleLlmClient : ILlmClient
{
    private const string IngredientsPrompt =
        "Ты помощник по составлению списка покупок. Для блюда верни список продуктов, по одному в строке, " +
        "в формате «Название» или «Название N», где N — количество штук на ОДНУ порцию " +
        "(указывай N только если продукт считается штуками: яйца, помидоры, куриные ножки). " +
        "Без граммов, без нумерации, без вводных слов. Не больше 12 строк.";

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly LlmOptions _options;
    private readonly ILogger<OpenAiCompatibleLlmClient>? _log;

    public OpenAiCompatibleLlmClient(HttpClient http, LlmOptions options, ILogger<OpenAiCompatibleLlmClient>? log = null)
    {
        _http = http;
        _options = options;
        _log = log;
    }

    public async Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct)
    {
        var content = await ChatAsync(IngredientsPrompt, dishName, ct);
        return content is null ? null : LlmResponseParser.CleanIngredients(content);
    }

    public async Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct)
    {
        var system = "Выбери для продукта ровно одну категорию магазина из списка и ответь только её названием. Категории: "
                     + string.Join("; ", categories) + ".";
        var content = await ChatAsync(system, product, ct);
        return content is null ? null : LlmResponseParser.PickCategory(content, categories);
    }

    private async Task<string?> ChatAsync(string system, string user, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));

            var body = new
            {
                model = string.IsNullOrEmpty(_options.Model) ? null : _options.Model,
                messages = new[]
                {
                    new { role = "system", content = system },
                    new { role = "user", content = user },
                },
                temperature = 0.2,
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, _options.Url)
            {
                Content = JsonContent.Create(body, mediaType: null, options: Json)
            };
            if (string.Equals(_options.ApiKeyHeader, "Authorization", StringComparison.OrdinalIgnoreCase))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            else
                req.Headers.Add(_options.ApiKeyHeader, _options.ApiKey);

            using var resp = await _http.SendAsync(req, timeout.Token);
            if (!resp.IsSuccessStatusCode)
            {
                _log?.LogWarning("LLM returned HTTP {Status}", (int)resp.StatusCode);
                return null;
            }
            return LlmResponseParser.ExtractContent(await resp.Content.ReadAsStringAsync(timeout.Token));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log?.LogWarning(ex, "LLM request failed");
            return null;
        }
    }
}
```

- [ ] **Step 9: Запустить все тесты LLM**

Run: `dotnet test --filter "FullyQualifiedName~Llm"`
Expected: все passed.

- [ ] **Step 10: Commit**

```bash
git add -A
git commit -m "feat: LLM client for ingredient and category suggestions

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 9: Диалог со списком блюд

**Files:**
- Create: `src/GroceryHelper/Conversation/IMessenger.cs`, `src/GroceryHelper/Conversation/Session.cs`, `src/GroceryHelper/Conversation/ConversationEngine.cs`, `tests/GroceryHelper.Tests/Support/Fakes.cs`
- Test: `tests/GroceryHelper.Tests/Conversation/ConversationEngineTests.cs`

**Interfaces:**
- Consumes: всё из Tasks 1–8.
- Produces:
  - `record Button(string Text,string Data)`; `static class Buttons { static IReadOnlyList<IReadOnlyList<Button>> Rows(IEnumerable<Button> buttons,int perRow = 1) }`
  - `interface IMessenger { Task SendAsync(long chatId,string html,IReadOnlyList<IReadOnlyList<Button>>? keyboard = null,CancellationToken ct = default); Task SendFileAsync(long chatId,string path,string caption,CancellationToken ct = default); }`
  - `enum Phase { Idle, ConfirmingMatch, AwaitingIngredients, AwaitingCategory, EditingDish, ChoosingProductCategory }`
  - `Session` (`Phase Phase; List<PlannedLine> Lines; int Cursor; List<long> Candidates; List<string> PendingProducts; long? EditDishId; string? ProductForCategory`) и `PlannedLine { string Name; int Meals; long? DishId }`
  - `SessionStorage.Load(IGroceryStore,long) : Session`, `.Save(IGroceryStore,long,Session)`, `.Clear(IGroceryStore,long)`
  - `ConversationEngine(IGroceryStore store,IMessenger messenger,ILlmClient llm)` с `OnTextAsync(long chatId,string text,CancellationToken ct = default)`, `OnButtonAsync(long chatId,string data,CancellationToken ct = default)`. Кнопки: `m:{dishId}` / `m:new`, `skip`, `c:{index}`.
  - Публичный `ConversationEngine.Esc(string)` не нужен; `CommandHandler` (Task 10) использует `System.Net.WebUtility.HtmlEncode` напрямую.

- [ ] **Step 1: Создать `IMessenger.cs`**

```csharp
namespace GroceryHelper.Conversation;

public sealed record Button(string Text, string Data);

public static class Buttons
{
    public static IReadOnlyList<IReadOnlyList<Button>> Rows(IEnumerable<Button> buttons, int perRow = 1)
        => buttons.Chunk(perRow).Select(c => (IReadOnlyList<Button>)c.ToList()).ToList();
}

public interface IMessenger
{
    Task SendAsync(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard = null, CancellationToken ct = default);
    Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default);
}
```

- [ ] **Step 2: Создать `Session.cs`**

```csharp
using System.Text.Json;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public enum Phase { Idle, ConfirmingMatch, AwaitingIngredients, AwaitingCategory, EditingDish, ChoosingProductCategory }

public sealed class PlannedLine
{
    public string Name { get; set; } = "";
    public int Meals { get; set; } = 1;
    public long? DishId { get; set; }
}

public sealed class Session
{
    public Phase Phase { get; set; }
    public List<PlannedLine> Lines { get; set; } = new();
    public int Cursor { get; set; }
    public List<long> Candidates { get; set; } = new();
    public List<string> PendingProducts { get; set; } = new();
    public long? EditDishId { get; set; }
    public string? ProductForCategory { get; set; }
}

public static class SessionStorage
{
    public static Session Load(IGroceryStore store, long chatId)
    {
        var json = store.LoadSession(chatId);
        if (json is null) return new Session();
        try { return JsonSerializer.Deserialize<Session>(json) ?? new Session(); }
        catch (JsonException) { return new Session(); }
    }

    public static void Save(IGroceryStore store, long chatId, Session session)
        => store.SaveSession(chatId, JsonSerializer.Serialize(session));

    public static void Clear(IGroceryStore store, long chatId) => store.ClearSession(chatId);
}
```

- [ ] **Step 3: Создать тестовые заглушки `tests/GroceryHelper.Tests/Support/Fakes.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Support;

public sealed record Sent(long ChatId, string Html, IReadOnlyList<IReadOnlyList<Button>>? Keyboard)
{
    public IEnumerable<string> ButtonData => Keyboard?.SelectMany(r => r).Select(b => b.Data) ?? Enumerable.Empty<string>();
}

public sealed record SentFile(long ChatId, string Path, string Caption, bool ExistedAtSend);

public sealed class FakeMessenger : IMessenger
{
    public List<Sent> Messages { get; } = new();
    public List<SentFile> Files { get; } = new();
    public Sent Last => Messages[^1];

    public Task SendAsync(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard = null, CancellationToken ct = default)
    {
        Messages.Add(new Sent(chatId, html, keyboard));
        return Task.CompletedTask;
    }

    public Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default)
    {
        Files.Add(new SentFile(chatId, path, caption, File.Exists(path)));
        return Task.CompletedTask;
    }
}

public sealed class FakeLlm : ILlmClient
{
    public string? Ingredients { get; set; }
    public string? Category { get; set; }

    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct) => Task.FromResult(Ingredients);
    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct) => Task.FromResult(Category);
}
```

- [ ] **Step 4: Написать падающие тесты `ConversationEngineTests.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Tests.Support;

namespace GroceryHelper.Tests.Conversation;

public class ConversationEngineTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _msg = new();
    private readonly FakeLlm _llm = new();
    private readonly ConversationEngine _engine;

    public ConversationEngineTests() => _engine = new ConversationEngine(_store, _msg, _llm);

    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task Known_dish_goes_straight_to_the_list()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Обед\n1. Драники х2");

        Assert.Contains("Распознано блюд: 1", _msg.Messages[0].Html);
        Assert.Contains("Картошка х8", _msg.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Unknown_dish_asks_for_ingredients_then_category_then_builds_list()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        Assert.Contains("Новое блюдо", _msg.Last.Html);
        Assert.Contains("введите продукты сами", _msg.Last.Html);

        await _engine.OnTextAsync(Chat, "Картошка 2");
        Assert.Contains("c:1", _msg.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, "c:1");

        Assert.Contains("Картошка х4", _msg.Last.Html);
        Assert.Equal("Овощи", _store.GetProductCategory("Картошка"));
        Assert.Equal("Картошка", Assert.Single(_store.GetDish(Assert.Single(_store.ListDishes(null)).Id)!.Ingredients).Product);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Llm_draft_is_shown_and_suggested_category_is_marked()
    {
        _llm.Ingredients = "Свёкла 1\nКартошка 2";
        _llm.Category = "Овощи";

        await _engine.OnTextAsync(Chat, "Борщ");
        Assert.Contains("Черновик", _msg.Last.Html);
        Assert.Contains("Свёкла 1", _msg.Last.Html);

        await _engine.OnTextAsync(Chat, "Свёкла 1\nКартошка 2");
        Assert.Contains("Свёкла", _msg.Last.Html);
        var starred = _msg.Last.Keyboard!.SelectMany(r => r).First();
        Assert.Equal("⭐ Овощи", starred.Text);
        Assert.Equal("c:1", starred.Data);
    }

    [Fact]
    public async Task Known_products_do_not_trigger_category_questions()
    {
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Драники");
        await _engine.OnTextAsync(Chat, "Картошка 2");

        Assert.Contains("Картошка х4", _msg.Last.Html);
    }

    [Fact]
    public async Task Similar_name_is_confirmed_by_button_and_remembered_as_synonym()
    {
        var id = _store.SaveDish(null, "Паэлья с курицей и овощами", new[] { new Ingredient("Рис", null) });
        _store.SetProductCategory("Рис", "Крупы");

        await _engine.OnTextAsync(Chat, "Паэлья с курицей х3");
        Assert.Contains($"m:{id}", _msg.Last.ButtonData);
        Assert.Contains("m:new", _msg.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, $"m:{id}");
        Assert.Contains("Рис (Паэлья с курицей и овощами х3)", _msg.Last.Html);

        var before = _msg.Messages.Count;
        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        Assert.All(_msg.Messages.Skip(before), m => Assert.Null(m.Keyboard));
        Assert.Contains("Рис", _msg.Last.Html);
    }

    [Fact]
    public async Task Choosing_new_dish_from_suggestions_starts_ingredient_entry()
    {
        var id = _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());

        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        await _engine.OnButtonAsync(Chat, "m:new");

        Assert.Contains("Новое блюдо", _msg.Last.Html);
        Assert.Single(_store.ListDishes(null));
        Assert.NotEqual(0, id);
    }

    [Fact]
    public async Task Slash_separated_dishes_are_two_dishes()
    {
        _store.SaveDish(null, "Ножки", new[] { new Ingredient("Картошка", 1m) });
        _store.SaveDish(null, "Мясо", new[] { new Ingredient("Гречка", 1m) });

        await _engine.OnTextAsync(Chat, "Ножки/Мясо х2");

        Assert.Contains("Распознано блюд: 2", _msg.Messages[0].Html);
        Assert.Contains("Картошка х4", _msg.Last.Html);
        Assert.Contains("Гречка х4", _msg.Last.Html);
    }

    [Fact]
    public async Task Skip_removes_the_dish_and_empty_plan_reports_empty_list()
    {
        await _engine.OnTextAsync(Chat, "привет");
        Assert.Contains("skip", _msg.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, "skip");

        Assert.Equal("Список пуст.", _msg.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
        Assert.Empty(_store.ListDishes(null));
    }

    [Fact]
    public async Task Text_without_dishes_gets_help()
    {
        await _engine.OnTextAsync(Chat, "   ");
        Assert.Contains("Не нашёл блюд", _msg.Last.Html);
    }

    [Fact]
    public async Task Text_during_a_button_question_asks_to_use_buttons()
    {
        _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());
        await _engine.OnTextAsync(Chat, "Паэлья с курицей");

        await _engine.OnTextAsync(Chat, "что-то ещё");

        Assert.Contains("кнопк", _msg.Last.Html);
    }

    [Fact]
    public async Task Stale_button_is_ignored_politely()
    {
        await _engine.OnButtonAsync(Chat, "c:1");
        Assert.Contains("неактуальна", _msg.Last.Html);
    }

    [Fact]
    public async Task Session_survives_a_new_engine_instance()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        var restarted = new ConversationEngine(_store, _msg, _llm);

        await restarted.OnTextAsync(Chat, "Картошка 2");
        await restarted.OnButtonAsync(Chat, "c:1");

        Assert.Contains("Картошка х4", _msg.Last.Html);
    }

    [Fact]
    public async Task Editing_a_dish_replaces_ingredients()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");
        SessionStorage.Save(_store, Chat, new Session { Phase = Phase.EditingDish, EditDishId = id });

        await _engine.OnTextAsync(Chat, "Картошка 3\nЯйцо 1");
        await _engine.OnButtonAsync(Chat, "c:12"); // category for the new product "Яйцо" -> Яйца? index 12 = "Яйца"

        Assert.Equal(new[] { new Ingredient("Картошка", 3m), new Ingredient("Яйцо", 1m) }, _store.GetDish(id)!.Ingredients);
        Assert.Equal("Яйца", _store.GetProductCategory("Яйцо"));
        Assert.Contains("Сохранено", _msg.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }
}
```

Примечание: индекс категории «Яйца» в `DefaultCategories.All` равен 12 (0-based: Фрукты 0, Овощи 1, …, Хлеб 11, Яйца 12).

- [ ] **Step 5: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~ConversationEngineTests"`
Expected: ошибка компиляции — `ConversationEngine` не существует.

- [ ] **Step 6: Реализовать `src/GroceryHelper/Conversation/ConversationEngine.cs`**

```csharp
using System.Net;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Llm;

namespace GroceryHelper.Conversation;

public sealed class ConversationEngine
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _msg;
    private readonly ILlmClient _llm;

    public ConversationEngine(IGroceryStore store, IMessenger messenger, ILlmClient llm)
    {
        _store = store;
        _msg = messenger;
        _llm = llm;
    }

    // ---------- entry points ----------

    public async Task OnTextAsync(long chatId, string text, CancellationToken ct = default)
    {
        var s = SessionStorage.Load(_store, chatId);
        switch (s.Phase)
        {
            case Phase.Idle: await StartPlanAsync(chatId, text, ct); break;
            case Phase.AwaitingIngredients: await HandleIngredientsAsync(chatId, s, text, ct); break;
            case Phase.EditingDish: await HandleEditAsync(chatId, s, text, ct); break;
            default:
                await Send(chatId, "Выберите вариант кнопкой выше или отправьте /cancel.", null, ct);
                break;
        }
    }

    public async Task OnButtonAsync(long chatId, string data, CancellationToken ct = default)
    {
        var s = SessionStorage.Load(_store, chatId);

        if (data.StartsWith("m:", StringComparison.Ordinal) && s.Phase == Phase.ConfirmingMatch)
            await HandleMatchAsync(chatId, s, data[2..], ct);
        else if (data == "skip" && s.Phase == Phase.AwaitingIngredients)
            await HandleSkipAsync(chatId, s, ct);
        else if (data.StartsWith("c:", StringComparison.Ordinal)
                 && s.Phase is Phase.AwaitingCategory or Phase.ChoosingProductCategory)
            await HandleCategoryAsync(chatId, s, data[2..], ct);
        else
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
    }

    // ---------- plan flow ----------

    private async Task StartPlanAsync(long chatId, string text, CancellationToken ct)
    {
        var parsed = ListParser.Parse(text);
        if (parsed.Count == 0)
        {
            await Send(chatId, "Не нашёл блюд в сообщении. Пришлите список вида: «1. Паэлья с курицей х3».", null, ct);
            return;
        }

        var names = _store.GetDishNames();
        var known = parsed.Count(l => DishMatcher.Match(l.Name, names).Kind == MatchKind.Exact);
        var s = new Session
        {
            Lines = parsed.Select(l => new PlannedLine { Name = l.Name, Meals = l.Meals }).ToList()
        };

        await Send(chatId,
            $"Распознано блюд: {parsed.Count}. В базе: {known}, нужно уточнить: {parsed.Count - known}.", null, ct);
        await AdvanceAsync(chatId, s, ct);
    }

    private async Task AdvanceAsync(long chatId, Session s, CancellationToken ct)
    {
        while (s.Cursor < s.Lines.Count)
        {
            var line = s.Lines[s.Cursor];
            if (line.DishId is null)
            {
                var r = DishMatcher.Match(line.Name, _store.GetDishNames());
                if (r.Kind == MatchKind.Exact)
                {
                    line.DishId = r.Candidates[0].DishId;
                }
                else if (r.Kind == MatchKind.Suggest)
                {
                    await AskMatchAsync(chatId, s, line, r, ct);
                    return;
                }
                else
                {
                    await BeginNewDishAsync(chatId, s, line, ct);
                    return;
                }
            }
            s.Cursor++;
        }
        await FinishAsync(chatId, s, ct);
    }

    private async Task AskMatchAsync(long chatId, Session s, PlannedLine line, MatchResult r, CancellationToken ct)
    {
        s.Phase = Phase.ConfirmingMatch;
        s.Candidates = r.Candidates.Select(c => c.DishId).ToList();
        SessionStorage.Save(_store, chatId, s);

        var buttons = new List<Button>();
        foreach (var c in r.Candidates)
        {
            var dish = _store.GetDish(c.DishId);
            if (dish is not null) buttons.Add(new Button(dish.Name, $"m:{c.DishId}"));
        }
        buttons.Add(new Button("➕ Новое блюдо", "m:new"));

        await Send(chatId,
            $"Не нашёл точного совпадения для <b>{Esc(line.Name)}</b>. Это одно из этих блюд?",
            Buttons.Rows(buttons), ct);
    }

    private async Task HandleMatchAsync(long chatId, Session s, string arg, CancellationToken ct)
    {
        var line = s.Lines[s.Cursor];
        if (arg == "new")
        {
            await BeginNewDishAsync(chatId, s, line, ct);
            return;
        }
        if (!long.TryParse(arg, out var id) || !s.Candidates.Contains(id))
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        _store.AddSynonym(id, line.Name);
        line.DishId = id;
        s.Phase = Phase.Idle;
        s.Candidates.Clear();
        await AdvanceAsync(chatId, s, ct);
    }

    private async Task BeginNewDishAsync(long chatId, Session s, PlannedLine line, CancellationToken ct)
    {
        s.Phase = Phase.AwaitingIngredients;
        s.Candidates.Clear();
        SessionStorage.Save(_store, chatId, s);

        var draft = await _llm.SuggestIngredientsAsync(line.Name, ct);
        var text = $"Новое блюдо: <b>{Esc(line.Name)}</b>.\n" +
                   "Количества указывайте на одного человека (на 1 порцию), только если продукт считается штуками.\n" +
                   "Отправьте продукты, по одному в строке, например:\n<pre>Куриные ножки 4\nЧеснок</pre>\n";
        text += draft is null
            ? "Подсказка недоступна, введите продукты сами."
            : $"Черновик — поправьте и отправьте:\n<pre>{Esc(draft)}</pre>";

        await Send(chatId, text, Buttons.Rows(new[] { new Button("Пропустить блюдо", "skip") }), ct);
    }

    private async Task HandleIngredientsAsync(long chatId, Session s, string text, CancellationToken ct)
    {
        var ingredients = IngredientTextParser.Parse(text);
        if (ingredients.Count == 0)
        {
            await Send(chatId, "Не увидел ни одного продукта. Отправьте их по одному в строке.", null, ct);
            return;
        }

        var line = s.Lines[s.Cursor];
        line.DishId = _store.SaveDish(null, line.Name, ingredients);
        s.Phase = Phase.Idle;
        s.PendingProducts = UnknownProducts(ingredients);
        await AfterCategoriesAsync(chatId, s, ct);
    }

    private async Task HandleSkipAsync(long chatId, Session s, CancellationToken ct)
    {
        s.Lines.RemoveAt(s.Cursor);
        s.Phase = Phase.Idle;
        await AdvanceAsync(chatId, s, ct);
    }

    // ---------- categories ----------

    private List<string> UnknownProducts(IEnumerable<Ingredient> ingredients)
        => ingredients
            .Select(i => i.Product)
            .Where(p => _store.GetProductCategory(p) is null)
            .GroupBy(TextNormalizer.Normalize)
            .Select(g => g.First())
            .ToList();

    private async Task AfterCategoriesAsync(long chatId, Session s, CancellationToken ct)
    {
        if (s.PendingProducts.Count > 0)
            await AskNextCategoryAsync(chatId, s, ct);
        else if (s.Lines.Count == 0)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Сохранено.", null, ct);
        }
        else
            await AdvanceAsync(chatId, s, ct);
    }

    private async Task AskNextCategoryAsync(long chatId, Session s, CancellationToken ct)
    {
        var product = s.PendingProducts[0];
        var order = _store.GetCategoryOrder();
        var suggested = await _llm.SuggestCategoryAsync(product, order, ct);

        s.Phase = Phase.AwaitingCategory;
        SessionStorage.Save(_store, chatId, s);

        var buttons = order
            .Select((name, i) => (name, i))
            .OrderBy(x => x.name == suggested ? 0 : 1)
            .Select(x => new Button(x.name == suggested ? $"⭐ {x.name}" : x.name, $"c:{x.i}"));

        await Send(chatId, $"В какой категории продукт <b>{Esc(product)}</b>?", Buttons.Rows(buttons, 2), ct);
    }

    private async Task HandleCategoryAsync(long chatId, Session s, string arg, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder();
        if (!int.TryParse(arg, out var index) || index < 0 || index >= order.Count)
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }
        var category = order[index];

        if (s.Phase == Phase.ChoosingProductCategory)
        {
            var product = s.ProductForCategory!;
            _store.SetProductCategory(product, category);
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, $"Категория продукта <b>{Esc(product)}</b>: {Esc(category)}.", null, ct);
            return;
        }

        _store.SetProductCategory(s.PendingProducts[0], category);
        s.PendingProducts.RemoveAt(0);
        s.Phase = Phase.Idle;
        await AfterCategoriesAsync(chatId, s, ct);
    }

    // ---------- editing ----------

    private async Task HandleEditAsync(long chatId, Session s, string text, CancellationToken ct)
    {
        var ingredients = IngredientTextParser.Parse(text);
        if (ingredients.Count == 0)
        {
            await Send(chatId, "Не увидел ни одного продукта. Отправьте новый список целиком или /cancel.", null, ct);
            return;
        }

        var dish = s.EditDishId is { } id ? _store.GetDish(id) : null;
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        _store.SaveDish(dish.Id, dish.Name, ingredients);
        s.Phase = Phase.Idle;
        s.EditDishId = null;
        s.PendingProducts = UnknownProducts(ingredients);
        await AfterCategoriesAsync(chatId, s, ct);
    }

    // ---------- finish ----------

    private async Task FinishAsync(long chatId, Session s, CancellationToken ct)
    {
        var plan = new List<PlannedDish>();
        foreach (var l in s.Lines)
            if (l.DishId is { } id && _store.GetDish(id) is { } dish)
                plan.Add(new PlannedDish(dish, l.Meals));

        SessionStorage.Clear(_store, chatId);

        var list = ShoppingListBuilder.Build(plan, _store.GetPortions(), _store.GetCategoryOrder(), _store.GetProductCategory);
        foreach (var message in ShoppingListFormatter.Format(list))
            await Send(chatId, message, null, ct);
    }

    // ---------- helpers ----------

    private Task Send(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard, CancellationToken ct)
        => _msg.SendAsync(chatId, html, keyboard, ct);

    private static string Esc(string s) => WebUtility.HtmlEncode(s);
}
```

- [ ] **Step 7: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~ConversationEngineTests"`
Expected: все passed. Если `Unknown_dish_asks_for_ingredients...` падает на `Assert.Contains("c:1", ...)`, проверить, что в `AskNextCategoryAsync` кнопки не теряют исходный индекс категории (`i` берётся из `Select((name,i))` до сортировки).

- [ ] **Step 8: Commit**

```bash
git add -A
git commit -m "feat: conversation engine for weekly dish lists

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 10: Команды и управление базой

**Files:**
- Create: `src/GroceryHelper/Conversation/BackupRunner.cs`, `src/GroceryHelper/Conversation/CommandHandler.cs`, `src/GroceryHelper/Conversation/BotController.cs`
- Test: `tests/GroceryHelper.Tests/Conversation/CommandHandlerTests.cs`

**Interfaces:**
- Consumes: `IGroceryStore`, `IMessenger`, `SessionStorage`, `ConversationEngine`, `IngredientTextParser`.
- Produces:
  - `BackupRunner(IGroceryStore store, IMessenger messenger)` с `Task SendBackupAsync(long chatId, CancellationToken ct = default)`.
  - `CommandHandler(IGroceryStore store, IMessenger messenger, BackupRunner backup)` с `Task<bool> TryHandleAsync(long chatId,string text,CancellationToken ct = default)` (true, если текст — команда `/…`) и `Task<bool> TryHandleButtonAsync(long chatId,string data,CancellationToken ct = default)` (true, если кнопка с префиксом `d`, `de`, `dd`, `dx`, `cu`, `p`).
  - `BotController(ConversationEngine engine, CommandHandler commands)` с `OnTextAsync(long,string,CancellationToken = default)` и `OnButtonAsync(long,string,CancellationToken = default)`.
  - Команды: `/start`, `/help`, `/cancel`, `/portions [N]` (1–10), `/categories`, `/dishes [поиск]`, `/products [поиск]`, `/backup`. Кнопки: `d:{id}` показать, `de:{id}` править, `dd:{id}` спросить об удалении, `dx:{id}` удалить, `cu:{i}` поднять категорию, `p:{id}` сменить категорию продукта (дальше работает `c:{i}` из Task 9).

- [ ] **Step 1: Создать `BackupRunner.cs`**

```csharp
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class BackupRunner
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _msg;

    public BackupRunner(IGroceryStore store, IMessenger messenger)
    {
        _store = store;
        _msg = messenger;
    }

    public async Task SendBackupAsync(long chatId, CancellationToken ct = default)
    {
        var path = Path.Combine(Path.GetTempPath(), $"grocery-{DateTime.UtcNow:yyyyMMdd-HHmm}.db");
        try
        {
            _store.BackupTo(path);
            await _msg.SendFileAsync(chatId, path, "Резервная копия базы", ct);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
```

- [ ] **Step 2: Написать падающие тесты `CommandHandlerTests.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Tests.Support;

namespace GroceryHelper.Tests.Conversation;

public class CommandHandlerTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _msg = new();
    private readonly BotController _bot;

    public CommandHandlerTests()
    {
        var engine = new ConversationEngine(_store, _msg, new FakeLlm());
        var commands = new CommandHandler(_store, _msg, new BackupRunner(_store, _msg));
        _bot = new BotController(engine, commands);
    }

    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task Help_lists_commands()
    {
        await _bot.OnTextAsync(Chat, "/start");
        Assert.Contains("/dishes", _msg.Last.Html);
        Assert.Contains("/categories", _msg.Last.Html);
    }

    [Fact]
    public async Task Unknown_command_is_reported()
    {
        await _bot.OnTextAsync(Chat, "/wat");
        Assert.Contains("Неизвестная команда", _msg.Last.Html);
    }

    [Fact]
    public async Task Command_with_bot_suffix_is_recognized()
    {
        await _bot.OnTextAsync(Chat, "/portions@my_bot 3");
        Assert.Equal(3, _store.GetPortions());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("abc")]
    public async Task Portions_out_of_range_are_rejected(string arg)
    {
        await _bot.OnTextAsync(Chat, "/portions " + arg);
        Assert.Equal(2, _store.GetPortions());
        Assert.Contains("от 1 до 10", _msg.Last.Html);
    }

    [Fact]
    public async Task Portions_without_argument_shows_current_value()
    {
        await _bot.OnTextAsync(Chat, "/portions");
        Assert.Contains("2", _msg.Last.Html);
    }

    [Fact]
    public async Task Cancel_clears_a_pending_session()
    {
        await _bot.OnTextAsync(Chat, "привет");
        Assert.NotNull(_store.LoadSession(Chat));

        await _bot.OnTextAsync(Chat, "/cancel");

        Assert.Null(_store.LoadSession(Chat));
        Assert.Contains("Отменено", _msg.Last.Html);
    }

    [Fact]
    public async Task Categories_command_lists_order_and_up_button_moves_category()
    {
        await _bot.OnTextAsync(Chat, "/categories");
        Assert.Contains("1. Фрукты", _msg.Last.Html);
        Assert.Contains("cu:1", _msg.Last.ButtonData);
        Assert.DoesNotContain("cu:0", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, "cu:1");

        Assert.Equal("Овощи", _store.GetCategoryOrder()[0]);
        Assert.Equal("Фрукты", _store.GetCategoryOrder()[1]);
        Assert.Contains("1. Овощи", _msg.Last.Html);
    }

    [Fact]
    public async Task Dishes_list_view_edit_and_delete_flow()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _bot.OnTextAsync(Chat, "/dishes дран");
        Assert.Contains($"d:{id}", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        Assert.Contains("Картошка 2", _msg.Last.Html);
        Assert.Contains($"de:{id}", _msg.Last.ButtonData);
        Assert.Contains($"dd:{id}", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"de:{id}");
        await _bot.OnTextAsync(Chat, "Картошка 3");
        Assert.Equal(3m, _store.GetDish(id)!.Ingredients[0].Quantity);
        Assert.Contains("Сохранено", _msg.Last.Html);

        await _bot.OnButtonAsync(Chat, $"dd:{id}");
        Assert.Contains($"dx:{id}", _msg.Last.ButtonData);
        Assert.NotNull(_store.GetDish(id));

        await _bot.OnButtonAsync(Chat, $"dx:{id}");
        Assert.Null(_store.GetDish(id));
    }

    [Fact]
    public async Task Dishes_with_no_matches_says_so()
    {
        await _bot.OnTextAsync(Chat, "/dishes нету");
        Assert.Contains("не найдено", _msg.Last.Html);
    }

    [Fact]
    public async Task Viewing_a_deleted_dish_is_handled()
    {
        await _bot.OnButtonAsync(Chat, "d:999");
        Assert.Contains("не найдено", _msg.Last.Html);
    }

    [Fact]
    public async Task Products_command_lets_user_change_category()
    {
        _store.SetProductCategory("Картошка", "Овощи");
        var product = _store.ListProducts(null).Single();

        await _bot.OnTextAsync(Chat, "/products");
        Assert.Contains($"p:{product.Id}", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"p:{product.Id}");
        Assert.Contains("c:0", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, "c:9"); // Заморозка

        Assert.Equal("Заморозка", _store.GetProductCategory("Картошка"));
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Backup_command_sends_a_file_that_exists_at_send_time_and_is_removed_after()
    {
        _store.SaveDish(null, "Борщ", Array.Empty<Ingredient>());

        await _bot.OnTextAsync(Chat, "/backup");

        var file = Assert.Single(_msg.Files);
        Assert.True(file.ExistedAtSend);
        Assert.False(File.Exists(file.Path));
    }

    [Fact]
    public async Task Plain_text_goes_to_the_conversation_engine()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        await _bot.OnTextAsync(Chat, "Драники");
        Assert.Contains("Картошка", _msg.Last.Html);
    }
}
```

- [ ] **Step 3: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~CommandHandlerTests"`
Expected: ошибка компиляции.

- [ ] **Step 4: Реализовать `CommandHandler.cs`**

```csharp
using System.Net;
using System.Text;
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class CommandHandler
{
    private const string HelpText =
        "Пришлите список блюд на неделю, и я соберу список покупок.\n\n" +
        "/dishes [поиск] — блюда: смотреть, править, удалять\n" +
        "/products [поиск] — продукты и их категории\n" +
        "/categories — порядок категорий (как вы ходите по магазину)\n" +
        "/portions [N] — порций на приём (сейчас по умолчанию 2)\n" +
        "/backup — прислать копию базы\n" +
        "/cancel — прервать текущий диалог";

    private readonly IGroceryStore _store;
    private readonly IMessenger _msg;
    private readonly BackupRunner _backup;

    public CommandHandler(IGroceryStore store, IMessenger messenger, BackupRunner backup)
    {
        _store = store;
        _msg = messenger;
        _backup = backup;
    }

    public async Task<bool> TryHandleAsync(long chatId, string text, CancellationToken ct = default)
    {
        if (!text.StartsWith('/')) return false;

        var space = text.IndexOf(' ');
        var cmd = (space < 0 ? text : text[..space]).ToLowerInvariant();
        var arg = space < 0 ? "" : text[(space + 1)..].Trim();
        var at = cmd.IndexOf('@');
        if (at >= 0) cmd = cmd[..at];

        switch (cmd)
        {
            case "/start":
            case "/help":
                await Send(chatId, HelpText, null, ct);
                break;
            case "/cancel":
                SessionStorage.Clear(_store, chatId);
                await Send(chatId, "Отменено.", null, ct);
                break;
            case "/portions":
                await PortionsAsync(chatId, arg, ct);
                break;
            case "/categories":
                await ShowCategoriesAsync(chatId, ct);
                break;
            case "/dishes":
                await ListDishesAsync(chatId, arg, ct);
                break;
            case "/products":
                await ListProductsAsync(chatId, arg, ct);
                break;
            case "/backup":
                await _backup.SendBackupAsync(chatId, ct);
                break;
            default:
                await Send(chatId, "Неизвестная команда. Список команд: /help", null, ct);
                break;
        }
        return true;
    }

    public async Task<bool> TryHandleButtonAsync(long chatId, string data, CancellationToken ct = default)
    {
        var colon = data.IndexOf(':');
        if (colon < 0) return false;
        var prefix = data[..colon];
        var arg = data[(colon + 1)..];

        switch (prefix)
        {
            case "d": await ShowDishAsync(chatId, arg, ct); return true;
            case "de": await BeginEditAsync(chatId, arg, ct); return true;
            case "dd": await AskDeleteAsync(chatId, arg, ct); return true;
            case "dx": await DeleteAsync(chatId, arg, ct); return true;
            case "cu": await MoveCategoryUpAsync(chatId, arg, ct); return true;
            case "p": await PickProductAsync(chatId, arg, ct); return true;
            default: return false;
        }
    }

    // ---------- /portions ----------

    private async Task PortionsAsync(long chatId, string arg, CancellationToken ct)
    {
        if (arg.Length == 0)
        {
            await Send(chatId, $"Порций на приём: {_store.GetPortions()}. Изменить: /portions 3", null, ct);
            return;
        }
        if (!int.TryParse(arg, out var n) || n < 1 || n > 10)
        {
            await Send(chatId, "Укажите число порций от 1 до 10, например: /portions 2", null, ct);
            return;
        }
        _store.SetPortions(n);
        await Send(chatId, $"Порций на приём: {n}.", null, ct);
    }

    // ---------- categories ----------

    private async Task ShowCategoriesAsync(long chatId, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder();
        var sb = new StringBuilder("Порядок категорий (как вы идёте по магазину). Нажмите на категорию, чтобы поднять её выше:\n\n");
        for (var i = 0; i < order.Count; i++) sb.Append(i + 1).Append(". ").Append(Esc(order[i])).Append('\n');

        var buttons = order.Select((name, i) => (name, i)).Where(x => x.i > 0)
            .Select(x => new Button($"⬆ {x.name}", $"cu:{x.i}"));
        await Send(chatId, sb.ToString().TrimEnd(), Buttons.Rows(buttons), ct);
    }

    private async Task MoveCategoryUpAsync(long chatId, string arg, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder().ToList();
        if (int.TryParse(arg, out var i) && i > 0 && i < order.Count)
        {
            (order[i - 1], order[i]) = (order[i], order[i - 1]);
            _store.SetCategoryOrder(order);
        }
        await ShowCategoriesAsync(chatId, ct);
    }

    // ---------- dishes ----------

    private async Task ListDishesAsync(long chatId, string search, CancellationToken ct)
    {
        var dishes = _store.ListDishes(search);
        if (dishes.Count == 0)
        {
            await Send(chatId, "Блюд не найдено.", null, ct);
            return;
        }
        await Send(chatId, "Выберите блюдо:",
            Buttons.Rows(dishes.Select(d => new Button(d.Name, $"d:{d.Id}"))), ct);
    }

    private async Task ShowDishAsync(long chatId, string arg, CancellationToken ct)
    {
        var dish = long.TryParse(arg, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }
        var body = dish.Ingredients.Count == 0 ? "(продуктов нет)" : IngredientTextParser.Format(dish.Ingredients);
        await Send(chatId,
            $"<b>{Esc(dish.Name)}</b>\nКоличества — на 1 порцию.\n<pre>{Esc(body)}</pre>",
            Buttons.Rows(new[] { new Button("✏️ Править", $"de:{id}"), new Button("🗑 Удалить", $"dd:{id}") }, 2), ct);
    }

    private async Task BeginEditAsync(long chatId, string arg, CancellationToken ct)
    {
        var dish = long.TryParse(arg, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }
        SessionStorage.Save(_store, chatId, new Session { Phase = Phase.EditingDish, EditDishId = id });
        var current = dish.Ingredients.Count == 0 ? "" : $"\n<pre>{Esc(IngredientTextParser.Format(dish.Ingredients))}</pre>";
        await Send(chatId,
            $"Отправьте новый список продуктов для <b>{Esc(dish.Name)}</b> целиком (по одному в строке, количество на 1 порцию). Отмена: /cancel.{current}",
            null, ct);
    }

    private async Task AskDeleteAsync(long chatId, string arg, CancellationToken ct)
    {
        var dish = long.TryParse(arg, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }
        await Send(chatId, $"Удалить блюдо <b>{Esc(dish.Name)}</b>? Это нельзя отменить.",
            Buttons.Rows(new[] { new Button("Да, удалить", $"dx:{id}") }), ct);
    }

    private async Task DeleteAsync(long chatId, string arg, CancellationToken ct)
    {
        if (long.TryParse(arg, out var id) && _store.GetDish(id) is { } dish)
        {
            _store.DeleteDish(id);
            await Send(chatId, $"Блюдо <b>{Esc(dish.Name)}</b> удалено.", null, ct);
        }
        else
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
        }
    }

    // ---------- products ----------

    private async Task ListProductsAsync(long chatId, string search, CancellationToken ct)
    {
        var products = _store.ListProducts(search);
        if (products.Count == 0)
        {
            await Send(chatId, "Продуктов не найдено.", null, ct);
            return;
        }
        await Send(chatId, "Выберите продукт, чтобы сменить категорию:",
            Buttons.Rows(products.Select(p => new Button($"{p.Name} — {p.Category}", $"p:{p.Id}"))), ct);
    }

    private async Task PickProductAsync(long chatId, string arg, CancellationToken ct)
    {
        var product = long.TryParse(arg, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }
        SessionStorage.Save(_store, chatId, new Session { Phase = Phase.ChoosingProductCategory, ProductForCategory = product.Name });
        var buttons = _store.GetCategoryOrder().Select((name, i) => new Button(name, $"c:{i}"));
        await Send(chatId, $"Новая категория для <b>{Esc(product.Name)}</b>:", Buttons.Rows(buttons, 2), ct);
    }

    // ---------- helpers ----------

    private Task Send(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard, CancellationToken ct)
        => _msg.SendAsync(chatId, html, keyboard, ct);

    private static string Esc(string s) => WebUtility.HtmlEncode(s);
}
```

- [ ] **Step 5: Реализовать `BotController.cs`**

```csharp
namespace GroceryHelper.Conversation;

public sealed class BotController
{
    private readonly ConversationEngine _engine;
    private readonly CommandHandler _commands;

    public BotController(ConversationEngine engine, CommandHandler commands)
    {
        _engine = engine;
        _commands = commands;
    }

    public async Task OnTextAsync(long chatId, string text, CancellationToken ct = default)
    {
        if (await _commands.TryHandleAsync(chatId, text, ct)) return;
        await _engine.OnTextAsync(chatId, text, ct);
    }

    public async Task OnButtonAsync(long chatId, string data, CancellationToken ct = default)
    {
        if (await _commands.TryHandleButtonAsync(chatId, data, ct)) return;
        await _engine.OnButtonAsync(chatId, data, ct);
    }
}
```

- [ ] **Step 6: Запустить все тесты**

Run: `dotnet test`
Expected: все passed (в том числе тесты Tasks 1–9).

- [ ] **Step 7: Commit**

```bash
git add -A
git commit -m "feat: bot commands for dishes, products, categories, portions, backup

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 11: Telegram-хост, конфигурация, еженедельная копия

**Files:**
- Create: `src/GroceryHelper/Telegram/TelegramOptions.cs`, `src/GroceryHelper/Telegram/TelegramMessenger.cs`, `src/GroceryHelper/Telegram/BotService.cs`, `src/GroceryHelper/Telegram/BackupService.cs`, `src/GroceryHelper/Telegram/AllowList.cs`, `src/GroceryHelper/appsettings.json`
- Modify: `src/GroceryHelper/Program.cs`
- Test: `tests/GroceryHelper.Tests/Conversation/AllowListTests.cs`

**Interfaces:**
- Consumes: `BotController`, `IMessenger`, `IGroceryStore`, `BackupRunner`, `ILlmClient`.
- Produces: `TelegramOptions { string Token; long[] AllowedUserIds }`, `AllowList(IEnumerable<long> ids)` с `IsAllowed(long? userId)`, `TelegramMessenger : IMessenger`, `BotService : BackgroundService`, `BackupService : BackgroundService`, настроенный `Program.cs`.

Telegram.Bot меняет имена методов между мажорными версиями. Код ниже написан под Telegram.Bot 22.x (`SendMessage`, `SendDocument`, `AnswerCallbackQuery`, `GetUpdates`, `Update.Id`). Если компилятор сообщает об иных именах (`SendTextMessageAsync`, `GetUpdatesAsync`, `UpdateId` в более ранних версиях), правьте их только в `TelegramMessenger.cs` и `BotService.cs`; остальной код от Telegram.Bot не зависит.

- [ ] **Step 1: Написать падающий тест `AllowListTests.cs`**

```csharp
using GroceryHelper.Telegram;

namespace GroceryHelper.Tests.Conversation;

public class AllowListTests
{
    [Fact]
    public void Only_listed_users_are_allowed()
    {
        var list = new AllowList(new long[] { 10, 20 });
        Assert.True(list.IsAllowed(10));
        Assert.True(list.IsAllowed(20));
        Assert.False(list.IsAllowed(30));
        Assert.False(list.IsAllowed(null));
    }

    [Fact]
    public void Empty_list_allows_nobody()
        => Assert.False(new AllowList(Array.Empty<long>()).IsAllowed(10));
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~AllowListTests"`
Expected: ошибка компиляции.

- [ ] **Step 3: Создать `TelegramOptions.cs` и `AllowList.cs`**

```csharp
// TelegramOptions.cs
namespace GroceryHelper.Telegram;

public sealed class TelegramOptions
{
    public string Token { get; set; } = "";
    public long[] AllowedUserIds { get; set; } = Array.Empty<long>();
}
```

```csharp
// AllowList.cs
namespace GroceryHelper.Telegram;

public sealed class AllowList
{
    private readonly HashSet<long> _ids;
    public AllowList(IEnumerable<long> ids) => _ids = ids.ToHashSet();
    public IReadOnlyCollection<long> Ids => _ids;
    public bool IsAllowed(long? userId) => userId is { } id && _ids.Contains(id);
}
```

- [ ] **Step 4: Запустить тест**

Run: `dotnet test --filter "FullyQualifiedName~AllowListTests"`
Expected: passed.

- [ ] **Step 5: Реализовать `TelegramMessenger.cs`**

```csharp
using GroceryHelper.Conversation;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace GroceryHelper.Telegram;

public sealed class TelegramMessenger : IMessenger
{
    private readonly ITelegramBotClient _bot;

    public TelegramMessenger(ITelegramBotClient bot) => _bot = bot;

    public async Task SendAsync(long chatId, string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard = null, CancellationToken ct = default)
    {
        InlineKeyboardMarkup? markup = keyboard is null
            ? null
            : new InlineKeyboardMarkup(keyboard.Select(row =>
                row.Select(b => InlineKeyboardButton.WithCallbackData(b.Text, b.Data))));

        await _bot.SendMessage(chatId, html, parseMode: ParseMode.Html, replyMarkup: markup, cancellationToken: ct);
    }

    public async Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        await _bot.SendDocument(chatId, InputFile.FromStream(stream, Path.GetFileName(path)),
            caption: caption, cancellationToken: ct);
    }
}
```

- [ ] **Step 6: Реализовать `BotService.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace GroceryHelper.Telegram;

public sealed class BotService : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly AllowList _allow;
    private readonly IGroceryStore _store;
    private readonly BotController _controller;
    private readonly IMessenger _msg;
    private readonly ILogger<BotService> _log;

    public BotService(ITelegramBotClient bot, AllowList allow, IGroceryStore store,
        BotController controller, IMessenger messenger, ILogger<BotService> log)
    {
        _bot = bot;
        _allow = allow;
        _store = store;
        _controller = controller;
        _msg = messenger;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_allow.Ids.Count == 0)
            _log.LogWarning("Telegram:AllowedUserIds is empty: the bot will ignore everyone.");

        var offset = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var updates = await _bot.GetUpdates(offset, timeout: 30,
                    allowedUpdates: new[] { UpdateType.Message, UpdateType.CallbackQuery },
                    cancellationToken: ct);
                foreach (var update in updates)
                {
                    offset = update.Id + 1;
                    await HandleAsync(update, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Polling failed, retrying in 5s");
                try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task HandleAsync(Update update, CancellationToken ct)
    {
        long? userId;
        long chatId;
        string? text = null;
        string? data = null;

        if (update.Message?.Text is { } t)
        {
            userId = update.Message.From?.Id;
            chatId = update.Message.Chat.Id;
            text = t;
        }
        else if (update.CallbackQuery is { } cq)
        {
            userId = cq.From.Id;
            chatId = cq.Message?.Chat.Id ?? cq.From.Id;
            data = cq.Data;
        }
        else
        {
            return;
        }

        if (!_allow.IsAllowed(userId)) return;
        if (!_store.TryMarkUpdateProcessed(update.Id)) return;

        try
        {
            if (update.CallbackQuery is { } query)
                await _bot.AnswerCallbackQuery(query.Id, cancellationToken: ct);

            if (text is not null) await _controller.OnTextAsync(chatId, text, ct);
            else if (data is not null) await _controller.OnButtonAsync(chatId, data, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Failed to handle update {UpdateId}", update.Id);
            try { await _msg.SendAsync(chatId, "Что-то пошло не так. Попробуйте ещё раз или отправьте /cancel.", null, ct); }
            catch (Exception inner) { _log.LogError(inner, "Failed to report the error to the user"); }
        }
    }
}
```

- [ ] **Step 7: Реализовать `BackupService.cs`**

```csharp
using System.Globalization;
using GroceryHelper.Conversation;
using GroceryHelper.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GroceryHelper.Telegram;

public sealed class BackupService : BackgroundService
{
    private const string LastBackupKey = "last_backup_utc";
    private static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    private readonly IGroceryStore _store;
    private readonly BackupRunner _runner;
    private readonly AllowList _allow;
    private readonly ILogger<BackupService> _log;

    public BackupService(IGroceryStore store, BackupRunner runner, AllowList allow, ILogger<BackupService> log)
    {
        _store = store;
        _runner = runner;
        _allow = allow;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await TickAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Weekly backup failed");
            }

            try { await Task.Delay(TimeSpan.FromHours(1), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var raw = _store.GetSetting(LastBackupKey);
        if (raw is null || !DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last))
        {
            _store.SetSetting(LastBackupKey, now.ToString("O", CultureInfo.InvariantCulture));
            return;
        }
        if (now - last < Interval) return;

        foreach (var id in _allow.Ids)
        {
            try { await _runner.SendBackupAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Could not send backup to {UserId}", id);
            }
        }
        _store.SetSetting(LastBackupKey, now.ToString("O", CultureInfo.InvariantCulture));
    }
}
```

- [ ] **Step 8: Создать `appsettings.json`**

```json
{
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft": "Warning" } },
  "Database": { "Path": "data/grocery.db" },
  "Telegram": { "Token": "", "AllowedUserIds": [] },
  "Llm": { "Url": "", "ApiKey": "", "Model": "", "ApiKeyHeader": "Authorization" }
}
```

- [ ] **Step 9: Заменить `Program.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Data;
using GroceryHelper.Llm;
using GroceryHelper.Telegram;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;

var builder = Host.CreateApplicationBuilder(args);

var telegram = builder.Configuration.GetSection("Telegram").Get<TelegramOptions>() ?? new TelegramOptions();
if (string.IsNullOrWhiteSpace(telegram.Token))
    throw new InvalidOperationException("Telegram:Token is not configured (env var Telegram__Token).");

var llm = builder.Configuration.GetSection("Llm").Get<LlmOptions>() ?? new LlmOptions();
var dbPath = builder.Configuration["Database:Path"] ?? "data/grocery.db";
var dir = Path.GetDirectoryName(Path.GetFullPath(dbPath));
if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

builder.Services.AddSingleton<IGroceryStore>(_ => new SqliteGroceryStore(dbPath));
builder.Services.AddSingleton(new AllowList(telegram.AllowedUserIds));
builder.Services.AddSingleton<ITelegramBotClient>(_ => new TelegramBotClient(telegram.Token));
builder.Services.AddSingleton<IMessenger, TelegramMessenger>();

if (string.IsNullOrWhiteSpace(llm.Url) || string.IsNullOrWhiteSpace(llm.ApiKey))
    builder.Services.AddSingleton<ILlmClient, NullLlmClient>();
else
    builder.Services.AddSingleton<ILlmClient>(sp => new OpenAiCompatibleLlmClient(
        new HttpClient(), llm, sp.GetRequiredService<ILogger<OpenAiCompatibleLlmClient>>()));

builder.Services.AddSingleton<ConversationEngine>();
builder.Services.AddSingleton<BackupRunner>();
builder.Services.AddSingleton<CommandHandler>();
builder.Services.AddSingleton<BotController>();
builder.Services.AddHostedService<BotService>();
builder.Services.AddHostedService<BackupService>();

await builder.Build().RunAsync();
```

- [ ] **Step 10: Собрать решение и прогнать все тесты**

Run: `dotnet build && dotnet test`
Expected: сборка без ошибок, все тесты passed. Если сборка падает на именах методов Telegram.Bot — поправить по примечанию в начале задачи.

- [ ] **Step 11: Commit**

```bash
git add -A
git commit -m "feat: Telegram long-polling host, access control, weekly backup

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```

---

### Task 12: Docker, README и ручной прогон

**Files:**
- Create: `Dockerfile`, `.dockerignore`, `README.md`

**Interfaces:**
- Consumes: рабочее приложение из Task 11.
- Produces: образ, запускаемый командой из README; документ с настройкой и развёртыванием.

- [ ] **Step 1: Создать `Dockerfile`**

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GroceryHelper.sln .
COPY src/GroceryHelper/GroceryHelper.csproj src/GroceryHelper/
COPY tests/GroceryHelper.Tests/GroceryHelper.Tests.csproj tests/GroceryHelper.Tests/
RUN dotnet restore
COPY . .
RUN dotnet publish src/GroceryHelper/GroceryHelper.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true \
    Database__Path=/data/grocery.db
VOLUME /data
ENTRYPOINT ["dotnet", "GroceryHelper.dll"]
```

- [ ] **Step 2: Создать `.dockerignore`**

```
**/bin/
**/obj/
.git/
data/
*.db
docs/
```

- [ ] **Step 3: Создать `README.md`**

````markdown
# grocery-helper

Telegram-бот: присылаете список блюд на неделю, получаете список покупок,
отсортированный по порядку обхода магазина. Дизайн: `docs/superpowers/specs/`.

## Настройка

1. Создайте бота у `@BotFather`, получите токен.
2. Узнайте свой Telegram ID (например, у `@userinfobot`); то же для второго человека.
3. Бот отвечает только пользователям из белого списка. Если используете группу, отключите у бота
   режим приватности в BotFather (`/setprivacy` → Disable), иначе он не увидит обычные сообщения.
   Недельная копия базы приходит в личные сообщения, поэтому каждый разрешённый пользователь
   должен один раз написать боту `/start`.

## Переменные окружения

| Переменная | Назначение |
|---|---|
| `Telegram__Token` | токен бота (обязательно) |
| `Telegram__AllowedUserIds__0`, `__1` | Telegram ID разрешённых пользователей |
| `Database__Path` | путь к файлу SQLite (в образе `/data/grocery.db`) |
| `Llm__Url` | полный URL chat-completions; пусто = без LLM |
| `Llm__ApiKey` | ключ API |
| `Llm__Model` | имя модели (для Azure OpenAI оставить пустым) |
| `Llm__ApiKeyHeader` | `Authorization` (Bearer) или `api-key` (Azure OpenAI) |

Без LLM бот работает полностью: для новых блюд просто нет черновика-подсказки.

## Запуск локально

```bash
dotnet run --project src/GroceryHelper
# с переменными окружения Telegram__Token=... Telegram__AllowedUserIds__0=...
```

## Docker

```bash
docker build -t grocery-helper .
docker run -d --name grocery-helper --restart unless-stopped \
  -e Telegram__Token=... -e Telegram__AllowedUserIds__0=... -e Telegram__AllowedUserIds__1=... \
  -v grocery-data:/data grocery-helper
```

## Azure (справочные команды; проверьте по актуальной документации Azure CLI)

Рекомендуемый вариант: App Service для Linux, тариф B1, контейнер из реестра.
База лежит на постоянном томе `/home`; SQLite работает в режиме `journal_mode=DELETE`,
потому что WAL плохо переносит сетевые диски. Еженедельная копия в Telegram — страховка.

```bash
az group create -n grocery-rg -l westeurope
az acr create -g grocery-rg -n <acrname> --sku Basic
az acr build -r <acrname> -t grocery-helper:latest .
az appservice plan create -g grocery-rg -n grocery-plan --is-linux --sku B1
az webapp create -g grocery-rg -p grocery-plan -n <appname> \
  --container-image-name <acrname>.azurecr.io/grocery-helper:latest
az webapp config appsettings set -g grocery-rg -n <appname> --settings \
  WEBSITES_ENABLE_APP_SERVICE_STORAGE=true Database__Path=/home/grocery.db \
  Telegram__Token=... Telegram__AllowedUserIds__0=...
```

Перед переходом на Azure: убедитесь, что приложение стартует, пишет в `/home/grocery.db`
и переживает перезапуск (`az webapp restart`), а файл базы остаётся на месте.

## Перенос на другой хостинг

Образ самодостаточен. Перенос: `/backup` в боте (или файл `/data/grocery.db`) → положить на
том нового хоста → запустить тот же образ с теми же переменными окружения.
````

- [ ] **Step 4: Проверить сборку образа (если доступен Docker)**

Docker на этой машине не установлен. Если Docker есть на целевой машине: `docker build -t grocery-helper .` — ожидается успешная сборка. Иначе пропустить шаг и убедиться, что `dotnet publish src/GroceryHelper -c Release -o /tmp/gb-publish` проходит и в каталоге есть `GroceryHelper.dll`.

- [ ] **Step 5: Ручной прогон на реальном боте (приёмка)**

Нужны токен бота и Telegram ID. Запустить локально (`dotnet run --project src/GroceryHelper` с переменными из README), затем в Telegram:

1. `/start` — приходит справка.
2. Отправить список из спеки (завтрак/обед/ужин с «х2», «х3» и строкой с «/»). Ожидаемо: сводка «Распознано блюд: …», затем по очереди вопросы про новые блюда.
3. Для каждого нового блюда ввести продукты (с количествами на 1 порцию), выбрать категории кнопками.
4. Итоговый список: продукты сгруппированы в порядке категорий, количества умножены на приёмы × 2 порции, блок «Количество не указано» раскрывается тапом.
5. Отправить тот же список повторно: вопросов нет, список приходит сразу.
6. `/dishes`, `/categories` (поднять категорию, повторить список), `/portions 3`, `/backup` (приходит файл).
7. Перезапустить процесс посреди уточнений: диалог продолжается с того же места.
8. Написать боту с постороннего аккаунта: ответа нет.

Все пункты должны выполняться; найденные расхождения — завести как задачи.

- [ ] **Step 6: Commit**

```bash
git add -A
git commit -m "chore: Dockerfile and README with setup, Docker and Azure notes

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
git push origin main
```

---

## Self-Review (результат проверки плана по спеке)

**Покрытие спеки.**
- Цель, ключевая идея, база блюд + LLM только для новых: Tasks 3, 8, 9.
- Гибрид количеств, подсчёт «рецепт на порцию × приёмы × порции» (пример картошки = 8): Task 5.
- Свёрнутый блок и «+ ещё в»: Tasks 5–6.
- Категории по порядку обхода, 18 штук, хлеб между специями и яйцами, «Без категории» в конце: Tasks 5, 7.
- Хостинг в контейнере, long polling, SQLite, недельная копия, холодного старта нет: Tasks 7, 11, 12.
- Разбор ввода («х N», «/», заголовки, нумерация, сводка): Tasks 2, 9.
- Сопоставление: точное, похожее с кнопками, синонимы: Tasks 3, 9.
- Новое блюдо, черновик LLM, категория продукта: Tasks 8, 9.
- Ошибки: LLM недоступна (Tasks 8, 9), сессия в SQLite (Tasks 7, 9), дедупликация апдейтов и белый список (Tasks 7, 11).
- Команды (`/dishes`, `/products`, `/categories`, `/portions`, `/backup`, `/cancel`): Task 10.
- Тестирование (чистая логика, SQLite в памяти, заглушки): Tasks 1–10; ручной прогон: Task 12.
- Первый запуск и импорт прошлых списков: отдельной команды импорта нет — пользователь просто отправляет боту прошлые списки как обычные сообщения (каждый разбирается тем же потоком). Отдельной функции не требуется.

**Отклонение от спеки.** Единица измерения продукта не хранится (исправлено в спеке в Task 1).

**Согласованность типов.** `ShoppingItem.Total`, `Source`, `Session`, `Phase`, `Buttons.Rows`, `IGroceryStore` (включая `GetProduct`, `GetSetting`/`SetSetting`) используются в Tasks 5–11 с теми же именами и сигнатурами.

**Известные риски.** Имена методов Telegram.Bot зависят от версии (см. примечание в Task 11). Поведение постоянного тома Azure для SQLite проверяется вручную перед переходом на Azure (README).
