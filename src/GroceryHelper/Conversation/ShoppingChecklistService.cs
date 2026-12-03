using System.Text.Json;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public enum ChecklistActionResult
{
    Applied,
    AlreadyOpen,
    Stale
}

public sealed class ShoppingChecklistService
{
    private readonly IChecklistStore _store;

    public ShoppingChecklistService(IChecklistStore store)
    {
        _store = store;
    }

    public ShoppingChecklist Create(long chatId, IReadOnlyList<string> items)
    {
        var checklist = new ShoppingChecklist
        {
            Token = NewToken(),
            Items = items.Select((text, index) => new ShoppingChecklistItem { Id = index, Text = text }).ToList(),
            ShowCheckedItems = false
        };
        Save(chatId, checklist);
        return checklist;
    }

    public ShoppingChecklist? Load(long chatId)
    {
        var json = _store.LoadChecklist(chatId);
        return json is null ? null : JsonSerializer.Deserialize<ShoppingChecklist>(json);
    }

    public void Save(long chatId, ShoppingChecklist checklist)
        => _store.SaveChecklist(chatId, JsonSerializer.Serialize(checklist));

    public void Clear(long chatId) => _store.ClearChecklist(chatId);

    public void AddCopyMessage(ShoppingChecklist checklist, int messageId, bool isLast)
    {
        checklist.CopyMessageIds.Add(messageId);
        if (isLast)
        {
            checklist.CopyMessageId = messageId;
        }
    }

    public ChecklistActionResult TryOpen(
        long chatId,
        string token,
        int? messageId,
        out ShoppingChecklist? checklist)
    {
        checklist = Load(chatId);
        if (checklist is null ||
            !string.Equals(checklist.Token, token, StringComparison.Ordinal) ||
            messageId is not { } clickedMessageId ||
            checklist.CopyMessageId != clickedMessageId)
        {
            return ChecklistActionResult.Stale;
        }

        if (checklist.MessageIds.Count > 0)
        {
            return ChecklistActionResult.AlreadyOpen;
        }

        checklist.CurrentPage = 0;
        return ChecklistActionResult.Applied;
    }

    public ChecklistActionResult TryToggleVisibility(
        ShoppingChecklist checklist,
        string token,
        int? messageId,
        int pageCount)
    {
        if (!IsCurrentInteractiveMessage(checklist, token, messageId))
        {
            return ChecklistActionResult.Stale;
        }

        checklist.ShowCheckedItems = checklist.ShowCheckedItems is false;
        checklist.Token = NewToken();
        ClampCurrentPage(checklist, pageCount);
        return ChecklistActionResult.Applied;
    }

    public ChecklistActionResult TryToggleItem(
        ShoppingChecklist checklist,
        string token,
        int itemId,
        int? messageId,
        IReadOnlyCollection<int> currentPageItemIds)
    {
        if (!string.Equals(checklist.Token, token, StringComparison.Ordinal) ||
            messageId is not { } clickedMessageId ||
            !checklist.MessageIds.Contains(clickedMessageId) ||
            !currentPageItemIds.Contains(itemId))
        {
            return ChecklistActionResult.Stale;
        }

        var item = checklist.Items.FirstOrDefault(candidate => candidate.Id == itemId);
        if (item is null)
        {
            return ChecklistActionResult.Stale;
        }

        item.Checked = !item.Checked;
        return ChecklistActionResult.Applied;
    }

    public ChecklistActionResult TryChangePage(
        ShoppingChecklist checklist,
        string token,
        int page,
        int? messageId,
        int pageCount)
    {
        if (!IsCurrentInteractiveMessage(checklist, token, messageId) ||
            page < 0 ||
            page >= pageCount ||
            (page != checklist.CurrentPage - 1 && page != checklist.CurrentPage + 1))
        {
            return ChecklistActionResult.Stale;
        }

        checklist.CurrentPage = page;
        return ChecklistActionResult.Applied;
    }

    public void ClampCurrentPage(ShoppingChecklist checklist, int pageCount)
        => checklist.CurrentPage = Math.Clamp(checklist.CurrentPage, 0, pageCount - 1);

    public void KeepOnlyInteractiveMessage(ShoppingChecklist checklist, int messageId)
        => checklist.MessageIds = new List<int> { messageId };

    public void AddInteractiveMessage(ShoppingChecklist checklist, int messageId)
        => checklist.MessageIds.Add(messageId);

    private static bool IsCurrentInteractiveMessage(
        ShoppingChecklist checklist,
        string token,
        int? messageId)
        => string.Equals(checklist.Token, token, StringComparison.Ordinal) &&
           messageId is { } clickedMessageId &&
           checklist.MessageIds.Count > 0 &&
           checklist.MessageIds[0] == clickedMessageId;

    private static string NewToken() => Guid.NewGuid().ToString("N");
}
