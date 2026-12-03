namespace GroceryHelper.Core.Persistence;

public interface IDatabaseBackup
{
    void BackupTo(string path);
}
