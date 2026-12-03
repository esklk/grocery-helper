using GroceryHelper.Telegram.Messaging.Models;

namespace GroceryHelper.Telegram.Shopping.Models;

public sealed record ChecklistPageView(
    string Text,
    IReadOnlyList<IReadOnlyList<Button>> Keyboard,
    IReadOnlyList<int> ItemIds);
