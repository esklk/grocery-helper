using GroceryHelper.Conversation;
using GroceryHelper.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace GroceryHelper.Telegram;

public sealed class BotService : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly AllowList _allow;
    private readonly IGroceryStore _store;
    private readonly BotController _controller;
    private readonly IMessenger _messenger;
    private readonly ILogger<BotService> _log;

    public BotService(
        ITelegramBotClient bot,
        AllowList allow,
        IGroceryStore store,
        BotController controller,
        IMessenger messenger,
        ILogger<BotService> log)
    {
        _bot = bot;
        _allow = allow;
        _store = store;
        _controller = controller;
        _messenger = messenger;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_allow.Ids.Count == 0)
            _log.LogWarning("Telegram:AllowedUserIds is empty: the bot will ignore everyone.");

        var offset = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var updates = await _bot.GetUpdates(
                    offset,
                    timeout: 30,
                    allowedUpdates: new[] { UpdateType.Message, UpdateType.CallbackQuery },
                    cancellationToken: ct);
                foreach (var update in updates)
                {
                    offset = update.Id + 1;
                    await HandleAsync(update, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _log.LogError(exception, "Polling failed, retrying in 5s");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleAsync(Update update, CancellationToken ct)
    {
        long? userId;
        long chatId;
        string? text = null;
        string? data = null;

        if (update.Message?.Text is { } messageText)
        {
            userId = update.Message.From?.Id;
            chatId = update.Message.Chat.Id;
            text = messageText;
        }
        else if (update.CallbackQuery is { } callback)
        {
            userId = callback.From.Id;
            chatId = callback.Message?.Chat.Id ?? callback.From.Id;
            data = callback.Data;
        }
        else
        {
            return;
        }

        if (!_allow.IsAllowed(userId)) return;
        if (!_store.TryMarkUpdateProcessed(update.Id)) return;

        try
        {
            if (update.CallbackQuery is { } query)
                await _bot.AnswerCallbackQuery(query.Id, cancellationToken: ct);

            if (text is not null)
                await _controller.OnTextAsync(chatId, text, ct);
            else if (data is not null)
                await _controller.OnButtonAsync(chatId, data, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _log.LogError(exception, "Failed to handle update {UpdateId}", update.Id);
            try
            {
                await _messenger.SendAsync(
                    chatId,
                    "Что-то пошло не так. Попробуйте ещё раз или отправьте /cancel.",
                    null,
                    ct);
            }
            catch (Exception innerException)
            {
                _log.LogError(innerException, "Failed to report the error to the user");
            }
        }
    }
}
