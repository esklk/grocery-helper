namespace GroceryHelper.Core.Shopping.Models;

public sealed record ShoppingItem(
    string Product,
    string Category,
    IReadOnlyList<Amount> Totals,
    IReadOnlyList<Source> UnquantifiedIn);
