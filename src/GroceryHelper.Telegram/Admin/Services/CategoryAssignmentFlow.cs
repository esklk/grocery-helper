using System.Net;
using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Llm.Services;
using GroceryHelper.Core.Parsing;
using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;
using GroceryHelper.Telegram.Session;
using GroceryHelper.Telegram.Session.States;

namespace GroceryHelper.Telegram.Admin.Services;

public sealed class CategoryAssignmentFlow
{
    private readonly IProductRepository _products;
    private readonly ICategoryRepository _categories;
    private readonly ISessionStore _sessions;
    private readonly IMessenger _messenger;
    private readonly ILlmClient _llm;
    private readonly Func<
        long,
        Func<CancellationToken, Task<string?>>,
        CancellationToken,
        Task<string?>> _withTyping;

    public CategoryAssignmentFlow(
        IProductRepository products,
        ICategoryRepository categories,
        ISessionStore sessions,
        IMessenger messenger,
        ILlmClient llm,
        Func<long, Func<CancellationToken, Task<string?>>, CancellationToken, Task<string?>> withTyping)
    {
        _products = products;
        _categories = categories;
        _sessions = sessions;
        _messenger = messenger;
        _llm = llm;
        _withTyping = withTyping;
    }

    public List<string> CollectUnknownProducts(IEnumerable<Ingredient> ingredients)
        => ingredients
            .Select(ingredient => ingredient.Product)
            .Where(product => _products.GetProductCategory(product) is null)
            .GroupBy(TextNormalizer.Normalize)
            .Select(group => group.First())
            .ToList();

    public async Task AssignBatchCategoriesAsync(
        long chatId,
        PlanningState planning,
        CancellationToken ct)
    {
        var categories = _categories.GetCategoryOrder();
        var suggested = await _llm.SuggestCategoriesAsync(planning.PendingProducts, categories, ct);
        var assignments = NormalizeCategoryAssignments(planning.PendingProducts, categories, suggested);
        if (assignments is null)
        {
            return;
        }

        _products.SetProductCategories(assignments);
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

    public async Task PromptNextCategoryAsync(long chatId, Session.Session session, CancellationToken ct)
    {
        var planning = session.Planning!;
        var product = planning.PendingProducts[0];
        var order = _categories.GetCategoryOrder();
        var suggested = await _withTyping(
            chatId,
            token => _llm.SuggestCategoryAsync(product, order, token),
            ct);

        session.ActiveInteraction = InteractionKind.AwaitingCategory;
        session.CategorySelection ??= new CategorySelectionState();
        session.CategorySelection.Product = product;
        SessionStorage.Save(_sessions, chatId, session);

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
            SessionStorage.Save(_sessions, chatId, session);
        }
    }

    public bool TryApplyCategory(Session.Session session, string argument)
    {
        var order = _categories.GetCategoryOrder();
        if (!int.TryParse(argument, out var index) || index < 0 || index >= order.Count ||
            session.Planning is not { PendingProducts.Count: > 0 } planning)
        {
            return false;
        }

        _products.SetProductCategory(planning.PendingProducts[0], order[index]);
        planning.PendingProducts.RemoveAt(0);
        session.ActiveInteraction = InteractionKind.None;
        return true;
    }

    public async Task ClearPromptAsync(long chatId, Session.Session session, CancellationToken ct)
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
