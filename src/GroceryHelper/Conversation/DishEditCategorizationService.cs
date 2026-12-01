using System.Net;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Llm;

namespace GroceryHelper.Conversation;

public sealed class DishEditCategorizationService
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly ILlmClient _llm;

    public DishEditCategorizationService(IGroceryStore store, IMessenger messenger, ILlmClient llm)
    {
        _store = store;
        _messenger = messenger;
        _llm = llm;
    }

    public async Task AfterDishEditedAsync(
        long chatId,
        Session session,
        IEnumerable<Ingredient> ingredients,
        CancellationToken ct)
    {
        session.Phase = Phase.Idle;
        session.EditDishId = null;
        session.PendingProducts = UnknownProducts(ingredients);
        await ContinueCategorizationAsync(chatId, session, tryBatchCategorization: true, ct);
    }

    public async Task<bool> TryHandleCategoryCallbackAsync(
        long chatId,
        string prefix,
        string argument,
        CancellationToken ct)
    {
        if (prefix != "c")
        {
            return false;
        }

        var session = SessionStorage.Load(_store, chatId);
        if (!session.IsDishEditCategorization || session.Phase != Phase.AwaitingCategory)
        {
            return false;
        }

        var order = _store.GetCategoryOrder();
        if (!int.TryParse(argument, out var index) ||
            index < 0 ||
            index >= order.Count ||
            session.PendingProducts.Count == 0)
        {
            await _messenger.SendAsync(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return true;
        }

        _store.SetProductCategory(session.PendingProducts[0], order[index]);
        session.PendingProducts.RemoveAt(0);
        session.Phase = Phase.Idle;
        await ContinueCategorizationAsync(chatId, session, tryBatchCategorization: false, ct);
        return true;
    }

    private async Task ContinueCategorizationAsync(
        long chatId,
        Session session,
        bool tryBatchCategorization,
        CancellationToken ct)
    {
        if (session.PendingProducts.Count > 0 && tryBatchCategorization)
        {
            var categories = _store.GetCategoryOrder();
            var suggested = await _llm.SuggestCategoriesAsync(session.PendingProducts, categories, ct);
            var assignments = NormalizeCategoryAssignments(session.PendingProducts, categories, suggested);
            if (assignments is not null)
            {
                _store.SetProductCategories(assignments);
                session.PendingProducts.Clear();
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
        }

        if (session.PendingProducts.Count > 0)
        {
            await AskNextCategoryAsync(chatId, session, ct);
            return;
        }

        if (session.CategoryPromptMessageId is { } messageId)
        {
            await _messenger.DeleteMessageAsync(chatId, messageId, ct);
            session.CategoryPromptMessageId = null;
        }

        SessionStorage.Clear(_store, chatId);
        await _messenger.SendAsync(chatId, "Сохранено.", null, ct);
    }

    private async Task AskNextCategoryAsync(long chatId, Session session, CancellationToken ct)
    {
        var product = session.PendingProducts[0];
        var order = _store.GetCategoryOrder();
        var suggested = await WithTypingAsync(
            chatId,
            token => _llm.SuggestCategoryAsync(product, order, token),
            ct);

        session.Phase = Phase.AwaitingCategory;
        session.IsDishEditCategorization = true;
        SessionStorage.Save(_store, chatId, session);

        var buttons = order
            .Select((name, index) => (name, index))
            .OrderBy(category => category.name == suggested ? 0 : 1)
            .Select(category => new Button(
                category.name == suggested ? $"⭐ {category.name}" : category.name,
                $"c:{category.index}"));

        var text = $"В какой категории продукт <b>{WebUtility.HtmlEncode(product)}</b>?";
        var keyboard = Buttons.Rows(buttons, 2);
        if (session.CategoryPromptMessageId is { } messageId)
        {
            await _messenger.EditMessageAsync(chatId, messageId, text, keyboard, ct);
        }
        else
        {
            session.CategoryPromptMessageId = await _messenger.SendAsync(chatId, text, keyboard, ct);
            SessionStorage.Save(_store, chatId, session);
        }
    }

    private List<string> UnknownProducts(IEnumerable<Ingredient> ingredients)
        => ingredients
            .Select(ingredient => ingredient.Product)
            .Where(product => _store.GetProductCategory(product) is null)
            .GroupBy(TextNormalizer.Normalize)
            .Select(group => group.First())
            .ToList();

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

    private async Task<T> WithTypingAsync<T>(
        long chatId,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken ct)
    {
        await _messenger.SendTypingAsync(chatId, ct);
        var response = operation(ct);
        using var typingCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var typing = RefreshTypingAsync(chatId, typingCancellation.Token);

        try
        {
            return await response;
        }
        finally
        {
            typingCancellation.Cancel();
            try
            {
                await typing;
            }
            catch (OperationCanceledException) when (typingCancellation.IsCancellationRequested)
            {
            }
        }
    }

    private async Task RefreshTypingAsync(long chatId, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(4));
        while (await timer.WaitForNextTickAsync(ct))
        {
            await _messenger.SendTypingAsync(chatId, ct);
        }
    }
}
