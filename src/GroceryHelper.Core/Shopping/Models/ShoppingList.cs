namespace GroceryHelper.Core.Shopping.Models;

public sealed record ShoppingList(IReadOnlyList<ShoppingItem> Items, IReadOnlyList<string> CategoryOrder);
