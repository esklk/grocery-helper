namespace GroceryHelper.Core;

public sealed record ParsedLine(string Name, int Meals);

/// <summary>Quantity is per ONE portion; null = not specified. Unit: null = pieces, otherwise "г", "кг", "мл", "л", "уп".</summary>
public sealed record Ingredient(string Product, decimal? Quantity, string? Unit = null);

public sealed record Dish(long Id, string Name, IReadOnlyList<Ingredient> Ingredients);

public sealed record DishSummary(long Id, string Name);

/// <summary>NameKey is a normalized dish name or synonym.</summary>
public sealed record DishNameEntry(long DishId, string NameKey);

public sealed record DishAlias(string NameKey, string DisplayName);

public sealed record PlannedDish(Dish Dish, int Meals);

public sealed record ProductInfo(long Id, string Name, string Category);

public sealed record ProductCategoryAssignment(string Product, string Category);
