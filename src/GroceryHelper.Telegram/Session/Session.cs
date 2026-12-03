using GroceryHelper.Telegram.Session.States;

namespace GroceryHelper.Telegram.Session;

public sealed class Session
{
    public int Version { get; set; }
    public InteractionKind ActiveInteraction { get; set; }
    public PlanningState? Planning { get; set; }
    public CategorySelectionState? CategorySelection { get; set; }
    public DishEditState? DishEdit { get; set; }
    public DishRenameState? DishRename { get; set; }
    public ProductRenameState? ProductRename { get; set; }
    public AdminListState? AdminList { get; set; }
}
