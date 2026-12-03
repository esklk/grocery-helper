using GroceryHelper.Telegram.Messaging.Models;

namespace GroceryHelper.Telegram.Messaging.Services;

public static class Buttons
{
    public static IReadOnlyList<IReadOnlyList<Button>> Rows(IEnumerable<Button> buttons, int perRow = 1)
        => buttons.Chunk(perRow).Select(chunk => (IReadOnlyList<Button>)chunk.ToList()).ToList();
}
