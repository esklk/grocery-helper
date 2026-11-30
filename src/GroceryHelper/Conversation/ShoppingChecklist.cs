namespace GroceryHelper.Conversation;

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

public sealed class ShoppingChecklistItem
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
    public bool Checked { get; set; }
}
