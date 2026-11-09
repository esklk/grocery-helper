using GroceryHelper.Conversation;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace GroceryHelper.Telegram;

public sealed class TelegramMessenger : IMessenger
{
    private readonly ITelegramBotClient _bot;

    public TelegramMessenger(ITelegramBotClient bot) => _bot = bot;

    public async Task SendAsync(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard = null,
        CancellationToken ct = default)
    {
        InlineKeyboardMarkup? markup = keyboard is null
            ? null
            : new InlineKeyboardMarkup(keyboard.Select(row =>
                row.Select(button => InlineKeyboardButton.WithCallbackData(button.Text, button.Data))));

        await _bot.SendMessage(
            chatId,
            html,
            parseMode: ParseMode.Html,
            replyMarkup: markup,
            cancellationToken: ct);
    }

    public async Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        await _bot.SendDocument(
            chatId,
            InputFile.FromStream(stream, Path.GetFileName(path)),
            caption: caption,
            cancellationToken: ct);
    }
}
