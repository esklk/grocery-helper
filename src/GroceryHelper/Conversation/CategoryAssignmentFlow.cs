using System.Net;
using GroceryHelper.Conversation.State;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Llm;

namespace GroceryHelper.Conversation;

public sealed class CategoryAssignmentFlow
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly ILlmClient _llm;
    private readonly Func<
        long,
        Func<CancellationToken, Task<string?>>,
        CancellationToken,
        Task<string?>> _withTyping;

    public CategoryAssignmentFlow(
        IGroceryStore store,
        IMessenger messenger,
        ILlmClient llm,
        Func<long, Func<CancellationToken, Task<string?>>, CancellationToken, Task<string?>> withTyping)
    {
        _store = store;
        _messenger = messenger;
        _llm = llm;
        _withTyping = withTyping;
    }

    public List<string> CollectUnknownProducts(IEnumerable<Ingredient> ingredients)
        => ingredients
            .Select(ingredient => ingredient.Product)
            .Where(product => _store.GetProductCategory(product) is null)
            .GroupBy(TextNormalizer.Normalize)
            .Select(group => group.First())
            .ToList();

    public async Task AssignBatchCategoriesAsync(
        long chatId,
        PlanningState planning,
        CancellationToken ct)
    {
        var categories = _store.GetCategoryOrder();
        var suggested = await _llm.SuggestCategoriesAsync(planning.PendingProducts, categories, ct);
        var assignments = NormalizeCategoryAssignments(planning.PendingProducts, categories, suggested);
        if (assignments is null)
        {
            return;
        }

        _store.SetProductCategories(assignments);
        planning.PendingProducts.Clear();
        var summary = string.Join(
            "\n",
            assignments.Select(assignment =>
                $"{WebUtility.HtmlEncode(assignment.Product)} — {WebUtility.HtmlEncode(assignment.Category)}"));
        await _messenger.SendAsync(
            chatId,
            $"Новые продукты автоматически распределены по категориям:\n<pre>{summary}</pre>",
            null,
            ct);
    }

    public async Task PromptNextCategoryAsync(long chatId, Session session, CancellationToken ct)
    {
        var planning = session.Planning!;
        var product = planning.PendingProducts[0];
        var order = _store.GetCategoryOrder();
        var suggested = await _withTyping(
            chatId,
            token => _llm.SuggestCategoryAsync(product, order, token),
            ct);

        session.ActiveInteraction = InteractionKind.AwaitingCategory;
        session.CategorySelection ??= new CategorySelectionState();
        session.CategorySelection.Product = product;
        SessionStorage.Save(_store, chatId, session);

        var buttons = order
            .Select((name, index) => (name, index))
            .OrderBy(category => category.name == suggested ? 0 : 1)
            .Select(category => new Button(
                category.name == suggested ? $"⭐ {category.name}" : category.name,
                $"c:{category.index}"));
        var text = $"В какой категории продукт <b>{WebUtility.HtmlEncode(product)}</b>?";
        var keyboard = Buttons.Rows(buttons, 2);
        if (session.CategorySelection.PromptMessageId is { } messageId)
        {
            await _messenger.EditMessageAsync(chatId, messageId, text, keyboard, ct);
        }
        else
        {
            session.CategorySelection.PromptMessageId = await _messenger.SendAsync(chatId, text, keyboard, ct);
            SessionStorage.Save(_store, chatId, session);
        }
    }

    public bool TryApplyCategory(Session session, string argument)
    {
        var order = _store.GetCategoryOrder();
        if (!int.TryParse(argument, out var index) || index < 0 || index >= order.Count ||
            session.Planning is not { PendingProducts.Count: > 0 } planning)
        {
            return false;
        }

        _store.SetProductCategory(planning.PendingProducts[0], order[index]);
        planning.PendingProducts.RemoveAt(0);
        session.ActiveInteraction = InteractionKind.None;
        return true;
    }

    public async Task ClearPromptAsync(long chatId, Session session, CancellationToken ct)
    {
        if (session.CategorySelection?.PromptMessageId is { } messageId)
        {
            await _messenger.DeleteMessageAsync(chatId, messageId, ct);
            session.CategorySelection = null;
        }
    }

    private static IReadOnlyList<ProductCategoryAssignment>? NormalizeCategoryAssignments(
        IReadOnlyList<string> products,
        IReadOnlyList<string> categories,
        IReadOnlyList<ProductCategoryAssignment>? suggested)
    {
        if (suggested is null || suggested.Count != products.Count)
        {
            return null;
        }

        var productNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var product in products)
        {
            var key = TextNormalizer.Normalize(product);
            if (key.Length == 0 || !productNames.TryAdd(key, product))
            {
                return null;
            }
        }

        var categoryNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in categories)
            if (category.Length == 0 || !categoryNames.TryAdd(category, category))
            {
                return null;
            }

        var mapped = new Dictionary<string, ProductCategoryAssignment>(StringComparer.Ordinal);
        foreach (var assignment in suggested)
        {
            var productKey = TextNormalizer.Normalize(assignment.Product);
            var categoryKey = assignment.Category.Trim();
            if (!productNames.TryGetValue(productKey, out var product) ||
                mapped.ContainsKey(productKey) ||
                !categoryNames.TryGetValue(categoryKey, out var category))
            {
                return null;
            }

            mapped.Add(productKey, new ProductCategoryAssignment(product, category));
        }

        return mapped.Count == productNames.Count
            ? products.Select(product => mapped[TextNormalizer.Normalize(product)]).ToList()
            : null;
    }
}
