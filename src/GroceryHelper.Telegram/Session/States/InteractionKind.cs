namespace GroceryHelper.Telegram.Session.States;

public enum InteractionKind
{
    None,
    Planning,
    ConfirmingMatch,
    AwaitingIngredients,
    AwaitingCategory,
    EditingDish,
    ChoosingDishName,
    RenamingDish,
    RenamingProduct,
    ChoosingProductCategory,
    AdminList,
    CategoryOrder
}
