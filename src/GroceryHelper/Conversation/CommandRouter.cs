namespace GroceryHelper.Conversation;

public sealed class CommandRouter
{
    private readonly CommandHandler _handler;
    private readonly CategoryOrderFlow _categoryOrder;
    private readonly DishAdminFlow _dishAdmin;

    public CommandRouter(CommandHandler handler, CategoryOrderFlow categoryOrder, DishAdminFlow dishAdmin)
    {
        _handler = handler;
        _categoryOrder = categoryOrder;
        _dishAdmin = dishAdmin;
    }

    public async Task<bool> TryHandleTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default,
        int? messageId = null)
    {
        if (!text.StartsWith('/'))
        {
            if (await _dishAdmin.TryHandleTextAsync(chatId, text, ct, messageId))
            {
                return true;
            }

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
                await _categoryOrder.HandleCommandAsync(chatId, ct);
                break;
            case "/dishes":
                await _dishAdmin.HandleCommandAsync(chatId, argument, ct);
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

    public async Task<bool> TryHandleButtonAsync(
        long chatId,
        string data,
        CancellationToken ct = default,
        int? messageId = null)
    {
        if (!CallbackData.TryParse(data, out var callback))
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

        if (await _dishAdmin.TryHandleCategoryCallbackAsync(
                chatId,
                callback.Prefix,
                callback.Argument,
                ct))
        {
            return true;
        }

        switch (callback.Prefix)
        {
            case "dp":
                await _handler.ChangeDishListPageAsync(chatId, callback.Argument, messageId, ct);
                return true;
            case "pp":
                await _handler.ChangeProductListPageAsync(chatId, callback.Argument, messageId, ct);
                return true;
            case "p":
                await _handler.ShowProductAsync(chatId, callback.Argument, ct, messageId);
                return true;
            case "pc":
                await _handler.BeginProductCategoryAsync(chatId, callback.Argument, messageId, ct);
                return true;
            case "pn":
                await _handler.BeginProductRenameAsync(chatId, callback.Argument, messageId, ct);
                return true;
            case "pd":
                await _handler.AskProductDeleteAsync(chatId, callback.Argument, messageId, ct);
                return true;
            case "px":
                await _handler.DeleteProductAsync(chatId, callback.Argument, messageId, ct);
                return true;
            default:
                return false;
        }
    }
}
