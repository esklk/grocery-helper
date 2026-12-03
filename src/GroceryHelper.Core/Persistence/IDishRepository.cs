using GroceryHelper.Core.Catalog;

namespace GroceryHelper.Core.Persistence;

public interface IDishRepository
{
    IReadOnlyList<DishNameEntry> GetDishNames();
    IReadOnlyList<DishAlias> GetDishAliases(long dishId);
    Dish? GetDish(long id);
    IReadOnlyList<DishSummary> ListDishes(string? search);
    long SaveDish(long? id, string name, IReadOnlyList<Ingredient> ingredients);
    bool TryRenameDish(long id, string name);
    void AddSynonym(long dishId, string synonym);
    void DeleteDish(long id);
}
