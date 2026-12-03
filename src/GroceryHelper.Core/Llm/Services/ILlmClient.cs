using GroceryHelper.Core;

namespace GroceryHelper.Llm;

public interface ILlmClient
{
    Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct);
    Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct);
    Task<IReadOnlyList<ProductCategoryAssignment>?> SuggestCategoriesAsync(
        IReadOnlyList<string> products,
        IReadOnlyList<string> categories,
        CancellationToken ct);
}
