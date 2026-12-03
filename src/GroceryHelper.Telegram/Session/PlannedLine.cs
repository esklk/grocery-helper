namespace GroceryHelper.Telegram.Session;

public sealed class PlannedLine
{
    public string Name { get; set; } = "";
    public int Meals { get; set; } = 1;
    public long? DishId { get; set; }
}
