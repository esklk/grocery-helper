namespace GroceryHelper.Core.Persistence;

public interface ICategoryRepository
{
    IReadOnlyList<string> GetCategoryOrder();
    void SetCategoryOrder(IReadOnlyList<string> order);
}
