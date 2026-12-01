using System.Text.Json;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public static class SessionStorage
{
    public static Session Load(IGroceryStore store, long chatId)
    {
        var json = store.LoadSession(chatId);
        if (json is null)
        {
            return new Session();
        }

        try
        {
            var session = JsonSerializer.Deserialize<Session>(json) ?? new Session();
            Normalize(session);
            return session;
        }
        catch (JsonException)
        {
            return new Session();
        }
    }

    public static void Save(IGroceryStore store, long chatId, Session session)
    {
        Normalize(session);
        store.SaveSession(chatId, JsonSerializer.Serialize(session));
    }

    public static void Clear(IGroceryStore store, long chatId)
    {
        store.ClearSession(chatId);
    }

    public static bool TryStartModal(
        IGroceryStore store,
        long chatId,
        InteractionKind kind,
        out Session session)
    {
        session = Load(store, chatId);
        var active = GetActiveInteraction(session);
        var isDishListTransition = active == InteractionKind.AdminDishList &&
                                    kind is InteractionKind.EditingDish or
                                    InteractionKind.ChoosingDishName or
                                    InteractionKind.RenamingDish;
        var isProductListTransition = active == InteractionKind.AdminProductList &&
                                      kind is InteractionKind.ChoosingProductCategory or
                                      InteractionKind.RenamingProduct;
        if (active != InteractionKind.None &&
            active != kind &&
            !isDishListTransition &&
            !isProductListTransition)
        {
            return false;
        }

        session.ActiveInteraction = kind;
        return true;
    }

    public static InteractionKind GetActiveInteraction(Session session)
    {
        if (session.ActiveInteraction != InteractionKind.None)
        {
            return session.ActiveInteraction;
        }

        if (session.ListKind is AdminListKind.Dishes)
        {
            return InteractionKind.AdminDishList;
        }

        if (session.ListKind is AdminListKind.Products)
        {
            return InteractionKind.AdminProductList;
        }

        return session.Phase switch
        {
            Phase.ConfirmingMatch => InteractionKind.ConfirmingMatch,
            Phase.AwaitingIngredients => InteractionKind.AwaitingIngredients,
            Phase.AwaitingCategory => InteractionKind.AwaitingCategory,
            Phase.EditingDish => InteractionKind.EditingDish,
            Phase.ChoosingDishName => InteractionKind.ChoosingDishName,
            Phase.RenamingDish => InteractionKind.RenamingDish,
            Phase.RenamingProduct => InteractionKind.RenamingProduct,
            Phase.ChoosingProductCategory => InteractionKind.ChoosingProductCategory,
            _ => InteractionKind.None
        };
    }

    public static void Normalize(Session session)
    {
        if (session.ActiveInteraction == InteractionKind.None)
        {
            session.ActiveInteraction = GetActiveInteraction(session);
        }

        switch (session.ActiveInteraction)
        {
            case InteractionKind.Planning:
            case InteractionKind.ConfirmingMatch:
            case InteractionKind.AwaitingIngredients:
            case InteractionKind.AwaitingCategory:
                session.Planning = new PlanningState
                {
                    Lines = session.Lines,
                    Cursor = session.Cursor,
                    Candidates = session.Candidates,
                    PendingProducts = session.PendingProducts,
                    EditDishId = session.EditDishId,
                    ProductForCategory = session.ProductForCategory,
                    CategoryPromptMessageId = session.CategoryPromptMessageId,
                    PlanStatusMessageId = session.PlanStatusMessageId,
                    PlanStatusText = session.PlanStatusText,
                    SkippedCount = session.SkippedCount
                };
                break;
            case InteractionKind.EditingDish:
                session.DishEdit ??= session.EditDishId is { } id
                    ? new DishEditState { DishId = id }
                    : null;
                break;
            case InteractionKind.RenamingDish:
                session.DishRename ??= session.RenameDishId is { } dishId
                    ? new DishRenameState
                    {
                        DishId = dishId,
                        Token = session.RenameToken ?? "",
                        Aliases = session.RenameAliases,
                        AliasPage = session.RenameAliasPage,
                        PromptMessageId = session.RenamePromptMessageId
                    }
                    : null;
                break;
            case InteractionKind.RenamingProduct:
                session.ProductRename ??= session.RenameProductId is { } productId
                    ? new ProductRenameState
                    {
                        ProductId = productId,
                        PromptMessageId = session.RenameProductPromptMessageId
                    }
                    : null;
                break;
            case InteractionKind.AdminDishList:
            case InteractionKind.AdminProductList:
                session.AdminList ??= session.ListKind is { } kind
                    ? new AdminListState
                    {
                        Kind = kind,
                        Token = session.ListToken ?? "",
                        Search = session.ListSearch,
                        Page = session.ListPage,
                        MessageId = session.ListMessageId
                    }
                    : null;
                break;
        }

        if (session.Planning is not null)
        {
            session.Lines = session.Planning.Lines;
            session.Cursor = session.Planning.Cursor;
            session.Candidates = session.Planning.Candidates;
            session.PendingProducts = session.PendingProducts.Count == 0
                ? session.Planning.PendingProducts
                : session.PendingProducts;
            session.EditDishId = session.Planning.EditDishId;
            session.ProductForCategory = session.Planning.ProductForCategory;
            session.CategoryPromptMessageId = session.Planning.CategoryPromptMessageId;
            session.PlanStatusMessageId = session.Planning.PlanStatusMessageId;
            session.PlanStatusText = session.Planning.PlanStatusText;
            session.SkippedCount = session.Planning.SkippedCount;
        }

        if (session.DishEdit is not null)
        {
            session.EditDishId = session.DishEdit.DishId;
        }
        if (session.DishRename is not null)
        {
            session.RenameDishId = session.DishRename.DishId;
            session.RenameToken = session.DishRename.Token;
            session.RenameAliases = session.DishRename.Aliases;
            session.RenameAliasPage = session.DishRename.AliasPage;
            session.RenamePromptMessageId = session.DishRename.PromptMessageId;
        }
        if (session.ProductRename is not null)
        {
            session.RenameProductId = session.ProductRename.ProductId;
            session.RenameProductPromptMessageId = session.ProductRename.PromptMessageId;
        }
        if (session.AdminList is not null)
        {
            session.ListKind = session.AdminList.Kind;
            session.ListToken = session.AdminList.Token;
            session.ListSearch = session.AdminList.Search;
            session.ListPage = session.AdminList.Page;
            session.ListMessageId = session.AdminList.MessageId;
        }
    }
}
