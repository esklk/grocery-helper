namespace GroceryHelper.Telegram;

public sealed class TelegramOptions
{
    public string Token { get; set; } = "";
    public long[] AllowedUserIds { get; set; } = Array.Empty<long>();
}
