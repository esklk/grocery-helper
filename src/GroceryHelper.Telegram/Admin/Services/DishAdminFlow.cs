using System.Net;
using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Parsing;
using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Admin.Models;
using GroceryHelper.Telegram.Bot;
using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;
using GroceryHelper.Telegram.Session;
using GroceryHelper.Telegram.Session.States;

namespace GroceryHelper.Telegram.Admin.Services;

public sealed class DishAdminFlow
{
    private const int RenameAliasPageSize = 15;
    private const string ShowDishPrefix = "d";
    private const string BeginEditPrefix = "de";
    private const string BeginRenamePrefix = "rn";
    private const string RenameFromAliasPrefix = "ra";
    private const string ChangeRenameAliasPagePrefix = "rp";
    private const string AskDeletePrefix = "dd";
    private const string DeletePrefix = "dx";
    private const string ListPagePrefix = "dp";

    private readonly IDishRepository _dishes;
    private readonly ISessionStore _sessions;
    private readonly IMessenger _messenger;
    private readonly AdminListPresenter<DishSummary> _dishLists;

    public DishAdminFlow(
        IDishRepository dishes,
        ISessionStore sessions,
        IMessenger messenger,
        AdminListPresenter<DishSummary> dishLists)
    {
        _dishes = dishes;
        _sessions = sessions;
        _messenger = messenger;
        _dishLists = dishLists;
    }

    public async Task HandleCommandAsync(long chatId, string argument, CancellationToken ct = default)
    {
        if (!SessionStorage.TryStartModal(
                _sessions,
                chatId,
                InteractionKind.AdminList,
                out var session))
        {
            await _messenger.SendAsync(
                chatId,
                "Сначала завершите текущее действие или отмените его командой /cancel.",
                null,
                ct);
            return;
        }

        session.AdminList = new AdminListState
        {
            Kind = AdminListKind.Dishes,
            Search = argument
        };
        SessionStorage.Save(_sessions, chatId, session);
        await _dishLists.ShowAsync(chatId, argument, ct);
    }

    public async Task<bool> TryHandleTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default)
    {
        var session = SessionStorage.Load(_sessions, chatId);
        if (session.ActiveInteraction is not (InteractionKind.RenamingDish or InteractionKind.ChoosingDishName))
        {
            return false;
        }

        await RenameDishFromTextAsync(chatId, session, text, ct);
        return true;
    }

    public async Task<bool> TryHandleCallbackAsync(
        long chatId,
        string prefix,
        string argument,
        CancellationToken ct = default,
        int? messageId = null)
    {
        switch (prefix)
        {
            case ShowDishPrefix:
                await ShowDishAsync(chatId, argument, ct, messageId);
                break;
            case BeginEditPrefix:
                await BeginEditAsync(chatId, argument, messageId, ct);
                break;
            case BeginRenamePrefix:
                await BeginRenameAsync(chatId, argument, messageId, ct);
                break;
            case RenameFromAliasPrefix:
                await RenameFromAliasAsync(chatId, argument, messageId, ct);
                break;
            case ChangeRenameAliasPagePrefix:
                await ChangeRenameAliasPageAsync(chatId, argument, messageId, ct);
                break;
            case AskDeletePrefix:
                await AskDeleteAsync(chatId, argument, messageId, ct);
                break;
            case DeletePrefix:
                await DeleteAsync(chatId, argument, messageId, ct);
                break;
            case ListPagePrefix:
                await _dishLists.ChangePageAsync(chatId, argument, messageId, ct);
                break;
            default:
                return false;
        }

        return true;
    }

    private async Task ShowDishAsync(long chatId, string argument, CancellationToken ct, int? messageId = null)
    {
        var dish = long.TryParse(argument, out var id) ? _dishes.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await MessageLifecycle.DeleteIfKnownAsync(_messenger, chatId, messageId, ct);
        var keyboard = Buttons.Rows(
            new[]
            {
                new Button("✏️ Править", $"de:{id}"),
                new Button("✏️ Название", $"rn:{id}"),
                new Button("🗑 Удалить", $"dd:{id}")
            },
            2);
        await _messenger.SendAsync(chatId, DishInformation(dish, false), keyboard, ct);
    }

    private async Task BeginEditAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _dishes.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        if (!SessionStorage.TryStartModal(
                _sessions,
                chatId,
                InteractionKind.EditingDish,
                out var session))
        {
            await _messenger.SendAsync(
                chatId,
                "Сначала завершите текущее действие или отмените его командой /cancel.",
                null,
                ct);
            return;
        }

        await MessageLifecycle.DeleteIfKnownAsync(_messenger, chatId, messageId, ct);
        session.ActiveInteraction = InteractionKind.EditingDish;
        session.DishEdit = new DishEditState { DishId = id };
        session.AdminList = null;
        session.DishRename = null;
        session.ProductRename = null;
        session.Planning = null;
        session.CategorySelection = null;
        SessionStorage.Save(_sessions, chatId, session);
        var current = dish.Ingredients.Count == 0
            ? ""
            : $"\n<pre>{Esc(IngredientTextParser.Format(dish.Ingredients))}</pre>";
        await _messenger.SendAsync(
            chatId,
            $"Отправьте новый список продуктов для <b>{Esc(dish.Name)}</b> целиком (по одному в строке, количество на 1 порцию). Отмена: /cancel.{current}",
            null,
            ct);
    }

    private async Task BeginRenameAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _dishes.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        if (!SessionStorage.TryStartModal(
                _sessions,
                chatId,
                InteractionKind.RenamingDish,
                out var session))
        {
            await _messenger.SendAsync(
                chatId,
                "Сначала завершите текущее действие или отмените его командой /cancel.",
                null,
                ct);
            return;
        }

        await MessageLifecycle.DeleteIfKnownAsync(_messenger, chatId, messageId, ct);
        session.ActiveInteraction = InteractionKind.RenamingDish;
        session.DishRename = new DishRenameState
        {
            DishId = id,
            Token = Guid.NewGuid().ToString("N")[..12],
            Aliases = _dishes.GetDishAliases(id).ToList()
        };
        session.AdminList = null;
        session.DishEdit = null;
        session.ProductRename = null;
        session.Planning = null;
        session.CategorySelection = null;
        SessionStorage.Save(_sessions, chatId, session);
        session.DishRename!.PromptMessageId = await ShowRenameOptionsAsync(chatId, dish, session, null, ct);
        SessionStorage.Save(_sessions, chatId, session);
    }

    private async Task<int> ShowRenameOptionsAsync(
        long chatId,
        Dish dish,
        Session.Session session,
        int? messageId,
        CancellationToken ct)
    {
        var rename = session.DishRename!;
        var pageCount = Math.Max(1, (rename.Aliases.Count + RenameAliasPageSize - 1) / RenameAliasPageSize);
        var buttons = rename.Aliases
            .Skip(rename.AliasPage * RenameAliasPageSize)
            .Take(RenameAliasPageSize)
            .Select((alias, offset) => new Button(
                alias.DisplayName,
                $"ra:{dish.Id}:{rename.Token}:{rename.AliasPage * RenameAliasPageSize + offset}"))
            .ToList();

        if (rename.AliasPage > 0)
        {
            buttons.Add(new Button("⬅️ Предыдущие", $"rp:{dish.Id}:{rename.Token}:{rename.AliasPage - 1}"));
        }

        if (rename.AliasPage + 1 < pageCount)
        {
            buttons.Add(new Button("Следующие ➡️", $"rp:{dish.Id}:{rename.Token}:{rename.AliasPage + 1}"));
        }

        var prompt = rename.Aliases.Count == 0
            ? $"Основное название блюда: <b>{Esc(dish.Name)}</b>.\nВведите новое название или отмените действие (/cancel)."
            : $"Основное название блюда: <b>{Esc(dish.Name)}</b>.\nВыберите алиас, чтобы сделать его основным, введите новое название или отмените действие (/cancel).";
        var keyboard = buttons.Count == 0 ? null : Buttons.Rows(buttons);
        if (messageId is { } existingMessageId)
        {
            await _messenger.EditMessageAsync(chatId, existingMessageId, prompt, keyboard, ct);
            return existingMessageId;
        }

        return await _messenger.SendAsync(chatId, prompt, keyboard, ct);
    }

    private async Task RenameFromAliasAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_sessions, chatId);
        if (parts.Length != 3 ||
            !long.TryParse(parts[0], out var dishId) ||
            !int.TryParse(parts[2], out var aliasIndex) ||
            !IsCurrentRenamePrompt(session, dishId, parts[1], messageId) ||
            aliasIndex < session.DishRename!.AliasPage * RenameAliasPageSize ||
            aliasIndex >= Math.Min(
                session.DishRename.AliasPage * RenameAliasPageSize + RenameAliasPageSize,
                session.DishRename.Aliases.Count))
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var dish = _dishes.GetDish(dishId);
        if (dish is null)
        {
            SessionStorage.Clear(_sessions, chatId);
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        var alias = session.DishRename!.Aliases[aliasIndex];
        if (!_dishes.TryRenameDish(dishId, alias.DisplayName))
        {
            await _messenger.SendAsync(chatId, "Это название уже используется другим блюдом.", null, ct);
            return;
        }

        await CompleteRenameAsync(chatId, dishId, messageId ?? session.DishRename!.PromptMessageId, ct);
    }

    private async Task ChangeRenameAliasPageAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_sessions, chatId);
        if (parts.Length != 3 ||
            !long.TryParse(parts[0], out var dishId) ||
            !int.TryParse(parts[2], out var page) ||
            !IsCurrentRenamePrompt(session, dishId, parts[1], messageId))
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var rename = session.DishRename!;
        var pageCount = Math.Max(1, (rename.Aliases.Count + RenameAliasPageSize - 1) / RenameAliasPageSize);
        var dish = _dishes.GetDish(dishId);
        if (dish is null)
        {
            SessionStorage.Clear(_sessions, chatId);
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        if (page < 0 || page >= pageCount)
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        rename.AliasPage = page;
        SessionStorage.Save(_sessions, chatId, session);
        await ShowRenameOptionsAsync(chatId, dish, session, messageId, ct);
    }

    private async Task RenameDishFromTextAsync(
        long chatId,
        Session.Session session,
        string text,
        CancellationToken ct)
    {
        if (session.DishRename is not { } rename || _dishes.GetDish(rename.DishId) is null)
        {
            SessionStorage.Clear(_sessions, chatId);
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        if (!RenameInputValidator.TryGetName(text, out var name))
        {
            await _messenger.SendAsync(chatId, "Название не может быть пустым. Введите название ещё раз.", null, ct);
            return;
        }

        if (!_dishes.TryRenameDish(rename.DishId, name))
        {
            await _messenger.SendAsync(chatId, "Это название уже используется другим блюдом. Введите другое.", null, ct);
            return;
        }

        await CompleteRenameAsync(chatId, rename.DishId, rename.PromptMessageId, ct);
    }

    private async Task CompleteRenameAsync(
        long chatId,
        long dishId,
        int? messageId,
        CancellationToken ct)
    {
        SessionStorage.Clear(_sessions, chatId);
        await MessageLifecycle.DeleteIfKnownAsync(_messenger, chatId, messageId, ct);
        var dish = _dishes.GetDish(dishId);
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await _messenger.SendAsync(chatId, DishInformation(dish, true), null, ct);
    }

    private static bool IsCurrentRenamePrompt(
        Session.Session session,
        long dishId,
        string token,
        int? messageId)
        => session.ActiveInteraction is InteractionKind.RenamingDish or InteractionKind.ChoosingDishName &&
           session.DishRename is { } rename &&
           rename.DishId == dishId &&
           string.Equals(rename.Token, token, StringComparison.Ordinal) &&
           rename.PromptMessageId == messageId;

    private string DishInformation(Dish dish, bool renamed)
    {
        var body = dish.Ingredients.Count == 0
            ? "(продуктов нет)"
            : IngredientTextParser.Format(dish.Ingredients);
        var aliases = _dishes.GetDishAliases(dish.Id).Select(alias => alias.DisplayName).ToList();
        var aliasLine = aliases.Count == 0
            ? "Алиасы: нет."
            : $"Алиасы: {Esc(string.Join(", ", aliases))}.";
        var confirmation = renamed ? "Блюдо переименовано.\n" : "";
        return $"{confirmation}<b>{Esc(dish.Name)}</b>\n{aliasLine}\n" +
               $"Количества — на 1 порцию.\n<pre>{Esc(body)}</pre>";
    }

    private async Task AskDeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _dishes.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await MessageLifecycle.DeleteIfKnownAsync(_messenger, chatId, messageId, ct);
        await _messenger.SendAsync(
            chatId,
            $"Удалить блюдо <b>{Esc(dish.Name)}</b>? Это нельзя отменить.",
            Buttons.Rows(new[] { new Button("Да, удалить", $"dx:{id}") }),
            ct);
    }

    private async Task DeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        if (long.TryParse(argument, out var id) && _dishes.GetDish(id) is { } dish)
        {
            _dishes.DeleteDish(id);
            await MessageLifecycle.DeleteIfKnownAsync(_messenger, chatId, messageId, ct);
            await _messenger.SendAsync(chatId, $"Блюдо <b>{Esc(dish.Name)}</b> удалено.", null, ct);
        }
        else
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
        }
    }

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
