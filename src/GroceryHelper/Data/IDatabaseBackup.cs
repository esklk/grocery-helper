namespace GroceryHelper.Data;

public interface IDatabaseBackup
{
    void BackupTo(string path);
}
