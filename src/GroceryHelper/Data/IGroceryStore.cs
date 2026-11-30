using GroceryHelper.Core;

namespace GroceryHelper.Data;

public interface IGroceryStore
{
    IReadOnlyList<DishNameEntry> GetDishNames();
    IReadOnlyList<DishAlias> GetDishAliases(long dishId);
    Dish? GetDish(long id);
    IReadOnlyList<DishSummary> ListDishes(string? search);
    long SaveDish(long? id, string name, IReadOnlyList<Ingredient> ingredients);
    bool TryRenameDish(long id, string name);
    void AddSynonym(long dishId, string synonym);
    void DeleteDish(long id);
    string? GetProductCategory(string product);
    void SetProductCategory(string product, string category);
    void SetProductCategories(IReadOnlyList<ProductCategoryAssignment> assignments);
    IReadOnlyList<ProductInfo> ListProducts(string? search);
    ProductInfo? GetProduct(long id);
    IReadOnlyList<DishSummary> GetDishesUsingProduct(long productId);
    bool TryRenameProduct(long id, string name);
    void DeleteProduct(long id);
    IReadOnlyList<string> GetCategoryOrder();
    void SetCategoryOrder(IReadOnlyList<string> order);
    int GetPortions();
    void SetPortions(int portions);
    string? GetSetting(string key);
    void SetSetting(string key, string value);
    bool TryMarkUpdateProcessed(long updateId);
    bool IsUserAuthorized(long userId);
    IReadOnlyList<long> GetAuthorizedUsers();
    bool IsEnrollmentBlocked(long userId);
    bool IsEnrollmentPending(long userId);
    void BeginEnrollment(long userId);
    int RecordEnrollmentFailure(long userId);
    void RegisterUser(long userId);
    string? LoadChecklist(long chatId);
    void SaveChecklist(long chatId, string json);
    void ClearChecklist(long chatId);
    string? LoadSession(long chatId);
    void SaveSession(long chatId, string json);
    void ClearSession(long chatId);
    void BackupTo(string path);
}
