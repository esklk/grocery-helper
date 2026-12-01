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

        var exact = names.FirstOrDefault(name => name.NameKey == key);
        if (exact is not null)
        {
            return new MatchResult(MatchKind.Exact, new[] { new MatchCandidate(exact.DishId, 1.0) });
        }

        var candidates = names
            .GroupBy(name => name.DishId)
            .Select(group => new MatchCandidate(
                group.Key,
                group.Max(name => Similarity(key, name.NameKey))))
            .Where(candidate => candidate.Score >= SuggestThreshold)
            .OrderByDescending(candidate => candidate.Score)
            .Take(MaxCandidates)
            .ToList();

        return candidates.Count == 0
            ? new MatchResult(MatchKind.None, candidates)
            : new MatchResult(MatchKind.Suggest, candidates);
    }

    /// <summary>Dice coefficient over character bigrams, from 0 to 1.</summary>
    public static double Similarity(string a, string b)
    {
        if (a == b)
        {
            return 1.0;
        }

        if (a.Length < 2 || b.Length < 2)
        {
            return 0.0;
        }

        var bigramsA = Bigrams(a);
        var bigramsB = Bigrams(b);
        var common = 0;
        foreach (var (bigram, count) in bigramsA)
            if (bigramsB.TryGetValue(bigram, out var other))
            {
                common += Math.Min(count, other);
            }

        return 2.0 * common / ((a.Length - 1) + (b.Length - 1));
    }

    private static Dictionary<string, int> Bigrams(string value)
    {
        var bigrams = new Dictionary<string, int>();
        for (var i = 0; i < value.Length - 1; i++)
        {
            var bigram = value.Substring(i, 2);
            bigrams[bigram] = bigrams.GetValueOrDefault(bigram) + 1;
        }

        return bigrams;
    }
}
