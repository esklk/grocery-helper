using GroceryHelper.Telegram.Messaging.Models;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace GroceryHelper.Telegram.Messaging.Services;

public sealed class TelegramMessenger : IMessenger
{
    private readonly ITelegramBotClient _bot;

    public TelegramMessenger(ITelegramBotClient bot) => _bot = bot;

    public async Task<int> SendAsync(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard = null,
        CancellationToken ct = default)
    {
        var message = await _bot.SendMessage(
            chatId,
            html,
            parseMode: ParseMode.Html,
            replyMarkup: ToMarkup(keyboard),
            cancellationToken: ct);
        return message.MessageId;
    }

    public async Task EditReplyMarkupAsync(
        long chatId,
        int messageId,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct = default)
        => await _bot.EditMessageReplyMarkup(
            chatId,
            messageId,
            ToMarkup(keyboard),
            cancellationToken: ct);

    public async Task EditMessageAsync(
        long chatId,
        int messageId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct = default)
        => await _bot.EditMessageText(
            chatId,
            messageId,
            html,
            parseMode: ParseMode.Html,
            replyMarkup: ToMarkup(keyboard),
            cancellationToken: ct);

    public async Task DeleteMessageAsync(long chatId, int messageId, CancellationToken ct = default)
    {
        try
        {
            await _bot.DeleteMessage(chatId, messageId, cancellationToken: ct);
        }
        catch (ApiRequestException exception) when (
            exception.ErrorCode == 400 &&
            exception.Message.Contains("can't be deleted", StringComparison.OrdinalIgnoreCase))
        {
            await _bot.EditMessageText(
                chatId,
                messageId,
                "Продолжение списка",
                parseMode: ParseMode.Html,
                replyMarkup: ToMarkup(Array.Empty<IReadOnlyList<Button>>()),
                cancellationToken: ct);
        }
    }

    public async Task SendTypingAsync(long chatId, CancellationToken ct = default)
        => await _bot.SendChatAction(chatId, ChatAction.Typing, cancellationToken: ct);

    public async Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        await _bot.SendDocument(
            chatId,
            InputFile.FromStream(stream, Path.GetFileName(path)),
            caption: caption,
            cancellationToken: ct);
    }

    private static InlineKeyboardMarkup? ToMarkup(IReadOnlyList<IReadOnlyList<Button>>? keyboard)
        => keyboard is null
            ? null
            : new InlineKeyboardMarkup(keyboard.Select(row =>
                row.Select(button => InlineKeyboardButton.WithCallbackData(button.Text, button.Data))));
}
