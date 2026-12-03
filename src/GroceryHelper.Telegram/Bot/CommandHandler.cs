using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Backup;
using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;
using GroceryHelper.Telegram.Session;

namespace GroceryHelper.Telegram.Bot;

public sealed class CommandHandler
{
    private const string HelpText =
        "Пришлите список блюд на неделю, и я соберу список покупок.\n\n" +
        "/dishes [поиск] — блюда: смотреть, править, удалять\n" +
        "/products [поиск] — продукты и их категории\n" +
        "/categories — порядок категорий (как вы ходите по магазину)\n" +
        "/portions [N] — порций на приём (сейчас по умолчанию 2)\n" +
        "/backup — прислать копию базы\n" +
        "/cancel — прервать текущий диалог";

    private readonly ISessionStore _sessions;
    private readonly ISettingsStore _settings;
    private readonly IMessenger _messenger;
    private readonly BackupRunner _backup;
    public CommandHandler(
        ISessionStore sessions,
        ISettingsStore settings,
        IMessenger messenger,
        BackupRunner backup)
    {
        _sessions = sessions;
        _settings = settings;
        _messenger = messenger;
        _backup = backup;
    }

    public Task HandleHelpAsync(long chatId, CancellationToken ct = default)
        => Send(chatId, HelpText, null, ct);

    public async Task HandleCancelAsync(long chatId, CancellationToken ct = default)
    {
        SessionStorage.Clear(_sessions, chatId);
        await Send(chatId, "Отменено.", null, ct);
    }

    public Task HandleUnknownCommandAsync(long chatId, CancellationToken ct = default)
        => Send(chatId, "Неизвестная команда. Список команд: /help", null, ct);

    public Task HandleBackupAsync(long chatId, CancellationToken ct = default)
        => _backup.SendBackupAsync(chatId, ct);

    public async Task PortionsAsync(long chatId, string argument, CancellationToken ct)
    {
        if (argument.Length == 0)
        {
            await Send(chatId, $"Порций на приём: {_settings.GetPortions()}. Изменить: /portions 3", null, ct);
            return;
        }

        if (!int.TryParse(argument, out var portions) || portions is < 1 or > 10)
        {
            await Send(chatId, "Укажите число порций от 1 до 10, например: /portions 2", null, ct);
            return;
        }

        _settings.SetPortions(portions);
        await Send(chatId, $"Порций на приём: {portions}.", null, ct);
    }

    private Task<int> Send(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct)
        => _messenger.SendAsync(chatId, html, keyboard, ct);
}
