namespace GroceryHelper.Conversation;

public sealed record ChecklistPageView(
    string Text,
    IReadOnlyList<IReadOnlyList<Button>> Keyboard,
    IReadOnlyList<int> ItemIds);
