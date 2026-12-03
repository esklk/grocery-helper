using GroceryHelper.Telegram.Messaging.Services;

namespace GroceryHelper.Telegram.Bot;

internal static class MessageLifecycle
{
    public static Task DeleteIfKnownAsync(
        IMessenger messenger,
        long chatId,
        int? messageId,
        CancellationToken ct)
        => messageId is { } id
            ? messenger.DeleteMessageAsync(chatId, id, ct)
            : Task.CompletedTask;
}
