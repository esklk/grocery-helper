using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public enum AdminListKind
{
    Dishes,
    Products
}

public sealed record AdminListDefinition<T>(
    AdminListKind Kind,
    string SelectionPrompt,
    string EmptyMessage,
    string PageCallbackPrefix,
    Func<string?, IReadOnlyList<T>> Find,
    Func<T, long> Id,
    Func<T, string> Label,
    string ItemCallbackPrefix);

public sealed class AdminListPresenter
{
    private const int PageSize = 20;

    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly AdminListDefinition<DishSummary> _dishes;
    private readonly AdminListDefinition<ProductInfo> _products;

    public AdminListPresenter(IGroceryStore store, IMessenger messenger)
    {
        _store = store;
        _messenger = messenger;
        _dishes = new AdminListDefinition<DishSummary>(
            AdminListKind.Dishes,
            "Выберите блюдо:",
            "Блюд не найдено.",
            "dp",
            store.ListDishes,
            dish => dish.Id,
            dish => dish.Name,
            "d");
        _products = new AdminListDefinition<ProductInfo>(
            AdminListKind.Products,
            "Выберите продукт:",
            "Продуктов не найдено.",
            "pp",
            store.ListProducts,
            product => product.Id,
            product => $"{product.Name} — {product.Category}",
            "p");
    }

    public Task ShowDishesAsync(long chatId, string search, CancellationToken ct)
        => ShowAsync(chatId, _dishes, search, 0, null, ct);

    public Task ShowProductsAsync(long chatId, string search, CancellationToken ct)
        => ShowAsync(chatId, _products, search, 0, null, ct);

    public Task ChangePageAsync(
        long chatId,
        string argument,
        AdminListKind kind,
        int? messageId,
        CancellationToken ct)
        => kind switch
        {
            AdminListKind.Dishes => ChangePageAsync(chatId, argument, _dishes, messageId, ct),
            AdminListKind.Products => ChangePageAsync(chatId, argument, _products, messageId, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown admin list kind.")
        };

    private async Task ShowAsync<T>(
        long chatId,
        AdminListDefinition<T> definition,
        string search,
        int page,
        int? messageId,
        CancellationToken ct)
    {
        var items = definition.Find(search);
        if (items.Count == 0 && messageId is null)
        {
            await _messenger.SendAsync(chatId, definition.EmptyMessage, null, ct);
            return;
        }

        var pageCount = Math.Max(1, (items.Count + PageSize - 1) / PageSize);
        var session = SessionStorage.Load(_store, chatId);
        if (messageId is null || session.ListMessageId != messageId)
        {
            session.ListToken = Guid.NewGuid().ToString("N")[..8];
            session.ListKind = definition.Kind;
            session.ListSearch = search;
            session.ListPage = page;
        }
        else
        {
            session.ListPage = page;
        }

        var buttons = items
            .Skip(page * PageSize)
            .Take(PageSize)
            .Select(item => new Button(definition.Label(item), $"{definition.ItemCallbackPrefix}:{definition.Id(item)}"))
            .ToList();
        if (page > 0)
            buttons.Add(new Button("⬅️ Предыдущая", $"{definition.PageCallbackPrefix}:{session.ListToken}:{page - 1}"));
        if (page + 1 < pageCount)
            buttons.Add(new Button("Следующая ➡️", $"{definition.PageCallbackPrefix}:{session.ListToken}:{page + 1}"));

        var html = $"{definition.SelectionPrompt} ({page + 1}/{pageCount})";
        var keyboard = Buttons.Rows(buttons);
        if (messageId is { } id)
        {
            session.ListMessageId = id;
            SessionStorage.Save(_store, chatId, session);
            await _messenger.EditMessageAsync(chatId, id, html, keyboard, ct);
        }
        else
        {
            session.ListMessageId = await _messenger.SendAsync(chatId, html, keyboard, ct);
            SessionStorage.Save(_store, chatId, session);
        }
    }

    private async Task ChangePageAsync<T>(
        long chatId,
        string argument,
        AdminListDefinition<T> definition,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_store, chatId);
        if (parts.Length != 2 || messageId is null || session.ListMessageId != messageId ||
            session.ListKind != definition.Kind || session.ListToken != parts[0] ||
            !int.TryParse(parts[1], out var page))
        {
            await SendStaleCallbackAsync(chatId, ct);
            return;
        }

        var count = definition.Find(session.ListSearch).Count;
        var pageCount = Math.Max(1, (count + PageSize - 1) / PageSize);
        if (page < 0 || page >= pageCount || (page != session.ListPage - 1 && page != session.ListPage + 1))
        {
            await SendStaleCallbackAsync(chatId, ct);
            return;
        }

        await ShowAsync(chatId, definition, session.ListSearch ?? "", page, messageId, ct);
    }

    private Task SendStaleCallbackAsync(long chatId, CancellationToken ct)
        => _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
}
