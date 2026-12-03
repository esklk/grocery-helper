using GroceryHelper.Telegram.Messaging.Models;

namespace GroceryHelper.Telegram.Shopping.Models;

public sealed record ChecklistMessageView(
    string Text,
    IReadOnlyList<IReadOnlyList<Button>>? Keyboard);
