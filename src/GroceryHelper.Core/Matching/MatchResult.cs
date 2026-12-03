namespace GroceryHelper.Core.Matching;

public sealed record MatchResult(MatchKind Kind, IReadOnlyList<MatchCandidate> Candidates);
