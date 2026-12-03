namespace GroceryHelper.Telegram.Session.States;

public sealed class ProductRenameState
{
    public long ProductId { get; set; }
    public int? PromptMessageId { get; set; }
}
