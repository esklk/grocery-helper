using GroceryHelper.Core;

namespace GroceryHelper.Conversation.State;

public sealed class DishRenameState
{
    public long DishId { get; set; }
    public string Token { get; set; } = "";
    public List<DishAlias> Aliases { get; set; } = new();
    public int AliasPage { get; set; }
    public int? PromptMessageId { get; set; }
}
