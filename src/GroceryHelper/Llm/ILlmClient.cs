namespace GroceryHelper.Llm;

public interface ILlmClient
{
    Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct);
    Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct);
}

public sealed class NullLlmClient : ILlmClient
{
    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct)
        => Task.FromResult<string?>(null);
}
