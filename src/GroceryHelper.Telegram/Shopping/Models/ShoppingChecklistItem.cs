namespace GroceryHelper.Telegram.Shopping.Models;

public sealed class ShoppingChecklistItem
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
    public bool Checked { get; set; }
}
