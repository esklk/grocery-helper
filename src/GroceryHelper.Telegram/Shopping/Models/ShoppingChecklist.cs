namespace GroceryHelper.Telegram.Shopping.Models;

public sealed class ShoppingChecklist
{
    public const int ItemsPerPage = 20;

    public string Token { get; set; } = "";
    public List<ShoppingChecklistItem> Items { get; set; } = new();
    public int? CopyMessageId { get; set; }
    public List<int> CopyMessageIds { get; set; } = new();
    public List<int> MessageIds { get; set; } = new();
    public bool? ShowCheckedItems { get; set; }
    public int CurrentPage { get; set; }
}
