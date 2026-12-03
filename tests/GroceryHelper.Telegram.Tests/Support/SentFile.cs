namespace GroceryHelper.Telegram.Tests.Support;

public sealed record SentFile(long ChatId, string Path, string Caption, bool ExistedAtSend);
