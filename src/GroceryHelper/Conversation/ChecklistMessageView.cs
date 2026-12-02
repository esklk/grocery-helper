namespace GroceryHelper.Conversation;

public sealed record ChecklistMessageView(
    string Text,
    IReadOnlyList<IReadOnlyList<Button>>? Keyboard);
