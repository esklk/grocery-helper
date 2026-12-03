using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Messaging.Services;

namespace GroceryHelper.Telegram.Backup;

public sealed class BackupRunner
{
    private readonly IDatabaseBackup _store;
    private readonly IMessenger _messenger;

    public BackupRunner(IDatabaseBackup store, IMessenger messenger)
    {
        _store = store;
        _messenger = messenger;
    }

    public async Task SendBackupAsync(long chatId, CancellationToken ct = default)
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"grocery-{DateTime.UtcNow:yyyyMMdd-HHmm}-{Guid.NewGuid():N}.db");
        try
        {
            _store.BackupTo(path);
            await _messenger.SendFileAsync(chatId, path, "Резервная копия базы", ct);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
