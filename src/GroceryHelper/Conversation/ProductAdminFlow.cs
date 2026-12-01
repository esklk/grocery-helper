using System.Net;
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class ProductAdminFlow
{
    private const string ShowProductPrefix = "p";
    private const string BeginCategoryPrefix = "pc";
    private const string BeginRenamePrefix = "pn";
    private const string AskDeletePrefix = "pd";
    private const string DeletePrefix = "px";
    private const string CategoryPrefix = "c";
    private const string ListPagePrefix = "pp";

    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly AdminListPresenter<ProductInfo> _productLists;

    public ProductAdminFlow(
        IGroceryStore store,
        IMessenger messenger,
        AdminListPresenter<ProductInfo> productLists)
    {
        _store = store;
        _messenger = messenger;
        _productLists = productLists;
    }

    public async Task HandleCommandAsync(long chatId, string argument, CancellationToken ct = default)
    {
        if (!SessionStorage.TryStartModal(
                _store,
                chatId,
                InteractionKind.AdminProductList,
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
            Kind = AdminListKind.Products,
            Search = argument
        };
        SessionStorage.Save(_store, chatId, session);
        await _productLists.ShowAsync(chatId, argument, ct);
    }

    public async Task<bool> TryHandleTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default,
        int? messageId = null)
    {
        var session = SessionStorage.Load(_store, chatId);
        if (session.Phase != Phase.RenamingProduct)
        {
            return false;
        }

        await RenameProductFromTextAsync(chatId, session, text, ct);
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
            case ShowProductPrefix:
                await ShowProductAsync(chatId, argument, ct, messageId);
                break;
            case BeginCategoryPrefix:
                await BeginCategoryAsync(chatId, argument, messageId, ct);
                break;
            case BeginRenamePrefix:
                await BeginRenameAsync(chatId, argument, messageId, ct);
                break;
            case AskDeletePrefix:
                await AskDeleteAsync(chatId, argument, messageId, ct);
                break;
            case DeletePrefix:
                await DeleteAsync(chatId, argument, messageId, ct);
                break;
            case CategoryPrefix:
                var session = SessionStorage.Load(_store, chatId);
                if (session.Phase != Phase.ChoosingProductCategory)
                {
                    return false;
                }

                await ChooseCategoryAsync(chatId, session, argument, ct);
                break;
            case ListPagePrefix:
                await _productLists.ChangePageAsync(chatId, argument, messageId, ct);
                break;
            default:
                return false;
        }

        return true;
    }

    private async Task ShowProductAsync(long chatId, string argument, CancellationToken ct, int? messageId = null)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await _messenger.SendAsync(chatId, "Продукт не найден.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        var keyboard = Buttons.Rows(new[]
        {
            new Button("✏️ Категория", $"pc:{id}"),
            new Button("✏️ Название", $"pn:{id}"),
            new Button("🗑 Удалить", $"pd:{id}")
        }, 2);
        await _messenger.SendAsync(chatId, ProductInformation(product), keyboard, ct);
    }

    private async Task BeginCategoryAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await _messenger.SendAsync(chatId, "Продукт не найден.", null, ct);
            return;
        }

        if (!SessionStorage.TryStartModal(
                _store,
                chatId,
                InteractionKind.ChoosingProductCategory,
                out var session))
        {
            await _messenger.SendAsync(
                chatId,
                "Сначала завершите текущее действие или отмените его командой /cancel.",
                null,
                ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        session.ActiveInteraction = InteractionKind.ChoosingProductCategory;
        session.Phase = Phase.ChoosingProductCategory;
        session.ProductForCategory = product.Name;
        session.Planning = new PlanningState { ProductForCategory = product.Name };
        session.ActiveInteraction = InteractionKind.ChoosingProductCategory;
        session.AdminList = null;
        session.DishEdit = null;
        session.DishRename = null;
        session.ProductRename = null;
        SessionStorage.Save(_store, chatId, session);
        var buttons = _store.GetCategoryOrder()
            .Select((name, index) => new Button(name, $"c:{index}"));
        session.CategoryPromptMessageId = await _messenger.SendAsync(
            chatId,
            $"Новая категория для <b>{Esc(product.Name)}</b>:",
            Buttons.Rows(buttons, 2),
            ct);
        SessionStorage.Save(_store, chatId, session);
    }

    private async Task BeginRenameAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await _messenger.SendAsync(chatId, "Продукт не найден.", null, ct);
            return;
        }

        if (!SessionStorage.TryStartModal(
                _store,
                chatId,
                InteractionKind.RenamingProduct,
                out var session))
        {
            await _messenger.SendAsync(
                chatId,
                "Сначала завершите текущее действие или отмените его командой /cancel.",
                null,
                ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        session.ActiveInteraction = InteractionKind.RenamingProduct;
        session.Phase = Phase.RenamingProduct;
        session.RenameProductId = id;
        session.ProductRename = new ProductRenameState { ProductId = id };
        session.AdminList = null;
        session.DishEdit = null;
        session.DishRename = null;
        session.Planning = null;
        session.RenameProductPromptMessageId = await _messenger.SendAsync(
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
            await _messenger.SendAsync(chatId, "Продукт не найден.", null, ct);
            return;
        }

        var name = text.Trim();
        if (TextNormalizer.Normalize(name).Length == 0)
        {
            await _messenger.SendAsync(chatId, "Название не может быть пустым. Введите название ещё раз.", null, ct);
            return;
        }

        if (!_store.TryRenameProduct(product.Id, name))
        {
            await _messenger.SendAsync(chatId, "Это название уже используется другим продуктом. Введите другое.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, session.RenameProductPromptMessageId, ct);
        SessionStorage.Clear(_store, chatId);
        await _messenger.SendAsync(chatId, ProductInformation(_store.GetProduct(product.Id)!, true), null, ct);
    }

    private async Task AskDeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await _messenger.SendAsync(chatId, "Продукт не найден.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        await _messenger.SendAsync(
            chatId,
            $"Удалить продукт <b>{Esc(product.Name)}</b>? Это нельзя отменить.",
            Buttons.Rows(new[] { new Button("Да, удалить", $"px:{id}") }),
            ct);
    }

    private async Task DeleteAsync(long chatId, string argument, int? messageId, CancellationToken ct)
    {
        var product = long.TryParse(argument, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await _messenger.SendAsync(chatId, "Продукт не найден.", null, ct);
            return;
        }

        _store.DeleteProduct(product.Id);
        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        await _messenger.SendAsync(chatId, $"Продукт <b>{Esc(product.Name)}</b> удалён.", null, ct);
    }

    private async Task ChooseCategoryAsync(long chatId, Session session, string argument, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder();
        if (!int.TryParse(argument, out var index) || index < 0 || index >= order.Count)
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var product = session.ProductForCategory!;
        var category = order[index];
        _store.SetProductCategory(product, category);
        if (session.CategoryPromptMessageId is { } messageId)
        {
            await _messenger.DeleteMessageAsync(chatId, messageId, ct);
        }

        SessionStorage.Clear(_store, chatId);
        await _messenger.SendAsync(
            chatId,
            $"Категория продукта <b>{Esc(product)}</b>: {Esc(category)}.",
            null,
            ct);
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

    private Task DeleteMessageIfKnownAsync(long chatId, int? messageId, CancellationToken ct)
        => messageId is { } id ? _messenger.DeleteMessageAsync(chatId, id, ct) : Task.CompletedTask;

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
