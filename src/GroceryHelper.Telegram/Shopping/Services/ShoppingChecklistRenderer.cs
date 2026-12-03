using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;
using GroceryHelper.Telegram.Shopping.Models;

namespace GroceryHelper.Telegram.Shopping.Services;

public sealed class ShoppingChecklistRenderer
{
    public IReadOnlyList<ChecklistMessageView> RenderCopyMessages(
        IReadOnlyList<string> items,
        string token)
    {
        var messages = TelegramShoppingListFormatter.FormatCopyMessages(items);
        return messages
            .Select((text, index) => new ChecklistMessageView(
                text,
                index == messages.Count - 1
                    ? Buttons.Rows(new[] { new Button("Открыть список с отметками", $"co:{token}") })
                    : null))
            .ToList();
    }

    public ChecklistPageView RenderPage(ShoppingChecklist checklist, int pageIndex)
    {
        var pages = GetPages(checklist);
        var pageCount = pages.Count;
        var rows = pages[pageIndex]
            .Select(item => (IReadOnlyList<Button>)new[]
            {
                new Button(
                    $"{(item.Checked ? "✅" : "⏹")} {item.Text}",
                    $"ck:{checklist.Token}:{item.Id}")
            })
            .ToList();

        if (pageIndex == pageCount - 1)
        {
            rows.Add(new[]
            {
                new Button(
                    checklist.ShowCheckedItems is not false ? "⏫ Скрыть отмеченные ⏫" : "⏬ Показать отмеченные ⏬",
                    $"cv:{checklist.Token}")
            });
        }

        if (pageIndex > 0)
        {
            rows.Add(new[] { new Button("⬅️ Предыдущая", $"cp:{checklist.Token}:{pageIndex - 1}") });
        }

        if (pageIndex + 1 < pageCount)
        {
            rows.Add(new[] { new Button("Следующая ➡️", $"cp:{checklist.Token}:{pageIndex + 1}") });
        }

        return new ChecklistPageView(
            ChecklistPageText(pageIndex, pageCount),
            rows,
            pages[pageIndex].Select(item => item.Id).ToArray());
    }

    public int GetPageCount(ShoppingChecklist checklist) => GetPages(checklist).Count;

    private static List<List<ShoppingChecklistItem>> GetPages(ShoppingChecklist checklist)
    {
        var pages = DisplayedChecklistItems(checklist)
            .Chunk(ShoppingChecklist.ItemsPerPage)
            .Select(page => page.ToList())
            .ToList();

        if (pages.Count == 0)
        {
            pages.Add(new List<ShoppingChecklistItem>());
        }

        return pages;
    }

    private static List<ShoppingChecklistItem> DisplayedChecklistItems(ShoppingChecklist checklist)
        => checklist.Items
            .Where(item => checklist.ShowCheckedItems is not false || !item.Checked)
            .OrderBy(item => item.Checked)
            .ThenBy(item => item.Id)
            .ToList();

    private static string ChecklistPageText(int pageIndex, int pageCount)
        => pageCount == 1
            ? "Список:"
            : pageIndex == 0
                ? $"Список: 1/{pageCount}"
                : $"Продолжение списка: {pageIndex + 1}/{pageCount}";
}
