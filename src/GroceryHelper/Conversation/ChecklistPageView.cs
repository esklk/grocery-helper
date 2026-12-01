namespace GroceryHelper.Conversation;

internal sealed record ChecklistPageView(
    string Text,
    IReadOnlyList<IReadOnlyList<Button>> Keyboard);
