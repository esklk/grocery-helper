using System.Globalization;
using GroceryHelper.Conversation;
using GroceryHelper.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GroceryHelper.Telegram;

public sealed class BackupService : BackgroundService
{
    private const string LastBackupKey = "last_backup_utc";
    private static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    private readonly ISettingsStore _settings;
    private readonly IAuthorizationStore _authorization;
    private readonly BackupRunner _runner;
    private readonly ILogger<BackupService> _log;

    public BackupService(
        ISettingsStore settings,
        IAuthorizationStore authorization,
        BackupRunner runner,
        ILogger<BackupService> log)
    {
        _settings = settings;
        _authorization = authorization;
        _runner = runner;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await TickAsync(ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _log.LogError(exception, "Weekly backup failed");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(1), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var raw = _settings.GetSetting(LastBackupKey);
        if (raw is null ||
            !DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last))
        {
            _settings.SetSetting(LastBackupKey, now.ToString("O", CultureInfo.InvariantCulture));
            return;
        }

        if (now - last < Interval)
        {
            return;
        }

        foreach (var id in _authorization.GetAuthorizedUsers())
        {
            try
            {
                await _runner.SendBackupAsync(id, ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _log.LogWarning(exception, "Could not send backup to {UserId}", id);
            }
        }

        _settings.SetSetting(LastBackupKey, now.ToString("O", CultureInfo.InvariantCulture));
    }
}
