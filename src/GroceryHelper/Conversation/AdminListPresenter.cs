using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class AdminListPresenter<T>
{
    private const int PageSize = 20;

    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly AdminListDefinition<T> _definition;
    private readonly Func<string?, IReadOnlyList<T>> _find;
    private readonly Func<T, long> _id;
    private readonly Func<T, string> _label;

    public AdminListPresenter(
        IGroceryStore store,
        IMessenger messenger,
        AdminListDefinition<T> definition,
        Func<string?, IReadOnlyList<T>> find,
        Func<T, long> id,
        Func<T, string> label)
    {
        _store = store;
        _messenger = messenger;
        _definition = definition;
        _find = find;
        _id = id;
        _label = label;
    }

    public Task ShowAsync(long chatId, string search, CancellationToken ct)
        => ShowAsync(chatId, search, 0, null, ct);

    private async Task ShowAsync(
        long chatId,
        string search,
        int page,
        int? messageId,
        CancellationToken ct)
    {
        var items = _find(search);
        if (items.Count == 0 && messageId is null)
        {
            await _messenger.SendAsync(chatId, _definition.EmptyMessage, null, ct);
            return;
        }

        var pageCount = Math.Max(1, (items.Count + PageSize - 1) / PageSize);
        var session = SessionStorage.Load(_store, chatId);
        if (messageId is null || session.ListMessageId != messageId)
        {
            session.ListToken = Guid.NewGuid().ToString("N")[..8];
            session.ListKind = _definition.Kind;
            session.ListSearch = search;
            session.ListPage = page;
            session.AdminList = new AdminListState
            {
                Kind = _definition.Kind,
                Token = session.ListToken,
                Search = search,
                Page = page
            };
            session.ActiveInteraction = _definition.Kind == AdminListKind.Dishes
                ? InteractionKind.AdminDishList
                : InteractionKind.AdminProductList;
        }
        else
        {
            session.ListPage = page;
            if (session.AdminList is not null)
            {
                session.AdminList.Page = page;
            }
        }

        var buttons = items
            .Skip(page * PageSize)
            .Take(PageSize)
            .Select(item => new Button(_label(item), $"{_definition.ItemCallbackPrefix}:{_id(item)}"))
            .ToList();
        if (page > 0)
        {
            buttons.Add(new Button("⬅️ Предыдущая", $"{_definition.PageCallbackPrefix}:{session.ListToken}:{page - 1}"));
        }

        if (page + 1 < pageCount)
        {
            buttons.Add(new Button("Следующая ➡️", $"{_definition.PageCallbackPrefix}:{session.ListToken}:{page + 1}"));
        }

        var html = $"{_definition.SelectionPrompt} ({page + 1}/{pageCount})";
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

    public async Task ChangePageAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_store, chatId);
        if (parts.Length != 2 || messageId is null || session.ListMessageId != messageId ||
            session.ListKind != _definition.Kind || session.ListToken != parts[0] ||
            !int.TryParse(parts[1], out var page))
        {
            await SendStaleCallbackAsync(chatId, ct);
            return;
        }

        var count = _find(session.ListSearch).Count;
        var pageCount = Math.Max(1, (count + PageSize - 1) / PageSize);
        if (page < 0 || page >= pageCount || (page != session.ListPage - 1 && page != session.ListPage + 1))
        {
            await SendStaleCallbackAsync(chatId, ct);
            return;
        }

        await ShowAsync(chatId, session.ListSearch ?? "", page, messageId, ct);
    }

    private Task SendStaleCallbackAsync(long chatId, CancellationToken ct)
        => _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
}
