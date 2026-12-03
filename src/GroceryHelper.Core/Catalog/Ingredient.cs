namespace GroceryHelper.Core.Catalog;

/// <summary>Quantity is per one portion; null means unspecified. Units are null for pieces, otherwise "г", "кг", "мл", "л", or "уп".</summary>
public sealed record Ingredient(string Product, decimal? Quantity, string? Unit = null);
