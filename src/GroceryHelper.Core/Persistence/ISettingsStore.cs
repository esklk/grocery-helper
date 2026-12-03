namespace GroceryHelper.Core.Persistence;

public interface ISettingsStore
{
    int GetPortions();
    void SetPortions(int portions);
    string? GetSetting(string key);
    void SetSetting(string key, string value);
}
