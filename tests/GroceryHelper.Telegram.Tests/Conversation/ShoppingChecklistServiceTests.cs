using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Shopping.Models;
using GroceryHelper.Telegram.Shopping.Services;

namespace GroceryHelper.Telegram.Tests.Conversation;

public sealed class ShoppingChecklistServiceTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");

    public void Dispose() => _store.Dispose();

    [Fact]
    public void Checklist_service_persists_transitions_and_rejects_stale_callbacks()
    {
        var service = new ShoppingChecklistService(_store);
        var renderer = new ShoppingChecklistRenderer();
        var checklist = service.Create(
            Chat,
            Enumerable.Range(0, ShoppingChecklist.ItemsPerPage + 1)
                .Select(index => $"Продукт {index:00}")
                .ToArray());
        service.AddCopyMessage(checklist, 10, isLast: true);
        service.Save(Chat, checklist);

        Assert.Equal(
            ChecklistActionResult.Applied,
            service.TryOpen(Chat, checklist.Token, 10, out checklist));
        service.AddInteractiveMessage(checklist!, 11);
        service.Save(Chat, checklist!);

        var current = checklist!;
        var pageCount = renderer.GetPageCount(current);
        Assert.Equal(
            ChecklistActionResult.Applied,
            service.TryToggleItem(
                current,
                current.Token,
                0,
                11,
                renderer.RenderPage(current, current.CurrentPage).ItemIds));
        service.Save(Chat, current);
        Assert.True(service.Load(Chat)!.Items[0].Checked);

        var oldToken = current.Token;
        Assert.Equal(
            ChecklistActionResult.Applied,
            service.TryToggleVisibility(current, oldToken, 11, pageCount));
        Assert.True(current.ShowCheckedItems);
        Assert.NotEqual(oldToken, current.Token);
        Assert.Equal(
            ChecklistActionResult.Stale,
            service.TryToggleVisibility(current, oldToken, 11, pageCount));

        Assert.Equal(
            ChecklistActionResult.Applied,
            service.TryChangePage(current, current.Token, 1, 11, pageCount));
        Assert.Equal(1, current.CurrentPage);
        Assert.Equal(
            ChecklistActionResult.Stale,
            service.TryChangePage(current, current.Token, 2, 11, pageCount));
    }
}
