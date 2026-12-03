using System.Text.Json;
using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Admin.Models;
using GroceryHelper.Telegram.Session.States;

namespace GroceryHelper.Telegram.Session;

public static class SessionStorage
{
    private const int CurrentVersion = 1;

    public static Session Load(ISessionStore store, long chatId)
    {
        var json = store.LoadSession(chatId);
        if (json is null)
        {
            return NewSession();
        }

        try
        {
            var session = JsonSerializer.Deserialize<Session>(json);
            if (session?.Version == CurrentVersion)
            {
                return session;
            }
        }
        catch (JsonException)
        {
            store.ClearSession(chatId);
            return NewSession();
        }

        store.ClearSession(chatId);
        return NewSession();
    }

    public static void Save(ISessionStore store, long chatId, Session session)
    {
        session.Version = CurrentVersion;
        store.SaveSession(chatId, JsonSerializer.Serialize(session));
    }

    public static void Clear(ISessionStore store, long chatId)
    {
        store.ClearSession(chatId);
    }

    public static bool TryStartModal(
        ISessionStore store,
        long chatId,
        InteractionKind kind,
        out Session session)
    {
        session = Load(store, chatId);
        var active = session.ActiveInteraction;
        var isDishListTransition = active == InteractionKind.AdminList &&
                                    session.AdminList?.Kind == AdminListKind.Dishes &&
                                    kind is InteractionKind.EditingDish or
                                    InteractionKind.ChoosingDishName or
                                    InteractionKind.RenamingDish;
        var isProductListTransition = active == InteractionKind.AdminList &&
                                      session.AdminList?.Kind == AdminListKind.Products &&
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

    private static Session NewSession() => new() { Version = CurrentVersion };
}
