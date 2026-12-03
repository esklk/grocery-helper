using System.Text.Json.Serialization;
using GroceryHelper.Telegram.Admin.Models;

namespace GroceryHelper.Telegram.Session.States;

public sealed class AdminListState
{
    [JsonConverter(typeof(JsonStringEnumConverter<AdminListKind>))]
    public AdminListKind Kind { get; set; }
    public string Token { get; set; } = "";
    public string? Search { get; set; }
    public int Page { get; set; }
    public int? MessageId { get; set; }
}
