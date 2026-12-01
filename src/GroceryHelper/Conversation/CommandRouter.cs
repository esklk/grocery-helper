namespace GroceryHelper.Conversation;

public sealed class CommandRouter
{
    private readonly CommandHandler _handler;
    private readonly CategoryOrderFlow _categoryOrder;

    public CommandRouter(CommandHandler handler, CategoryOrderFlow categoryOrder)
    {
        _handler = handler;
        _categoryOrder = categoryOrder;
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
                await _categoryOrder.HandleCommandAsync(chatId, ct);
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

    public async Task<bool> TryHandleButtonAsync(
        long chatId,
        string data,
        CancellationToken ct = default,
        int? messageId = null)
    {
        var colon = data.IndexOf(':');
        if (colon < 0)
        {
            return false;
        }

        var prefix = data[..colon];
        var argument = data[(colon + 1)..];

        if (await _categoryOrder.TryHandleCallbackAsync(chatId, data, ct, messageId))
        {
            return true;
        }

        switch (prefix)
        {
            case "dp":
                await _handler.ChangeDishListPageAsync(chatId, argument, messageId, ct);
                return true;
            case "pp":
                await _handler.ChangeProductListPageAsync(chatId, argument, messageId, ct);
                return true;
            case "d":
                await _handler.ShowDishAsync(chatId, argument, ct, messageId);
                return true;
            case "de":
                await _handler.BeginEditAsync(chatId, argument, messageId, ct);
                return true;
            case "rn":
                await _handler.BeginRenameAsync(chatId, argument, messageId, ct);
                return true;
            case "ra":
                await _handler.RenameFromAliasAsync(chatId, argument, messageId, ct);
                return true;
            case "rp":
                await _handler.ChangeRenameAliasPageAsync(chatId, argument, messageId, ct);
                return true;
            case "dd":
                await _handler.AskDeleteAsync(chatId, argument, messageId, ct);
                return true;
            case "dx":
                await _handler.DeleteAsync(chatId, argument, messageId, ct);
                return true;
            case "p":
                await _handler.ShowProductAsync(chatId, argument, ct, messageId);
                return true;
            case "pc":
                await _handler.BeginProductCategoryAsync(chatId, argument, messageId, ct);
                return true;
            case "pn":
                await _handler.BeginProductRenameAsync(chatId, argument, messageId, ct);
                return true;
            case "pd":
                await _handler.AskProductDeleteAsync(chatId, argument, messageId, ct);
                return true;
            case "px":
                await _handler.DeleteProductAsync(chatId, argument, messageId, ct);
                return true;
            default:
                return false;
        }
    }
}
