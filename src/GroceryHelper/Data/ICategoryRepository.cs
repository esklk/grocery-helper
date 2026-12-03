namespace GroceryHelper.Data;

public interface ICategoryRepository
{
    IReadOnlyList<string> GetCategoryOrder();
    void SetCategoryOrder(IReadOnlyList<string> order);
}
