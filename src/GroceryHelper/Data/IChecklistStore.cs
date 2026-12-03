namespace GroceryHelper.Data;

public interface IChecklistStore
{
    string? LoadChecklist(long chatId);
    void SaveChecklist(long chatId, string json);
    void ClearChecklist(long chatId);
}
