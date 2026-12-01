using GroceryHelper.Data;
using GroceryHelper.Conversation.State;

namespace GroceryHelper.Conversation;

public sealed class CategoryOrderFlow
{
    private const string MoveCategoryUpPrefix = "cu";

    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;

    public CategoryOrderFlow(IGroceryStore store, IMessenger messenger)
    {
        _store = store;
        _messenger = messenger;
    }

    public async Task HandleCommandAsync(long chatId, CancellationToken ct = default)
    {
        if (!SessionStorage.TryStartModal(
                _store,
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

        SessionStorage.Save(_store, chatId, session);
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

        var order = _store.GetCategoryOrder().ToList();
        if (!int.TryParse(argument, out var index) || index <= 0 || index >= order.Count)
        {
            return true;
        }

        (order[index - 1], order[index]) = (order[index], order[index - 1]);
        _store.SetCategoryOrder(order);
        await ShowCategoriesAsync(chatId, ct, messageId);
        return true;
    }

    private async Task ShowCategoriesAsync(long chatId, CancellationToken ct, int? messageId = null)
    {
        var order = _store.GetCategoryOrder();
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
