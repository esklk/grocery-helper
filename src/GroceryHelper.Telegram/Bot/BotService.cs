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
    private readonly IUpdateReceiptStore _updateReceipts;
    private readonly IAuthorizationStore _authorization;
    private readonly BotController _controller;
    private readonly IMessenger _messenger;
    private readonly PinEnrollmentHandler _enrollment;
    private readonly TelegramOptions _options;
    private readonly ILogger<BotService> _log;

    public BotService(
        ITelegramBotClient bot,
        IUpdateReceiptStore updateReceipts,
        IAuthorizationStore authorization,
        BotController controller,
        IMessenger messenger,
        PinEnrollmentHandler enrollment,
        TelegramOptions options,
        ILogger<BotService> log)
    {
        _bot = bot;
        _updateReceipts = updateReceipts;
        _authorization = authorization;
        _controller = controller;
        _messenger = messenger;
        _enrollment = enrollment;
        _options = options;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.EnrollmentPin))
        {
            _log.LogWarning("Telegram PIN enrollment is disabled; no users can enroll.");
        }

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
        int? callbackMessageId = null;
        int? incomingMessageId = null;
        var isPrivate = false;

        if (update.Message?.Text is { } messageText)
        {
            userId = update.Message.From?.Id;
            chatId = update.Message.Chat.Id;
            text = messageText;
            incomingMessageId = update.Message.MessageId;
            isPrivate = update.Message.Chat.Type == ChatType.Private;
        }
        else if (update.CallbackQuery is { } callback)
        {
            userId = callback.From.Id;
            chatId = callback.Message?.Chat.Id ?? callback.From.Id;
            data = callback.Data;
            callbackMessageId = callback.Message?.MessageId;
        }
        else
        {
            return;
        }

        if (!_updateReceipts.TryMarkUpdateProcessed(update.Id))
        {
            return;
        }

        try
        {
            if (userId is not { } id || !_authorization.IsUserAuthorized(id))
            {
                if (text is not null && userId is { } unregisteredId)
                {
                    await _enrollment.HandleTextAsync(chatId, unregisteredId, text, isPrivate, ct);
                }

                return;
            }

            if (update.CallbackQuery is { } query)
            {
                await _bot.AnswerCallbackQuery(query.Id, cancellationToken: ct);
            }

            if (text is not null)
            {
                await _controller.OnTextAsync(chatId, text, ct, incomingMessageId);
            }
            else if (data is not null)
            {
                await _controller.OnButtonAsync(chatId, data, ct, callbackMessageId);
            }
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
