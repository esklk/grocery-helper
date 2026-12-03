using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;
using GroceryHelper.Telegram.Session;
using GroceryHelper.Telegram.Session.States;

namespace GroceryHelper.Telegram.Admin.Services;

public sealed class CategoryOrderFlow
{
    private const string MoveCategoryUpPrefix = "cu";

    private readonly ICategoryRepository _categories;
    private readonly ISessionStore _sessions;
    private readonly IMessenger _messenger;

    public CategoryOrderFlow(ICategoryRepository categories, ISessionStore sessions, IMessenger messenger)
    {
        _categories = categories;
        _sessions = sessions;
        _messenger = messenger;
    }

    public async Task HandleCommandAsync(long chatId, CancellationToken ct = default)
    {
        if (!SessionStorage.TryStartModal(
                _sessions,
                chatId,
                InteractionKind.CategoryOrder,
                out var session))
        {
            await _messenger.SendAsync(
                chatId,
                "Сначала завершите текущее действие или отмените его командой /cancel.",
                null,
                ct);
            return;
        }

        SessionStorage.Save(_sessions, chatId, session);
        await ShowCategoriesAsync(chatId, ct);
    }

    public async Task<bool> TryHandleCallbackAsync(
        long chatId,
        string prefix,
        string argument,
        CancellationToken ct = default,
        int? messageId = null)
    {
        if (prefix != MoveCategoryUpPrefix)
        {
            return false;
        }

        var order = _categories.GetCategoryOrder().ToList();
        if (!int.TryParse(argument, out var index) || index <= 0 || index >= order.Count)
        {
            return true;
        }

        (order[index - 1], order[index]) = (order[index], order[index - 1]);
        _categories.SetCategoryOrder(order);
        await ShowCategoriesAsync(chatId, ct, messageId);
        return true;
    }

    private async Task ShowCategoriesAsync(long chatId, CancellationToken ct, int? messageId = null)
    {
        var order = _categories.GetCategoryOrder();
        const string body = "Порядок категорий (как вы идёте по магазину). Нажмите на категорию, чтобы поднять её выше:";
        var buttons = order
            .Select((name, index) => (name, index))
            .Select(item => new Button(
                item.index == 0 ? $"✅ {item.name}" : $"⬆ {item.name}",
                $"cu:{item.index}"));
        var keyboard = Buttons.Rows(buttons);
        if (messageId is { } id)
        {
            await _messenger.EditMessageAsync(chatId, id, body, keyboard, ct);
        }
        else
        {
            await _messenger.SendAsync(chatId, body, keyboard, ct);
        }
    }
}
