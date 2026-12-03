using GroceryHelper.Core.Catalog;

namespace GroceryHelper.Core.Llm.Services;

public sealed class NullLlmClient : ILlmClient
{
    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<ProductCategoryAssignment>?> SuggestCategoriesAsync(
        IReadOnlyList<string> products,
        IReadOnlyList<string> categories,
        CancellationToken ct)
        => Task.FromResult<IReadOnlyList<ProductCategoryAssignment>?>(null);
}
