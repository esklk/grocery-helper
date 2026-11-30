using System.Net;
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class CommandHandler
{
    private const int RenameAliasPageSize = 15;
    private const int ListPageSize = 20;
    private const string HelpText =
        "Пришлите список блюд на неделю, и я соберу список покупок.\n\n" +
        "/dishes [поиск] — блюда: смотреть, править, удалять\n" +
        "/products [поиск] — продукты и их категории\n" +
        "/categories — порядок категорий (как вы ходите по магазину)\n" +
        "/portions [N] — порций на приём (сейчас по умолчанию 2)\n" +
        "/backup — прислать копию базы\n" +
        "/cancel — прервать текущий диалог";

    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly BackupRunner _backup;

    public CommandHandler(IGroceryStore store, IMessenger messenger, BackupRunner backup)
    {
        _store = store;
        _messenger = messenger;
        _backup = backup;
    }

    public async Task<bool> TryHandleAsync(long chatId, string text, CancellationToken ct = default)
    {
        if (!text.StartsWith('/'))
        {
            var session = SessionStorage.Load(_store, chatId);
            if (session.Phase is not (Phase.RenamingDish or Phase.ChoosingDishName or Phase.RenamingProduct)) return false;

            if (session.Phase == Phase.RenamingProduct)
                await RenameProductFromTextAsync(chatId, session, text, ct);
            else
                await RenameDishFromTextAsync(chatId, session, text, ct);
            return true;
        }

        var space = text.IndexOf(' ');
        var command = (space < 0 ? text : text[..space]).ToLowerInvariant();
        var argument = space < 0 ? "" : text[(space + 1)..].Trim();
        var at = command.IndexOf('@');
        if (at >= 0) command = command[..at];

        switch (command)
        {
            case "/start":
            case "/help":
                await Send(chatId, HelpText, null, ct);
                break;
            case "/cancel":
                SessionStorage.Clear(_store, chatId);
                await Send(chatId, "Отменено.", null, ct);
                break;
            case "/portions":
                await PortionsAsync(chatId, argument, ct);
                break;
            case "/categories":
                await ShowCategoriesAsync(chatId, ct);
                break;
            case "/dishes":
                await ListDishesAsync(chatId, argument, ct);
                break;
            case "/products":
                await ListProductsAsync(chatId, argument, ct);
                break;
            case "/backup":
                await _backup.SendBackupAsync(chatId, ct);
                break;
            default:
                await Send(chatId, "Неизвестная команда. Список команд: /help", null, ct);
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
        if (colon < 0) return false;
        var prefix = data[..colon];
        var argument = data[(colon + 1)..];

        switch (prefix)
        {
            case "dp":
                await ChangeListPageAsync(chatId, argument, "dishes", messageId, ct);
                return true;
            case "pp":
                await ChangeListPageAsync(chatId, argument, "products", messageId, ct);
                return true;
            case "d":
                await ShowDishAsync(chatId, argument, ct, messageId);
                return true;
            case "de":
                await BeginEditAsync(chatId, argument, messageId, ct);
                return true;
            case "rn":
                await BeginRenameAsync(chatId, argument, messageId, ct);
                return true;
            case "ra":
                await RenameFromAliasAsync(chatId, argument, messageId, ct);
                return true;
            case "rp":
                await ChangeRenameAliasPageAsync(chatId, argument, messageId, ct);
                return true;
            case "rnew":
                await BeginCustomRenameAsync(chatId, argument, messageId, ct);
                return true;
            case "dd":
                await AskDeleteAsync(chatId, argument, messageId, ct);
                return true;
            case "dx":
                await DeleteAsync(chatId, argument, messageId, ct);
                return true;
            case "cu":
                await MoveCategoryUpAsync(chatId, argument, messageId, ct);
                return true;
            case "p":
                await ShowProductAsync(chatId, argument, ct, messageId);
                return true;
            case "pc":
                await BeginProductCategoryAsync(chatId, argument, messageId, ct);
                return true;
            case "pn":
                await BeginProductRenameAsync(chatId, argument, messageId, ct);
                return true;
            case "pd":
                await AskProductDeleteAsync(chatId, argument, messageId, ct);
                return true;
            case "px":
                await DeleteProductAsync(chatId, argument, messageId, ct);
                return true;
            default:
                return false;
        }
    }

    private async Task PortionsAsync(long chatId, string argument, CancellationToken ct)
    {
        if (argument.Length == 0)
        {
            await Send(chatId, $"Порций на приём: {_store.GetPortions()}. Изменить: /portions 3", null, ct);
            return;
        }

        if (!int.TryParse(argument, out var portions) || portions is < 1 or > 10)
        {
            await Send(chatId, "Укажите число порций от 1 до 10, например: /portions 2", null, ct);
            return;
        }

        _store.SetPortions(portions);
        await Send(chatId, $"Порций на приём: {portions}.", null, ct);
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
            await _messenger.EditMessageAsync(chatId, id, body, keyboard, ct);
        else
            await Send(chatId, body, keyboard, ct);
    }

    private async Task MoveCategoryUpAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var order = _store.GetCategoryOrder().ToList();
        if (!int.TryParse(argument, out var index) || index <= 0 || index >= order.Count) return;

        (order[index - 1], order[index]) = (order[index], order[index - 1]);
        _store.SetCategoryOrder(order);
        await ShowCategoriesAsync(chatId, ct, messageId);
    }

    private async Task ListDishesAsync(long chatId, string search, CancellationToken ct)
    {
        var dishes = _store.ListDishes(search);
        if (dishes.Count == 0)
        {
            await Send(chatId, "Блюд не найдено.", null, ct);
            return;
        }

        await ShowPagedListAsync(chatId, "dishes", search, 0, null, ct);
    }

    private async Task ShowPagedListAsync(
        long chatId,
        string kind,
        string search,
        int page,
        int? messageId,
        CancellationToken ct)
    {
        var session = SessionStorage.Load(_store, chatId);
        if (messageId is null || session.ListMessageId != messageId)
        {
            session.ListToken = Guid.NewGuid().ToString("N")[..8];
            session.ListKind = kind;
            session.ListSearch = search;
            session.ListPage = page;
        }
        else
        {
            session.ListPage = page;
        }

        var buttons = new List<Button>();
        string prompt;
        int count;
        if (kind == "dishes")
        {
            var items = _store.ListDishes(search);
            count = items.Count;
            buttons.AddRange(items.Skip(page * ListPageSize).Take(ListPageSize)
                .Select(dish => new Button(dish.Name, $"d:{dish.Id}")));
            prompt = "Выберите блюдо:";
        }
        else
        {
            var items = _store.ListProducts(search);
            count = items.Count;
            buttons.AddRange(items.Skip(page * ListPageSize).Take(ListPageSize)
                .Select(product => new Button($"{product.Name} — {product.Category}", $"p:{product.Id}")));
            prompt = "Выберите продукт:";
        }

        var pageCount = Math.Max(1, (count + ListPageSize - 1) / ListPageSize);
        if (page > 0) buttons.Add(new Button("⬅️ Предыдущая", $"{(kind == "dishes" ? "dp" : "pp")}:{session.ListToken}:{page - 1}"));
        if (page + 1 < pageCount) buttons.Add(new Button("Следующая ➡️", $"{(kind == "dishes" ? "dp" : "pp")}:{session.ListToken}:{page + 1}"));
        var html = $"{prompt} ({page + 1}/{pageCount})";
        var keyboard = Buttons.Rows(buttons);
        if (messageId is { } id)
        {
            session.ListMessageId = id;
            SessionStorage.Save(_store, chatId, session);
            await _messenger.EditMessageAsync(chatId, id, html, keyboard, ct);
        }
        else
        {
            session.ListMessageId = await Send(chatId, html, keyboard, ct);
            SessionStorage.Save(_store, chatId, session);
        }
    }

    private async Task ChangeListPageAsync(
        long chatId,
        string argument,
        string kind,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_store, chatId);
        if (parts.Length != 2 || messageId is null || session.ListMessageId != messageId ||
            session.ListKind != kind || session.ListToken != parts[0] || !int.TryParse(parts[1], out var page))
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var count = kind == "dishes" ? _store.ListDishes(session.ListSearch).Count : _store.ListProducts(session.ListSearch).Count;
        var pageCount = Math.Max(1, (count + ListPageSize - 1) / ListPageSize);
        if (page < 0 || page >= pageCount || (page != session.ListPage - 1 && page != session.ListPage + 1))
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }
        await ShowPagedListAsync(chatId, kind, session.ListSearch ?? "", page, messageId, ct);
    }

    private async Task ShowDishAsync(long chatId, string argument, CancellationToken ct, int? messageId = null)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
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
        await Send(chatId, DishInformation(dish, false), keyboard, ct);
    }

    private async Task BeginEditAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        SessionStorage.Save(_store, chatId, new Session { Phase = Phase.EditingDish, EditDishId = id });
        var current = dish.Ingredients.Count == 0
            ? ""
            : $"\n<pre>{Esc(IngredientTextParser.Format(dish.Ingredients))}</pre>";
        await Send(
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
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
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
            buttons.Add(new Button("⬅️ Предыдущие", $"rp:{dish.Id}:{session.RenameToken}:{session.RenameAliasPage - 1}"));
        if (session.RenameAliasPage + 1 < pageCount)
            buttons.Add(new Button("Следующие ➡️", $"rp:{dish.Id}:{session.RenameToken}:{session.RenameAliasPage + 1}"));

        var prompt = session.RenameAliases.Count == 0
            ? $"Основное название блюда: <b>{Esc(dish.Name)}</b>.\nВведите новое название или отмените действие (/cancel)."
            : $"Основное название блюда: <b>{Esc(dish.Name)}</b>.\nВыберите алиас, чтобы сделать его основным, введите новое название или отмените действие (/cancel).";
        var keyboard = buttons.Count == 0 ? null : Buttons.Rows(buttons);
        if (messageId is { } existingMessageId)
        {
            await _messenger.EditMessageAsync(chatId, existingMessageId, prompt, keyboard, ct);
            return existingMessageId;
        }

        return await Send(chatId, prompt, keyboard, ct);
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
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var dish = _store.GetDish(dishId);
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        var alias = session.RenameAliases[aliasIndex];
        if (!_store.TryRenameDish(dishId, alias.DisplayName))
        {
            await Send(chatId, "Это название уже используется другим блюдом.", null, ct);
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
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var pageCount = Math.Max(1, (session.RenameAliases.Count + RenameAliasPageSize - 1) / RenameAliasPageSize);
        var dish = _store.GetDish(dishId);
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        if (page < 0 || page >= pageCount)
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        session.RenameAliasPage = page;
        SessionStorage.Save(_store, chatId, session);
        await ShowRenameOptionsAsync(chatId, dish, session, messageId, ct);
    }

    private async Task BeginCustomRenameAsync(
        long chatId,
        string argument,
        int? messageId,
        CancellationToken ct)
    {
        var parts = argument.Split(':');
        var session = SessionStorage.Load(_store, chatId);
        if (parts.Length != 2 ||
            !long.TryParse(parts[0], out var dishId) ||
            !IsCurrentRenamePrompt(session, dishId, parts[1], messageId))
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var dish = _store.GetDish(dishId);
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        var prompt = $"Введите новое название или отмените действие (/cancel).";
        if (session.RenamePromptMessageId is { } promptId)
            await _messenger.EditMessageAsync(chatId, promptId, prompt, null, ct);
        else
            session.RenamePromptMessageId = await Send(chatId, prompt, null, ct);

        session.Phase = Phase.RenamingDish;
        SessionStorage.Save(_store, chatId, session);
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
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        var name = text.Trim();
        if (TextNormalizer.Normalize(name).Length == 0)
        {
            await Send(chatId, "Название не может быть пустым. Введите название ещё раз.", null, ct);
            return;
        }

        if (!_store.TryRenameDish(dishId, name))
        {
            await Send(chatId, "Это название уже используется другим блюдом. Введите другое.", null, ct);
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
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await Send(chatId, DishInformation(dish, true), null, ct);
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

    private Task DeleteMessageIfKnownAsync(long chatId, int? messageId, CancellationToken ct)
        => messageId is { } id ? _messenger.DeleteMessageAsync(chatId, id, ct) : Task.CompletedTask;

    private async Task AskDeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        await Send(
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
            await Send(chatId, $"Блюдо <b>{Esc(dish.Name)}</b> удалено.", null, ct);
        }
        else
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
        }
    }

    private async Task ListProductsAsync(long chatId, string search, CancellationToken ct)
    {
        if (_store.ListProducts(search).Count == 0)
        {
            await Send(chatId, "Продуктов не найдено.", null, ct);
            return;
        }
        await ShowPagedListAsync(chatId, "products", search, 0, null, ct);
    }

    private async Task ShowProductAsync(long chatId, string argument, CancellationToken ct, int? messageId = null)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        var keyboard = Buttons.Rows(new[]
        {
            new Button("✏️ Категория", $"pc:{id}"),
            new Button("✏️ Название", $"pn:{id}"),
            new Button("🗑 Удалить", $"pd:{id}")
        }, 2);
        await Send(chatId, ProductInformation(product), keyboard, ct);
    }

    private async Task BeginProductCategoryAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        var session = new Session { Phase = Phase.ChoosingProductCategory, ProductForCategory = product.Name };
        SessionStorage.Save(_store, chatId, session);
        var buttons = _store.GetCategoryOrder()
            .Select((name, index) => new Button(name, $"c:{index}"));
        session.CategoryPromptMessageId = await Send(
            chatId,
            $"Новая категория для <b>{Esc(product.Name)}</b>:",
            Buttons.Rows(buttons, 2),
            ct);
        SessionStorage.Save(_store, chatId, session);
    }

    private async Task BeginProductRenameAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        var session = new Session { Phase = Phase.RenamingProduct, RenameProductId = id };
        session.RenameProductPromptMessageId = await Send(
            chatId,
            $"Введите новое название для <b>{Esc(product.Name)}</b> или отмените действие (/cancel).",
            null,
            ct);
        SessionStorage.Save(_store, chatId, session);
    }

    private async Task RenameProductFromTextAsync(long chatId, Session session, string text, CancellationToken ct)
    {
        var product = session.RenameProductId is { } id ? _store.GetProduct(id) : null;
        if (product is null)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }

        var name = text.Trim();
        if (TextNormalizer.Normalize(name).Length == 0)
        {
            await Send(chatId, "Название не может быть пустым. Введите название ещё раз.", null, ct);
            return;
        }

        if (!_store.TryRenameProduct(product.Id, name))
        {
            await Send(chatId, "Это название уже используется другим продуктом. Введите другое.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, session.RenameProductPromptMessageId, ct);
        SessionStorage.Clear(_store, chatId);
        await Send(chatId, ProductInformation(_store.GetProduct(product.Id)!, true), null, ct);
    }

    private async Task AskProductDeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        await Send(chatId, $"Удалить продукт <b>{Esc(product.Name)}</b>? Это нельзя отменить.",
            Buttons.Rows(new[] { new Button("Да, удалить", $"px:{id}") }), ct);
    }

    private async Task DeleteProductAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }

        _store.DeleteProduct(product.Id);
        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        await Send(chatId, $"Продукт <b>{Esc(product.Name)}</b> удалён.", null, ct);
    }

    private string ProductInformation(ProductInfo product, bool renamed = false)
    {
        var dishes = _store.GetDishesUsingProduct(product.Id);
        var dishList = dishes.Count == 0
            ? "не используется ни в одном блюде."
            : $"используется в блюдах:\n{Esc(string.Join("\n", dishes.Select(dish => $"• {dish.Name}")))}";
        var confirmation = renamed ? "Продукт переименован.\n" : "";
        return $"{confirmation}<b>{Esc(product.Name)}</b>\nКатегория: {Esc(product.Category)}\nПродукт {dishList}";
    }

    private Task<int> Send(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct)
        => _messenger.SendAsync(chatId, html, keyboard, ct);

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
