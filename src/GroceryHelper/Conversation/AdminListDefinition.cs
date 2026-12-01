namespace GroceryHelper.Conversation;

public sealed record AdminListDefinition<T>(
    AdminListKind Kind,
    string SelectionPrompt,
    string EmptyMessage,
    string PageCallbackPrefix,
    Func<string?, IReadOnlyList<T>> Find,
    Func<T, long> Id,
    Func<T, string> Label,
    string ItemCallbackPrefix);
