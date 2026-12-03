using GroceryHelper.Telegram.Admin.Services;
using GroceryHelper.Telegram.Messaging.Services;

namespace GroceryHelper.Telegram.Bot;

public sealed class CommandRouter
{
    private readonly CommandHandler _handler;
    private readonly CategoryOrderFlow _categoryOrder;
    private readonly DishAdminFlow _dishAdmin;
    private readonly ProductAdminFlow _productAdmin;

    public CommandRouter(
        CommandHandler handler,
        CategoryOrderFlow categoryOrder,
        DishAdminFlow dishAdmin,
        ProductAdminFlow productAdmin)
    {
        _handler = handler;
        _categoryOrder = categoryOrder;
        _dishAdmin = dishAdmin;
        _productAdmin = productAdmin;
    }

    public async Task<bool> TryHandleTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default)
    {
        if (!text.StartsWith('/'))
        {
            if (await _dishAdmin.TryHandleTextAsync(chatId, text, ct))
            {
                return true;
            }

            if (await _productAdmin.TryHandleTextAsync(chatId, text, ct))
            {
                return true;
            }

            return false;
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
                await _categoryOrder.HandleCommandAsync(chatId, ct);
                break;
            case "/dishes":
                await _dishAdmin.HandleCommandAsync(chatId, argument, ct);
                break;
            case "/products":
                await _productAdmin.HandleCommandAsync(chatId, argument, ct);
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

    public async Task<bool> TryHandleButtonAsync(
        long chatId,
        string data,
        CancellationToken ct = default,
        int? messageId = null)
    {
        if (!CallbackDataParser.TryParse(data, out var callback))
        {
            return false;
        }

        if (await _categoryOrder.TryHandleCallbackAsync(
                chatId,
                callback.Prefix,
                callback.Argument,
                ct,
                messageId))
        {
            return true;
        }

        if (await _dishAdmin.TryHandleCallbackAsync(
                chatId,
                callback.Prefix,
                callback.Argument,
                ct,
                messageId))
        {
            return true;
        }

        return await _productAdmin.TryHandleCallbackAsync(
            chatId,
            callback.Prefix,
            callback.Argument,
            ct,
            messageId);
    }
}
