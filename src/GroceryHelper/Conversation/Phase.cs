namespace GroceryHelper.Conversation;

public enum Phase
{
    Idle,
    ConfirmingMatch,
    AwaitingIngredients,
    AwaitingCategory,
    EditingDish,
    ChoosingProductCategory,
    ChoosingDishName,
    RenamingDish,
    RenamingProduct
}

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
    AdminDishList,
    AdminProductList,
    CategoryOrder
}
