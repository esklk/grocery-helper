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
            return JsonSerializer.Deserialize<Session>(json) ?? new Session();
        }
        catch (JsonException)
        {
            return new Session();
        }
    }

    public static void Save(IGroceryStore store, long chatId, Session session)
    {
        store.SaveSession(chatId, JsonSerializer.Serialize(session));
    }

    public static void Clear(IGroceryStore store, long chatId)
    {
        store.ClearSession(chatId);
    }
}
