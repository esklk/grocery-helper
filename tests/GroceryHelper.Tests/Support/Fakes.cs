using GroceryHelper.Conversation;
using GroceryHelper.Core;
using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Support;

public sealed record Sent(int MessageId, long ChatId, string Html, IReadOnlyList<IReadOnlyList<Button>>? Keyboard)
{
    public IEnumerable<string> ButtonData
        => Keyboard?.SelectMany(row => row).Select(button => button.Data) ?? Enumerable.Empty<string>();

    public IEnumerable<string> ButtonTexts
        => Keyboard?.SelectMany(row => row).Select(button => button.Text) ?? Enumerable.Empty<string>();
}

public sealed record SentFile(long ChatId, string Path, string Caption, bool ExistedAtSend);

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
        Messages.Add(new Sent(id, chatId, html, keyboard));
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
            Messages[index] = Messages[index] with { Keyboard = keyboard };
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
            Messages[index] = Messages[index] with { Html = html, Keyboard = keyboard };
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
}

public sealed class FakeLlm : ILlmClient
{
    public string? Ingredients { get; set; }
    public string? Category { get; set; }
    public IReadOnlyList<ProductCategoryAssignment>? BatchCategories { get; set; }
    public IReadOnlyList<string> LastBatchProducts { get; private set; } = Array.Empty<string>();
    public int BatchCategoryCalls { get; private set; }
    public int SingleCategoryCalls { get; private set; }

    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct)
        => Task.FromResult(Ingredients);

    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct)
    {
        SingleCategoryCalls++;
        return Task.FromResult(Category);
    }

    public Task<IReadOnlyList<ProductCategoryAssignment>?> SuggestCategoriesAsync(
        IReadOnlyList<string> products,
        IReadOnlyList<string> categories,
        CancellationToken ct)
    {
        BatchCategoryCalls++;
        LastBatchProducts = products.ToList();
        return Task.FromResult(BatchCategories);
    }
}
