namespace GroceryHelper.Data;

public interface ISessionStore
{
    string? LoadSession(long chatId);
    void SaveSession(long chatId, string json);
    void ClearSession(long chatId);
}
