namespace GroceryHelper.Core;

public sealed record Dish(long Id, string Name, IReadOnlyList<Ingredient> Ingredients);
