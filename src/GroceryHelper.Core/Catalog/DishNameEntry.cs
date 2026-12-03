namespace GroceryHelper.Core.Catalog;

/// <summary>NameKey is a normalized dish name or synonym.</summary>
public sealed record DishNameEntry(long DishId, string NameKey);
