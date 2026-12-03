using GroceryHelper.Telegram.Messaging.Models;

namespace GroceryHelper.Telegram.Tests.Support;

public sealed record Sent(
    int MessageId,
    long ChatId,
    string Html,
    IReadOnlyList<IReadOnlyList<Button>>? Keyboard,
    IReadOnlyList<string> ButtonData,
    IReadOnlyList<string> ButtonTexts);
