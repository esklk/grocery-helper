using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Llm.Services;

namespace GroceryHelper.Telegram.Tests.Support;

public sealed class FakeLlm : ILlmClient
{
    public string? Ingredients { get; set; }
    public string? Category { get; set; }
    public IReadOnlyList<ProductCategoryAssignment>? BatchCategories { get; set; }
    public IReadOnlyList<string> LastBatchProducts { get; private set; } = Array.Empty<string>();
    public int BatchCategoryCalls { get; private set; }
    public int SingleCategoryCalls { get; private set; }

    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct)
        => Task.FromResult(Ingredients);

    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct)
    {
        SingleCategoryCalls++;
        return Task.FromResult(Category);
    }

    public Task<IReadOnlyList<ProductCategoryAssignment>?> SuggestCategoriesAsync(
        IReadOnlyList<string> products,
        IReadOnlyList<string> categories,
        CancellationToken ct)
    {
        BatchCategoryCalls++;
        LastBatchProducts = products.ToList();
        return Task.FromResult(BatchCategories);
    }
}
