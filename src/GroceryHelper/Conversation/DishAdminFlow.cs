using System.Net;
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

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

    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly AdminListPresenter<DishSummary> _dishLists;
    private readonly DishEditCategorizationService _dishEditCategorization;

    public DishAdminFlow(
        IGroceryStore store,
        IMessenger messenger,
        AdminListPresenter<DishSummary> dishLists,
        DishEditCategorizationService dishEditCategorization)
    {
        _store = store;
        _messenger = messenger;
        _dishLists = dishLists;
        _dishEditCategorization = dishEditCategorization;
    }

    public Task HandleCommandAsync(long chatId, string argument, CancellationToken ct = default)
        => _dishLists.ShowAsync(chatId, argument, ct);

    public async Task<bool> TryHandleTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default,
        int? messageId = null)
    {
        var session = SessionStorage.Load(_store, chatId);
        if (session.Phase is not (Phase.RenamingDish or Phase.ChoosingDishName or Phase.EditingDish))
        {
            return false;
        }

        if (session.Phase == Phase.EditingDish)
        {
            await HandleEditAsync(chatId, session, text, messageId, ct);
        }
        else
        {
            await RenameDishFromTextAsync(chatId, session, text, ct);
        }

        return true;
    }

    public Task<bool> TryHandleCategoryCallbackAsync(
        long chatId,
        string prefix,
        string argument,
        CancellationToken ct)
        => _dishEditCategorization.TryHandleCategoryCallbackAsync(chatId, prefix, argument, ct);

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
            default:
                return false;
        }

        return true;
    }

    private async Task ShowDishAsync(long chatId, string argument, CancellationToken ct, int? messageId = null)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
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
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        SessionStorage.Save(_store, chatId, new Session { Phase = Phase.EditingDish, EditDishId = id });
        var current = dish.Ingredients.Count == 0
            ? ""
            : $"\n<pre>{Esc(IngredientTextParser.Format(dish.Ingredients))}</pre>";
        await _messenger.SendAsync(
            chatId,
            $"Отправьте новый список продуктов для <b>{Esc(dish.Name)}</b> целиком (по одному в строке, количество на 1 порцию). Отмена: /cancel.{current}",
            null,
            ct);
    }

    private async Task HandleEditAsync(
        long chatId,
        Session session,
        string text,
        int? messageId,
        CancellationToken ct)
    {
        var ingredients = IngredientTextParser.Parse(text);
        if (ingredients.Count == 0)
        {
            await _messenger.SendAsync(
                chatId,
                "Не увидел ни одного продукта. Отправьте новый список целиком или /cancel.",
                null,
                ct);
            return;
        }

        var dish = session.EditDishId is { } id ? _store.GetDish(id) : null;
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        _store.SaveDish(dish.Id, dish.Name, ingredients);
        await _dishEditCategorization.AfterDishEditedAsync(chatId, session, ingredients, ct);
        if (messageId is { } textMessageId)
        {
            await _messenger.DeleteMessageAsync(chatId, textMessageId, ct);
        }
    }

    private async Task BeginRenameAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        var session = new Session
        {
            Phase = Phase.RenamingDish,
            RenameDishId = id,
            RenameToken = Guid.NewGuid().ToString("N")[..12],
            RenameAliases = _store.GetDishAliases(id).ToList()
        };
        SessionStorage.Save(_store, chatId, session);
        session.RenamePromptMessageId = await ShowRenameOptionsAsync(chatId, dish, session, null, ct);
        SessionStorage.Save(_store, chatId, session);
    }

    private async Task<int> ShowRenameOptionsAsync(
        long chatId,
        Dish dish,
        Session session,
        int? messageId,
        CancellationToken ct)
    {
        var pageCount = Math.Max(1, (session.RenameAliases.Count + RenameAliasPageSize - 1) / RenameAliasPageSize);
        var buttons = session.RenameAliases
            .Skip(session.RenameAliasPage * RenameAliasPageSize)
            .Take(RenameAliasPageSize)
            .Select((alias, offset) => new Button(
                alias.DisplayName,
                $"ra:{dish.Id}:{session.RenameToken}:{session.RenameAliasPage * RenameAliasPageSize + offset}"))
            .ToList();

        if (session.RenameAliasPage > 0)
        {
            buttons.Add(new Button("⬅️ Предыдущие", $"rp:{dish.Id}:{session.RenameToken}:{session.RenameAliasPage - 1}"));
        }

        if (session.RenameAliasPage + 1 < pageCount)
        {
            buttons.Add(new Button("Следующие ➡️", $"rp:{dish.Id}:{session.RenameToken}:{session.RenameAliasPage + 1}"));
        }

        var prompt = session.RenameAliases.Count == 0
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
        var session = SessionStorage.Load(_store, chatId);
        if (parts.Length != 3 ||
            !long.TryParse(parts[0], out var dishId) ||
            !int.TryParse(parts[2], out var aliasIndex) ||
            !IsCurrentRenamePrompt(session, dishId, parts[1], messageId) ||
            aliasIndex < session.RenameAliasPage * RenameAliasPageSize ||
            aliasIndex >= Math.Min(
                session.RenameAliasPage * RenameAliasPageSize + RenameAliasPageSize,
                session.RenameAliases.Count))
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var dish = _store.GetDish(dishId);
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        var alias = session.RenameAliases[aliasIndex];
        if (!_store.TryRenameDish(dishId, alias.DisplayName))
        {
            await _messenger.SendAsync(chatId, "Это название уже используется другим блюдом.", null, ct);
            return;
        }

        await CompleteRenameAsync(chatId, dishId, messageId ?? session.RenamePromptMessageId, ct);
    }

    private async Task ChangeRenameAliasPageAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_store, chatId);
        if (parts.Length != 3 ||
            !long.TryParse(parts[0], out var dishId) ||
            !int.TryParse(parts[2], out var page) ||
            !IsCurrentRenamePrompt(session, dishId, parts[1], messageId))
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var pageCount = Math.Max(1, (session.RenameAliases.Count + RenameAliasPageSize - 1) / RenameAliasPageSize);
        var dish = _store.GetDish(dishId);
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        if (page < 0 || page >= pageCount)
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        session.RenameAliasPage = page;
        SessionStorage.Save(_store, chatId, session);
        await ShowRenameOptionsAsync(chatId, dish, session, messageId, ct);
    }

    private async Task RenameDishFromTextAsync(
        long chatId,
        Session session,
        string text,
        CancellationToken ct)
    {
        if (session.RenameDishId is not { } dishId || _store.GetDish(dishId) is null)
        {
            SessionStorage.Clear(_store, chatId);
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        var name = text.Trim();
        if (TextNormalizer.Normalize(name).Length == 0)
        {
            await _messenger.SendAsync(chatId, "Название не может быть пустым. Введите название ещё раз.", null, ct);
            return;
        }

        if (!_store.TryRenameDish(dishId, name))
        {
            await _messenger.SendAsync(chatId, "Это название уже используется другим блюдом. Введите другое.", null, ct);
            return;
        }

        await CompleteRenameAsync(chatId, dishId, session.RenamePromptMessageId, ct);
    }

    private async Task CompleteRenameAsync(
        long chatId,
        long dishId,
        int? messageId,
        CancellationToken ct)
    {
        SessionStorage.Clear(_store, chatId);
        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        var dish = _store.GetDish(dishId);
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await _messenger.SendAsync(chatId, DishInformation(dish, true), null, ct);
    }

    private static bool IsCurrentRenamePrompt(
        Session session,
        long dishId,
        string token,
        int? messageId)
        => (session.Phase is Phase.RenamingDish or Phase.ChoosingDishName) &&
           session.RenameDishId == dishId &&
           string.Equals(session.RenameToken, token, StringComparison.Ordinal) &&
           session.RenamePromptMessageId == messageId;

    private string DishInformation(Dish dish, bool renamed)
    {
        var body = dish.Ingredients.Count == 0
            ? "(продуктов нет)"
            : IngredientTextParser.Format(dish.Ingredients);
        var aliases = _store.GetDishAliases(dish.Id).Select(alias => alias.DisplayName).ToList();
        var aliasLine = aliases.Count == 0
            ? "Алиасы: нет."
            : $"Алиасы: {Esc(string.Join(", ", aliases))}.";
        var confirmation = renamed ? "Блюдо переименовано.\n" : "";
        return $"{confirmation}<b>{Esc(dish.Name)}</b>\n{aliasLine}\n" +
               $"Количества — на 1 порцию.\n<pre>{Esc(body)}</pre>";
    }

    private async Task AskDeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        await _messenger.SendAsync(
            chatId,
            $"Удалить блюдо <b>{Esc(dish.Name)}</b>? Это нельзя отменить.",
            Buttons.Rows(new[] { new Button("Да, удалить", $"dx:{id}") }),
            ct);
    }

    private async Task DeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        if (long.TryParse(argument, out var id) && _store.GetDish(id) is { } dish)
        {
            _store.DeleteDish(id);
            await DeleteMessageIfKnownAsync(chatId, messageId, ct);
            await _messenger.SendAsync(chatId, $"Блюдо <b>{Esc(dish.Name)}</b> удалено.", null, ct);
        }
        else
        {
            await _messenger.SendAsync(chatId, "Блюдо не найдено.", null, ct);
        }
    }

    private Task DeleteMessageIfKnownAsync(long chatId, int? messageId, CancellationToken ct)
        => messageId is { } id ? _messenger.DeleteMessageAsync(chatId, id, ct) : Task.CompletedTask;

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
