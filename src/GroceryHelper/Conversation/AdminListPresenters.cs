using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public static class AdminListPresenters
{
    public static AdminListPresenter<DishSummary> CreateDishes(
        IDishRepository dishes,
        ISessionStore sessions,
        IMessenger messenger)
    {
        var definition = new AdminListDefinition<DishSummary>(
            AdminListKind.Dishes,
            "Выберите блюдо:",
            "Блюд не найдено.",
            "dp",
            "d");
        return new AdminListPresenter<DishSummary>(
            sessions,
            messenger,
            definition,
            dishes.ListDishes,
            dish => dish.Id,
            dish => dish.Name);
    }

    public static AdminListPresenter<ProductInfo> CreateProducts(
        IProductRepository products,
        ISessionStore sessions,
        IMessenger messenger)
    {
        var definition = new AdminListDefinition<ProductInfo>(
            AdminListKind.Products,
            "Выберите продукт:",
            "Продуктов не найдено.",
            "pp",
            "p");
        return new AdminListPresenter<ProductInfo>(
            sessions,
            messenger,
            definition,
            products.ListProducts,
            product => product.Id,
            product => $"{product.Name} — {product.Category}");
    }
}
