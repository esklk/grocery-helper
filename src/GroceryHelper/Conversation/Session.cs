using System.Text.Json;
using System.Text.Json.Serialization;
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public enum Phase
{
    Idle,
    ConfirmingMatch,
    AwaitingIngredients,
    AwaitingCategory,
    EditingDish,
    ChoosingProductCategory,
    ChoosingDishName,
    RenamingDish,
    RenamingProduct
}

public sealed class PlannedLine
{
    public string Name { get; set; } = "";
    public int Meals { get; set; } = 1;
    public long? DishId { get; set; }
}

public sealed class Session
{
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

public static class SessionStorage
{
    public static Session Load(IGroceryStore store, long chatId)
    {
        var json = store.LoadSession(chatId);
        if (json is null)
        {
            return new Session();
        }

        try
        {
            return JsonSerializer.Deserialize<Session>(json) ?? new Session();
        }
        catch (JsonException)
        {
            return new Session();
        }
    }

    public static void Save(IGroceryStore store, long chatId, Session session)
        => store.SaveSession(chatId, JsonSerializer.Serialize(session));

    public static void Clear(IGroceryStore store, long chatId) => store.ClearSession(chatId);
}
