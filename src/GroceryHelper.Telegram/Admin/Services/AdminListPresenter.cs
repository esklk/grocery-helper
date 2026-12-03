using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Admin.Models;
using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;
using GroceryHelper.Telegram.Session;
using GroceryHelper.Telegram.Session.States;

namespace GroceryHelper.Telegram.Admin.Services;

public sealed class AdminListPresenter<T>
{
    private const int PageSize = 20;

    private readonly ISessionStore _sessions;
    private readonly IMessenger _messenger;
    private readonly AdminListDefinition<T> _definition;
    private readonly Func<string?, IReadOnlyList<T>> _find;
    private readonly Func<T, long> _id;
    private readonly Func<T, string> _label;

    public AdminListPresenter(
        ISessionStore sessions,
        IMessenger messenger,
        AdminListDefinition<T> definition,
        Func<string?, IReadOnlyList<T>> find,
        Func<T, long> id,
        Func<T, string> label)
    {
        _sessions = sessions;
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
            var emptySession = SessionStorage.Load(_sessions, chatId);
            if (emptySession.AdminList?.Kind == _definition.Kind)
            {
                emptySession.AdminList = null;
                emptySession.ActiveInteraction = InteractionKind.None;
                SessionStorage.Save(_sessions, chatId, emptySession);
            }

            await _messenger.SendAsync(chatId, _definition.EmptyMessage, null, ct);
            return;
        }

        var pageCount = Math.Max(1, (items.Count + PageSize - 1) / PageSize);
        var session = SessionStorage.Load(_sessions, chatId);
        if (messageId is null || session.AdminList?.MessageId != messageId)
        {
            session.AdminList = new AdminListState
            {
                Kind = _definition.Kind,
                Token = Guid.NewGuid().ToString("N")[..8],
                Search = search,
                Page = page
            };
            session.ActiveInteraction = InteractionKind.AdminList;
        }
        else
        {
            session.AdminList!.Page = page;
        }
        var listState = session.AdminList!;

        var buttons = items
            .Skip(page * PageSize)
            .Take(PageSize)
            .Select(item => new Button(_label(item), $"{_definition.ItemCallbackPrefix}:{_id(item)}"))
            .ToList();
        if (page > 0)
        {
            buttons.Add(new Button("⬅️ Предыдущая", $"{_definition.PageCallbackPrefix}:{listState.Token}:{page - 1}"));
        }

        if (page + 1 < pageCount)
        {
            buttons.Add(new Button("Следующая ➡️", $"{_definition.PageCallbackPrefix}:{listState.Token}:{page + 1}"));
        }

        var html = $"{_definition.SelectionPrompt} ({page + 1}/{pageCount})";
        var keyboard = Buttons.Rows(buttons);
        if (messageId is { } id)
        {
            listState.MessageId = id;
            SessionStorage.Save(_sessions, chatId, session);
            await _messenger.EditMessageAsync(chatId, id, html, keyboard, ct);
        }
        else
        {
            listState.MessageId = await _messenger.SendAsync(chatId, html, keyboard, ct);
            SessionStorage.Save(_sessions, chatId, session);
        }
    }

    public async Task ChangePageAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_sessions, chatId);
        var listState = session.AdminList;
        if (parts.Length != 2 || messageId is null || listState?.MessageId != messageId ||
            listState.Kind != _definition.Kind || listState.Token != parts[0] ||
            !int.TryParse(parts[1], out var page))
        {
            await SendStaleCallbackAsync(chatId, ct);
            return;
        }

        var count = _find(listState.Search).Count;
        var pageCount = Math.Max(1, (count + PageSize - 1) / PageSize);
        if (page < 0 || page >= pageCount || (page != listState.Page - 1 && page != listState.Page + 1))
        {
            await SendStaleCallbackAsync(chatId, ct);
            return;
        }

        await ShowAsync(chatId, listState.Search ?? "", page, messageId, ct);
    }

    private Task SendStaleCallbackAsync(long chatId, CancellationToken ct)
        => _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
}
