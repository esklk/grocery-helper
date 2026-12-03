using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Matching;

namespace GroceryHelper.Core.Tests.Core;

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
        var result = DishMatcher.Match("  Борщ! ", Names);
        Assert.Equal(MatchKind.Exact, result.Kind);
        Assert.Equal(3, result.Candidates[0].DishId);
    }

    [Fact]
    public void Exact_match_works_through_synonym()
    {
        var result = DishMatcher.Match("Паэлья", Names);
        Assert.Equal(MatchKind.Exact, result.Kind);
        Assert.Equal(1, result.Candidates[0].DishId);
    }

    [Fact]
    public void Similar_name_is_suggested_best_first()
    {
        var result = DishMatcher.Match("Паэлья с курицей", Names);
        Assert.Equal(MatchKind.Suggest, result.Kind);
        Assert.Equal(1, result.Candidates[0].DishId);
        Assert.True(result.Candidates.Count <= 3);
    }

    [Fact]
    public void Candidates_are_unique_per_dish()
    {
        var result = DishMatcher.Match("Паэлья с курицей", Names);
        Assert.Equal(result.Candidates.Count, result.Candidates.Select(candidate => candidate.DishId).Distinct().Count());
    }

    [Fact]
    public void Unrelated_name_gives_none()
    {
        var result = DishMatcher.Match("Онигири с авокадо", new[] { new DishNameEntry(3, "борщ") });
        Assert.Equal(MatchKind.None, result.Kind);
        Assert.Empty(result.Candidates);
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
