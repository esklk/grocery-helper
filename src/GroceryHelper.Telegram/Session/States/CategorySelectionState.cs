namespace GroceryHelper.Telegram.Session.States;

public sealed class CategorySelectionState
{
    public string? Product { get; set; }
    public int? PromptMessageId { get; set; }
}
