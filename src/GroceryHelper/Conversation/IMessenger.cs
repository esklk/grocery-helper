namespace GroceryHelper.Conversation;

public sealed record Button(string Text, string Data);

public static class Buttons
{
    public static IReadOnlyList<IReadOnlyList<Button>> Rows(IEnumerable<Button> buttons, int perRow = 1)
        => buttons.Chunk(perRow).Select(chunk => (IReadOnlyList<Button>)chunk.ToList()).ToList();
}

public interface IMessenger
{
    Task<int> SendAsync(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard = null,
        CancellationToken ct = default);

    Task EditReplyMarkupAsync(
        long chatId,
        int messageId,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct = default);

    Task EditMessageAsync(
        long chatId,
        int messageId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct = default);

    Task DeleteMessageAsync(long chatId, int messageId, CancellationToken ct = default);

    Task SendTypingAsync(long chatId, CancellationToken ct = default);

    Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default);
}
