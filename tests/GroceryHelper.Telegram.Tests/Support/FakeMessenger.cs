using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;

namespace GroceryHelper.Telegram.Tests.Support;

public sealed class FakeMessenger : IMessenger
{
    public List<Sent> Messages { get; } = new();
    public List<SentFile> Files { get; } = new();
    public List<int> EditedMessageIds { get; } = new();
    public List<int> EditedTextMessageIds { get; } = new();
    public List<int> DeletedMessageIds { get; } = new();
    public List<long> TypingChats { get; } = new();
    public List<(string Action, int MessageId)> MessageOperations { get; } = new();
    public Sent Last => Messages[^1];

    public Task<int> SendAsync(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard = null,
        CancellationToken ct = default)
    {
        var id = Messages.Count + 1;
        Messages.Add(CreateSent(id, chatId, html, keyboard));
        return Task.FromResult(id);
    }

    public Task EditReplyMarkupAsync(
        long chatId,
        int messageId,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct = default)
    {
        EditedMessageIds.Add(messageId);
        MessageOperations.Add(("edit_markup", messageId));
        var index = Messages.FindIndex(message => message.MessageId == messageId && message.ChatId == chatId);
        if (index >= 0)
        {
            var message = Messages[index];
            Messages[index] = CreateSent(messageId, chatId, message.Html, keyboard);
        }

        return Task.CompletedTask;
    }

    public Task EditMessageAsync(
        long chatId,
        int messageId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct = default)
    {
        EditedTextMessageIds.Add(messageId);
        MessageOperations.Add(("edit_text", messageId));
        var index = Messages.FindIndex(message => message.MessageId == messageId && message.ChatId == chatId);
        if (index >= 0)
        {
            Messages[index] = CreateSent(messageId, chatId, html, keyboard);
        }

        return Task.CompletedTask;
    }

    public Task DeleteMessageAsync(long chatId, int messageId, CancellationToken ct = default)
    {
        DeletedMessageIds.Add(messageId);
        MessageOperations.Add(("delete", messageId));
        return Task.CompletedTask;
    }

    public Task SendTypingAsync(long chatId, CancellationToken ct = default)
    {
        TypingChats.Add(chatId);
        return Task.CompletedTask;
    }

    public Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default)
    {
        Files.Add(new SentFile(chatId, path, caption, File.Exists(path)));
        return Task.CompletedTask;
    }

    private static Sent CreateSent(
        int messageId,
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard)
    {
        var buttons = keyboard?.SelectMany(row => row).ToList() ?? new List<Button>();
        return new Sent(
            messageId,
            chatId,
            html,
            keyboard,
            buttons.Select(button => button.Data).ToList(),
            buttons.Select(button => button.Text).ToList());
    }
}
