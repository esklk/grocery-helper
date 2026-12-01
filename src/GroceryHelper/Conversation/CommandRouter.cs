namespace GroceryHelper.Conversation;

public sealed class CommandRouter
{
    private readonly CommandHandler _handler;

    public CommandRouter(CommandHandler handler)
    {
        _handler = handler;
    }

    public async Task<bool> TryHandleTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default)
    {
        if (!text.StartsWith('/'))
        {
            return await _handler.TryHandleTextAsync(chatId, text, ct);
        }

        var space = text.IndexOf(' ');
        var command = (space < 0 ? text : text[..space]).ToLowerInvariant();
        var argument = space < 0 ? "" : text[(space + 1)..].Trim();
        var at = command.IndexOf('@');
        if (at >= 0)
        {
            command = command[..at];
        }

        switch (command)
        {
            case "/start":
            case "/help":
                await _handler.HandleHelpAsync(chatId, ct);
                break;
            case "/cancel":
                await _handler.HandleCancelAsync(chatId, ct);
                break;
            case "/portions":
                await _handler.PortionsAsync(chatId, argument, ct);
                break;
            case "/categories":
                await _handler.ShowCategoriesAsync(chatId, ct);
                break;
            case "/dishes":
                await _handler.HandleDishesAsync(chatId, argument, ct);
                break;
            case "/products":
                await _handler.HandleProductsAsync(chatId, argument, ct);
                break;
            case "/backup":
                await _handler.HandleBackupAsync(chatId, ct);
                break;
            default:
                await _handler.HandleUnknownCommandAsync(chatId, ct);
                break;
        }

        return true;
    }

    public Task<bool> TryHandleButtonAsync(
        long chatId,
        string data,
        CancellationToken ct = default,
        int? messageId = null)
        => _handler.TryHandleButtonAsync(chatId, data, ct, messageId);
}
