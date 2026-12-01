namespace GroceryHelper.Core;

public sealed record ShoppingList(IReadOnlyList<ShoppingItem> Items, IReadOnlyList<string> CategoryOrder);
