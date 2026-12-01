namespace GroceryHelper.Core;

public sealed record ShoppingItem(
    string Product,
    string Category,
    IReadOnlyList<Amount> Totals,
    IReadOnlyList<Source> UnquantifiedIn);
