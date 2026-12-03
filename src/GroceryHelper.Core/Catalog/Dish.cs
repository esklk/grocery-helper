namespace GroceryHelper.Core.Catalog;

public sealed record Dish(long Id, string Name, IReadOnlyList<Ingredient> Ingredients);
