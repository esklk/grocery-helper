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
