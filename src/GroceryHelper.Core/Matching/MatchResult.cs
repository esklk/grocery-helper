namespace GroceryHelper.Core;

public sealed record MatchResult(MatchKind Kind, IReadOnlyList<MatchCandidate> Candidates);
