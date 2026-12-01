namespace GroceryHelper.Conversation;

public sealed class BotController
{
    private readonly ConversationEngine _engine;
    private readonly CommandHandler _commands;

    public BotController(ConversationEngine engine, CommandHandler commands)
    {
        _engine = engine;
        _commands = commands;
    }

    public async Task OnTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default,
        int? messageId = null)
    {
        if (await _commands.TryHandleAsync(chatId, text, ct))
        {
            return;
        }

        await _engine.OnTextAsync(chatId, text, ct, messageId);
    }

    public async Task OnButtonAsync(
        long chatId,
        string data,
        CancellationToken ct = default,
        int? messageId = null)
    {
        if (await _commands.TryHandleButtonAsync(chatId, data, ct, messageId))
        {
            return;
        }

        await _engine.OnButtonAsync(chatId, data, messageId, ct);
    }
}
