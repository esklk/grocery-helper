using GroceryHelper.Conversation;
using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Support;

public sealed record Sent(long ChatId, string Html, IReadOnlyList<IReadOnlyList<Button>>? Keyboard)
{
    public IEnumerable<string> ButtonData
        => Keyboard?.SelectMany(row => row).Select(button => button.Data) ?? Enumerable.Empty<string>();
}

public sealed record SentFile(long ChatId, string Path, string Caption, bool ExistedAtSend);

public sealed class FakeMessenger : IMessenger
{
    public List<Sent> Messages { get; } = new();
    public List<SentFile> Files { get; } = new();
    public Sent Last => Messages[^1];

    public Task SendAsync(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard = null,
        CancellationToken ct = default)
    {
        Messages.Add(new Sent(chatId, html, keyboard));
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

    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct)
        => Task.FromResult(Ingredients);

    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct)
        => Task.FromResult(Category);
}
