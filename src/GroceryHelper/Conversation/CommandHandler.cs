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
    private readonly AdminListPresenter<DishSummary> _dishLists;
    private readonly AdminListPresenter<ProductInfo> _productLists;

    public CommandHandler(
        IGroceryStore store,
        IMessenger messenger,
        BackupRunner backup,
        AdminListPresenter<DishSummary> dishLists,
        AdminListPresenter<ProductInfo> productLists)
    {
        _store = store;
        _messenger = messenger;
        _backup = backup;
        _dishLists = dishLists;
        _productLists = productLists;
    }

    public async Task<bool> TryHandleTextAsync(long chatId, string text, CancellationToken ct = default)
    {
        var session = SessionStorage.Load(_store, chatId);
        if (session.Phase != Phase.RenamingProduct)
        {
            return false;
        }

        await RenameProductFromTextAsync(chatId, session, text, ct);
        return true;
    }

    public Task HandleHelpAsync(long chatId, CancellationToken ct = default)
        => Send(chatId, HelpText, null, ct);

    public async Task HandleCancelAsync(long chatId, CancellationToken ct = default)
    {
        SessionStorage.Clear(_store, chatId);
        await Send(chatId, "Отменено.", null, ct);
    }

    public Task HandleUnknownCommandAsync(long chatId, CancellationToken ct = default)
        => Send(chatId, "Неизвестная команда. Список команд: /help", null, ct);

    public Task HandleBackupAsync(long chatId, CancellationToken ct = default)
        => _backup.SendBackupAsync(chatId, ct);

    public Task HandleDishesAsync(long chatId, string argument, CancellationToken ct = default)
        => _dishLists.ShowAsync(chatId, argument, ct);

    public Task HandleProductsAsync(long chatId, string argument, CancellationToken ct = default)
        => _productLists.ShowAsync(chatId, argument, ct);

    internal Task ChangeDishListPageAsync(long chatId, string argument, int? messageId, CancellationToken ct)
        => _dishLists.ChangePageAsync(chatId, argument, messageId, ct);

    internal Task ChangeProductListPageAsync(long chatId, string argument, int? messageId, CancellationToken ct)
        => _productLists.ChangePageAsync(chatId, argument, messageId, ct);

    public async Task PortionsAsync(long chatId, string argument, CancellationToken ct)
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

    internal async Task ShowProductAsync(long chatId, string argument, CancellationToken ct, int? messageId = null)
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

    internal async Task BeginProductCategoryAsync(long chatId, string argument, int? messageId, CancellationToken ct)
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

    internal async Task BeginProductRenameAsync(long chatId, string argument, int? messageId, CancellationToken ct)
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

    internal async Task AskProductDeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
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

    internal async Task DeleteProductAsync(long chatId, string argument, int? messageId, CancellationToken ct)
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

    private Task DeleteMessageIfKnownAsync(long chatId, int? messageId, CancellationToken ct)
        => messageId is { } id ? _messenger.DeleteMessageAsync(chatId, id, ct) : Task.CompletedTask;

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
