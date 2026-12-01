using System.Text.Json.Serialization;
using GroceryHelper.Core;

namespace GroceryHelper.Conversation;

public sealed class Session
{
    public InteractionKind ActiveInteraction { get; set; }
    public PlanningState? Planning { get; set; }
    public DishEditState? DishEdit { get; set; }
    public DishRenameState? DishRename { get; set; }
    public ProductRenameState? ProductRename { get; set; }
    public AdminListState? AdminList { get; set; }

    // These properties remain the compatibility view used by the extracted flows.
    // New persisted state is normalized through the concern states by SessionStorage.
    public Phase Phase { get; set; }
    public List<PlannedLine> Lines { get; set; } = new();
    public int Cursor { get; set; }
    public List<long> Candidates { get; set; } = new();
    public List<string> PendingProducts { get; set; } = new();
    public long? EditDishId { get; set; }
    public string? ProductForCategory { get; set; }
    public int? CategoryPromptMessageId { get; set; }
    public int? PlanStatusMessageId { get; set; }
    public string? PlanStatusText { get; set; }
    public int SkippedCount { get; set; }
    public long? RenameDishId { get; set; }
    public string? RenameToken { get; set; }
    public List<DishAlias> RenameAliases { get; set; } = new();
    public int RenameAliasPage { get; set; }
    public int? RenamePromptMessageId { get; set; }
    public string? ListToken { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter<AdminListKind>))]
    public AdminListKind? ListKind { get; set; }
    public string? ListSearch { get; set; }
    public int? ListMessageId { get; set; }
    public int ListPage { get; set; }
    public long? RenameProductId { get; set; }
    public int? RenameProductPromptMessageId { get; set; }
}
