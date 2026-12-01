using System.Text.Json.Serialization;

namespace GroceryHelper.Conversation;

public sealed class PlanningState
{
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
}

public sealed class DishEditState
{
    public long DishId { get; set; }
}

public sealed class DishRenameState
{
    public long DishId { get; set; }
    public string Token { get; set; } = "";
    public List<Core.DishAlias> Aliases { get; set; } = new();
    public int AliasPage { get; set; }
    public int? PromptMessageId { get; set; }
}

public sealed class ProductRenameState
{
    public long ProductId { get; set; }
    public int? PromptMessageId { get; set; }
}

public sealed class AdminListState
{
    [JsonConverter(typeof(JsonStringEnumConverter<AdminListKind>))]
    public AdminListKind Kind { get; set; }
    public string Token { get; set; } = "";
    public string? Search { get; set; }
    public int Page { get; set; }
    public int? MessageId { get; set; }
}
