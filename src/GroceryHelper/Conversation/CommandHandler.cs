using System.Net;
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class CommandHandler
{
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
        if (!text.StartsWith('/')) return false;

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
            case "d":
                await ShowDishAsync(chatId, argument, ct);
                return true;
            case "de":
                await BeginEditAsync(chatId, argument, ct);
                return true;
            case "dd":
                await AskDeleteAsync(chatId, argument, ct);
                return true;
            case "dx":
                await DeleteAsync(chatId, argument, ct);
                return true;
            case "cu":
                await MoveCategoryUpAsync(chatId, argument, messageId, ct);
                return true;
            case "p":
                await PickProductAsync(chatId, argument, ct);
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

        await Send(
            chatId,
            "Выберите блюдо:",
            Buttons.Rows(dishes.Select(dish => new Button(dish.Name, $"d:{dish.Id}"))),
            ct);
    }

    private async Task ShowDishAsync(long chatId, string argument, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        var body = dish.Ingredients.Count == 0
            ? "(продуктов нет)"
            : IngredientTextParser.Format(dish.Ingredients);
        var keyboard = Buttons.Rows(
            new[]
            {
                new Button("✏️ Править", $"de:{id}"),
                new Button("🗑 Удалить", $"dd:{id}")
            },
            2);
        await Send(
            chatId,
            $"<b>{Esc(dish.Name)}</b>\nКоличества — на 1 порцию.\n<pre>{Esc(body)}</pre>",
            keyboard,
            ct);
    }

    private async Task BeginEditAsync(long chatId, string argument, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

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

    private async Task AskDeleteAsync(long chatId, string argument, CancellationToken ct)
    {
        var dish = long.TryParse(argument, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        await Send(
            chatId,
            $"Удалить блюдо <b>{Esc(dish.Name)}</b>? Это нельзя отменить.",
            Buttons.Rows(new[] { new Button("Да, удалить", $"dx:{id}") }),
            ct);
    }

    private async Task DeleteAsync(long chatId, string argument, CancellationToken ct)
    {
        if (long.TryParse(argument, out var id) && _store.GetDish(id) is { } dish)
        {
            _store.DeleteDish(id);
            await Send(chatId, $"Блюдо <b>{Esc(dish.Name)}</b> удалено.", null, ct);
        }
        else
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
        }
    }

    private async Task ListProductsAsync(long chatId, string search, CancellationToken ct)
    {
        var products = _store.ListProducts(search);
        if (products.Count == 0)
        {
            await Send(chatId, "Продуктов не найдено.", null, ct);
            return;
        }

        await Send(
            chatId,
            "Выберите продукт, чтобы сменить категорию:",
            Buttons.Rows(products.Select(product =>
                new Button($"{product.Name} — {product.Category}", $"p:{product.Id}"))),
            ct);
    }

    private async Task PickProductAsync(long chatId, string argument, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }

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

    private Task<int> Send(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct)
        => _messenger.SendAsync(chatId, html, keyboard, ct);

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
