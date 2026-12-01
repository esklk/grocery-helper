using System.Security.Cryptography;
using System.Text;
using GroceryHelper.Conversation;
using GroceryHelper.Data;

namespace GroceryHelper.Telegram;

public sealed class PinEnrollmentHandler
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly string _pin;

    public PinEnrollmentHandler(
        IGroceryStore store,
        IMessenger messenger,
        TelegramOptions options)
    {
        _store = store;
        _messenger = messenger;
        _pin = options.EnrollmentPin;
    }

    public async Task HandleTextAsync(
        long chatId,
        long userId,
        string text,
        bool isPrivate,
        CancellationToken ct = default)
    {
        if (_store.IsUserAuthorized(userId))
        {
            return;
        }

        if (!isPrivate)
        {
            if (IsStartCommand(text))
            {
                await Send(chatId, "Для подключения откройте со мной личный чат и отправьте /start.", ct);
            }

            return;
        }

        if (_store.IsEnrollmentBlocked(userId))
        {
            await Send(chatId, "Доступ заблокирован после трёх неверных PIN. Обратитесь к владельцу бота.", ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(_pin))
        {
            await Send(chatId, "Подключение по PIN не настроено. Обратитесь к владельцу бота.", ct);
            return;
        }

        if (IsStartCommand(text))
        {
            _store.BeginEnrollment(userId);
            await Send(chatId, "Отправьте PIN для подключения.", ct);
            return;
        }

        if (!_store.IsEnrollmentPending(userId))
        {
            await Send(chatId, "Чтобы подключиться, отправьте /start в личном чате.", ct);
            return;
        }

        if (text.TrimStart().StartsWith("/", StringComparison.Ordinal))
        {
            await Send(chatId, "Ожидаю PIN. Чтобы начать заново, отправьте /start.", ct);
            return;
        }

        if (PinsMatch(text.Trim()))
        {
            _store.RegisterUser(userId);
            await Send(chatId, "PIN принят. Доступ открыт — отправьте список блюд или /help.", ct);
            return;
        }

        var attempts = _store.RecordEnrollmentFailure(userId);
        if (attempts >= 3 || _store.IsEnrollmentBlocked(userId))
        {
            await Send(chatId, "Доступ заблокирован после трёх неверных PIN. Обратитесь к владельцу бота.", ct);
        }
        else
        {
            await Send(chatId, $"Неверный PIN. Осталось попыток: {3 - attempts}.", ct);
        }
    }

    private bool PinsMatch(string candidate)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(_pin);
        var candidateBytes = Encoding.UTF8.GetBytes(candidate);
        return expectedBytes.Length == candidateBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, candidateBytes);
    }

    private static bool IsStartCommand(string text)
    {
        var command = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (command is null)
        {
            return false;
        }

        var at = command.IndexOf('@');
        if (at >= 0)
        {
            command = command[..at];
        }

        return string.Equals(command, "/start", StringComparison.OrdinalIgnoreCase);
    }

    private async Task Send(long chatId, string text, CancellationToken ct)
        => await _messenger.SendAsync(chatId, text, null, ct);
}
