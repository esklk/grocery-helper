using GroceryHelper.Core.Catalog;

namespace GroceryHelper.Core.Persistence;

public interface IProductRepository
{
    string? GetProductCategory(string product);
    void SetProductCategory(string product, string category);
    void SetProductCategories(IReadOnlyList<ProductCategoryAssignment> assignments);
    IReadOnlyList<ProductInfo> ListProducts(string? search);
    ProductInfo? GetProduct(long id);
    IReadOnlyList<DishSummary> GetDishesUsingProduct(long productId);
    bool TryRenameProduct(long id, string name);
    void DeleteProduct(long id);
}
