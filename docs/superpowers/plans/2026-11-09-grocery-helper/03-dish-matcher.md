> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 3: Сопоставление блюд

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
