namespace GroceryHelper.Telegram.Admin.Models;

public sealed record AdminListDefinition<T>(
    AdminListKind Kind,
    string SelectionPrompt,
    string EmptyMessage,
    string PageCallbackPrefix,
    string ItemCallbackPrefix);
