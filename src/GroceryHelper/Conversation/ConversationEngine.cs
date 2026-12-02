using System.Net;
using GroceryHelper.Conversation.State;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Llm;

namespace GroceryHelper.Conversation;

public sealed class ConversationEngine
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _messenger;
    private readonly ILlmClient _llm;
    private readonly ShoppingChecklistService _checklists;
    private readonly ShoppingChecklistRenderer _checklistRenderer = new();

    public ConversationEngine(IGroceryStore store, IMessenger messenger, ILlmClient llm)
    {
        _store = store;
        _messenger = messenger;
        _llm = llm;
        _checklists = new ShoppingChecklistService(store);
    }

    public async Task OnTextAsync(
        long chatId,
        string text,
        CancellationToken ct = default,
        int? messageId = null)
    {
        var session = SessionStorage.Load(_store, chatId);
        switch (session.ActiveInteraction)
        {
            case InteractionKind.None:
                await StartPlanAsync(chatId, text, ct);
                break;
            case InteractionKind.AwaitingIngredients:
                await HandleIngredientsAsync(chatId, session, text, messageId, ct);
                break;
            case InteractionKind.EditingDish:
                await HandleEditAsync(chatId, session, text, messageId, ct);
                break;
            default:
                await Send(chatId, "Выберите вариант кнопкой выше или отправьте /cancel.", null, ct);
                break;
        }
    }

    public async Task OnButtonAsync(long chatId, string data, CancellationToken ct = default)
        => await OnButtonAsync(chatId, data, null, ct);

    public async Task OnButtonAsync(long chatId, string data, int? messageId, CancellationToken ct = default)
    {
        if (data.StartsWith("co:", StringComparison.Ordinal))
        {
            await HandleChecklistOpenButtonAsync(chatId, data, messageId, ct);
            return;
        }

        if (data.StartsWith("cv:", StringComparison.Ordinal))
        {
            await HandleChecklistVisibilityButtonAsync(chatId, data, messageId, ct);
            return;
        }

        if (data.StartsWith("ck:", StringComparison.Ordinal))
        {
            await HandleChecklistButtonAsync(chatId, data, messageId, ct);
            return;
        }

        if (data.StartsWith("cp:", StringComparison.Ordinal))
        {
            await HandleChecklistPageButtonAsync(chatId, data, messageId, ct);
            return;
        }

        var session = SessionStorage.Load(_store, chatId);

        if (data.StartsWith("m:", StringComparison.Ordinal) && session.ActiveInteraction == InteractionKind.ConfirmingMatch)
        {
            await HandleMatchAsync(chatId, session, data[2..], messageId, ct);
        }
        else if (data == "skip" && session.ActiveInteraction == InteractionKind.AwaitingIngredients)
        {
            await HandleSkipAsync(chatId, session, messageId, ct);
        }
        else if (data.StartsWith("c:", StringComparison.Ordinal) &&
                 session.ActiveInteraction == InteractionKind.AwaitingCategory)
        {
            await HandleCategoryAsync(chatId, session, data[2..], ct);
        }
        else
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
        }
    }

    private async Task StartPlanAsync(long chatId, string text, CancellationToken ct)
    {
        var parsed = ListParser.Parse(text);
        if (parsed.Count == 0)
        {
            await Send(
                chatId,
                "Не нашёл блюд в сообщении. Пришлите список вида: «1. Паэлья с курицей х3».",
                null,
                ct);
            return;
        }

        _checklists.Clear(chatId);
        var names = _store.GetDishNames();
        var known = parsed.Count(line => DishMatcher.Match(line.Name, names).Kind == MatchKind.Exact);
        var session = new Session
        {
            ActiveInteraction = InteractionKind.Planning,
            Planning = new PlanningState
            {
                Lines = parsed.Select(line => new PlannedLine { Name = line.Name, Meals = line.Meals }).ToList()
            }
        };

        var statusText =
            $"Распознано блюд: {parsed.Count}. В базе: {known}, нужно уточнить: {parsed.Count - known}.";
        session.Planning.PlanStatusText = statusText;
        session.Planning.PlanStatusMessageId = await Send(
            chatId,
            statusText,
            null,
            ct);
        await AdvanceAsync(chatId, session, ct);
    }

    private async Task AdvanceAsync(long chatId, Session session, CancellationToken ct)
    {
        var planning = session.Planning!;
        while (planning.Cursor < planning.Lines.Count)
        {
            var line = planning.Lines[planning.Cursor];
            if (line.DishId is null)
            {
                var match = DishMatcher.Match(line.Name, _store.GetDishNames());
                if (match.Kind == MatchKind.Exact)
                {
                    line.DishId = match.Candidates[0].DishId;
                }
                else if (match.Kind == MatchKind.Suggest)
                {
                    await UpdatePlanStatusAsync(chatId, session, false, ct);
                    await AskMatchAsync(chatId, session, line, match, ct);
                    return;
                }
                else
                {
                    await UpdatePlanStatusAsync(chatId, session, false, ct);
                    await BeginNewDishAsync(chatId, session, line, ct);
                    return;
                }
            }

            planning.Cursor++;
        }

        await FinishAsync(chatId, session, ct);
    }

    private async Task AskMatchAsync(
        long chatId,
        Session session,
        PlannedLine line,
        MatchResult match,
        CancellationToken ct)
    {
        session.ActiveInteraction = InteractionKind.ConfirmingMatch;
        session.Planning!.Candidates = match.Candidates.Select(candidate => candidate.DishId).ToList();
        SessionStorage.Save(_store, chatId, session);

        var buttons = new List<Button>();
        foreach (var candidate in match.Candidates)
        {
            var dish = _store.GetDish(candidate.DishId);
            if (dish is not null)
            {
                buttons.Add(new Button(dish.Name, $"m:{candidate.DishId}"));
            }
        }

        buttons.Add(new Button("➕ Новое блюдо", "m:new"));
        await Send(
            chatId,
            $"Не нашёл точного совпадения для <b>{Esc(line.Name)}</b>. Это одно из этих блюд?",
            Buttons.Rows(buttons),
            ct);
    }

    private async Task HandleMatchAsync(
        long chatId,
        Session session,
        string arg,
        int? messageId,
        CancellationToken ct)
    {
        var planning = session.Planning!;
        var line = planning.Lines[planning.Cursor];
        if (arg == "new")
        {
            await DeleteMessageIfKnownAsync(chatId, messageId, ct);
            await BeginNewDishAsync(chatId, session, line, ct);
            return;
        }

        if (!long.TryParse(arg, out var id) || !planning.Candidates.Contains(id))
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        _store.AddSynonym(id, line.Name);
        line.DishId = id;
        session.ActiveInteraction = InteractionKind.None;
        planning.Candidates.Clear();
        await AdvanceAsync(chatId, session, ct);
    }

    private async Task BeginNewDishAsync(long chatId, Session session, PlannedLine line, CancellationToken ct)
    {
        session.ActiveInteraction = InteractionKind.AwaitingIngredients;
        session.Planning!.Candidates.Clear();
        SessionStorage.Save(_store, chatId, session);

        var draft = await WithTypingAsync(
            chatId,
            token => _llm.SuggestIngredientsAsync(line.Name, token),
            ct);
        var text =
            $"Новое блюдо: <b>{Esc(line.Name)}</b>.\n" +
            "Количества указывайте на одного человека (на 1 порцию): штуки («Куриные ножки 4») или с единицей («Мука 100 г», «Молоко 0,2 л»). Если количество неважно, не пишите его.\n" +
            "Отправьте продукты, по одному в строке, например:\n<pre>Куриные ножки 4\nЧеснок</pre>\n";
        if (draft is not null)
        {
            text += $"Черновик — поправьте и отправьте:\n<pre>{Esc(draft)}</pre>";
        }

        await Send(
            chatId,
            text,
            Buttons.Rows(new[] { new Button("Пропустить блюдо", "skip") }),
            ct);
    }

    private async Task HandleIngredientsAsync(
        long chatId,
        Session session,
        string text,
        int? messageId,
        CancellationToken ct)
    {
        var ingredients = IngredientTextParser.Parse(text);
        if (ingredients.Count == 0)
        {
            await Send(chatId, "Не увидел ни одного продукта. Отправьте их по одному в строке.", null, ct);
            return;
        }

        var planning = session.Planning!;
        var line = planning.Lines[planning.Cursor];
        line.DishId = _store.SaveDish(null, line.Name, ingredients);
        session.ActiveInteraction = InteractionKind.None;
        planning.PendingProducts = UnknownProducts(ingredients);
        await AfterCategoriesAsync(chatId, session, ct, tryBatchCategorization: true);
        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
    }

    private async Task HandleSkipAsync(
        long chatId,
        Session session,
        int? messageId,
        CancellationToken ct)
    {
        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
        var planning = session.Planning!;
        planning.Lines.RemoveAt(planning.Cursor);
        planning.SkippedCount++;
        session.ActiveInteraction = InteractionKind.None;
        await AdvanceAsync(chatId, session, ct);
    }

    private async Task UpdatePlanStatusAsync(
        long chatId,
        Session session,
        bool complete,
        CancellationToken ct)
    {
        var planning = session.Planning!;
        if (planning.PlanStatusMessageId is not { } messageId)
        {
            return;
        }

        var names = _store.GetDishNames();
        var recognized = planning.Lines.Count(line =>
            line.DishId is not null ||
            DishMatcher.Match(line.Name, names).Kind == MatchKind.Exact);
        var status = complete
            ? planning.SkippedCount == 0
                ? $"Все блюда распознаны: {recognized}."
                : $"Список обработан. Распознано блюд: {recognized}, пропущено: {planning.SkippedCount}."
            : $"Распознано блюд: {planning.Lines.Count + planning.SkippedCount}. " +
              $"В базе: {recognized}, нужно уточнить: {planning.Lines.Count - recognized}." +
              (planning.SkippedCount == 0 ? "" : $" Пропущено: {planning.SkippedCount}.");

        if (status == planning.PlanStatusText)
        {
            return;
        }

        await _messenger.EditMessageAsync(chatId, messageId, status, null, ct);
        planning.PlanStatusText = status;
        SessionStorage.Save(_store, chatId, session);
    }

    private Task DeleteMessageIfKnownAsync(long chatId, int? messageId, CancellationToken ct)
        => messageId is { } id ? _messenger.DeleteMessageAsync(chatId, id, ct) : Task.CompletedTask;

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

    private List<string> UnknownProducts(IEnumerable<Ingredient> ingredients)
        => ingredients
            .Select(ingredient => ingredient.Product)
            .Where(product => _store.GetProductCategory(product) is null)
            .GroupBy(TextNormalizer.Normalize)
            .Select(group => group.First())
            .ToList();

    private async Task AfterCategoriesAsync(
        long chatId,
        Session session,
        CancellationToken ct,
        bool tryBatchCategorization = false)
    {
        var planning = session.Planning!;
        if (planning.PendingProducts.Count > 0 && tryBatchCategorization)
        {
            var categories = _store.GetCategoryOrder();
            var suggested = await _llm.SuggestCategoriesAsync(planning.PendingProducts, categories, ct);
            var assignments = NormalizeCategoryAssignments(planning.PendingProducts, categories, suggested);
            if (assignments is not null)
            {
                _store.SetProductCategories(assignments);
                planning.PendingProducts.Clear();
                var summary = string.Join(
                    "\n",
                    assignments.Select(assignment =>
                        $"{Esc(assignment.Product)} — {Esc(assignment.Category)}"));
                await Send(
                    chatId,
                    $"Новые продукты автоматически распределены по категориям:\n<pre>{summary}</pre>",
                    null,
                    ct);
            }
        }

        if (planning.PendingProducts.Count > 0)
        {
            await AskNextCategoryAsync(chatId, session, ct);
            await UpdatePlanStatusAsync(chatId, session, false, ct);
            return;
        }

        if (session.CategorySelection?.PromptMessageId is { } messageId)
        {
            await _messenger.DeleteMessageAsync(chatId, messageId, ct);
            session.CategorySelection = null;
        }

        if (planning.Lines.Count == 0)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Сохранено.", null, ct);
        }
        else
        {
            await AdvanceAsync(chatId, session, ct);
        }
    }

    private async Task HandleEditAsync(
        long chatId,
        Session session,
        string text,
        int? messageId,
        CancellationToken ct)
    {
        var ingredients = IngredientTextParser.Parse(text);
        if (ingredients.Count == 0)
        {
            await Send(chatId, "Не увидел ни одного продукта. Отправьте новый список целиком или /cancel.", null, ct);
            return;
        }

        var dish = session.DishEdit is { } edit ? _store.GetDish(edit.DishId) : null;
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        _store.SaveDish(dish.Id, dish.Name, ingredients);
        session.ActiveInteraction = InteractionKind.None;
        session.DishEdit = null;
        session.Planning ??= new PlanningState();
        session.Planning.PendingProducts = UnknownProducts(ingredients);
        await AfterCategoriesAsync(chatId, session, ct, tryBatchCategorization: true);
        await DeleteMessageIfKnownAsync(chatId, messageId, ct);
    }

    private async Task AskNextCategoryAsync(long chatId, Session session, CancellationToken ct)
    {
        var planning = session.Planning!;
        var product = planning.PendingProducts[0];
        var order = _store.GetCategoryOrder();
        var suggested = await WithTypingAsync(
            chatId,
            token => _llm.SuggestCategoryAsync(product, order, token),
            ct);

        session.ActiveInteraction = InteractionKind.AwaitingCategory;
        session.CategorySelection ??= new CategorySelectionState { Product = product };
        session.CategorySelection.Product = product;
        SessionStorage.Save(_store, chatId, session);

        var buttons = order
            .Select((name, index) => (name, index))
            .OrderBy(category => category.name == suggested ? 0 : 1)
            .Select(category => new Button(
                category.name == suggested ? $"⭐ {category.name}" : category.name,
                $"c:{category.index}"));

        var text = $"В какой категории продукт <b>{Esc(product)}</b>?";
        var keyboard = Buttons.Rows(buttons, 2);
        if (session.CategorySelection.PromptMessageId is { } messageId)
        {
            await _messenger.EditMessageAsync(chatId, messageId, text, keyboard, ct);
        }
        else
        {
            session.CategorySelection.PromptMessageId = await Send(chatId, text, keyboard, ct);
            SessionStorage.Save(_store, chatId, session);
        }
    }

    private async Task HandleCategoryAsync(long chatId, Session session, string arg, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder();
        if (!int.TryParse(arg, out var index) || index < 0 || index >= order.Count)
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        var category = order[index];
        var planning = session.Planning!;
        _store.SetProductCategory(planning.PendingProducts[0], category);
        planning.PendingProducts.RemoveAt(0);
        session.ActiveInteraction = InteractionKind.None;
        await AfterCategoriesAsync(chatId, session, ct);
    }

    private async Task FinishAsync(long chatId, Session session, CancellationToken ct)
    {
        await UpdatePlanStatusAsync(chatId, session, true, ct);

        var plan = new List<PlannedDish>();
        foreach (var line in session.Planning!.Lines)
        {
            if (line.DishId is { } id && _store.GetDish(id) is { } dish)
            {
                plan.Add(new PlannedDish(dish, line.Meals));
            }
        }

        SessionStorage.Clear(_store, chatId);
        var shoppingList = ShoppingListBuilder.Build(
            plan,
            _store.GetPortions(),
            _store.GetCategoryOrder(),
            _store.GetProductCategory);
        var items = ShoppingListFormatter.FormatItems(shoppingList);
        if (items.Count == 0)
        {
            await Send(chatId, "Список пуст.", null, ct);
            return;
        }

        var checklist = _checklists.Create(chatId, items);

        var copyMessages = _checklistRenderer.RenderCopyMessages(items, checklist.Token);
        for (var index = 0; index < copyMessages.Count; index++)
        {
            var isLastMessage = index == copyMessages.Count - 1;
            var messageId = await _messenger.SendAsync(
                chatId,
                copyMessages[index].Text,
                copyMessages[index].Keyboard,
                ct);
            _checklists.AddCopyMessage(checklist, messageId, isLastMessage);
            _checklists.Save(chatId, checklist);
        }
    }

    private async Task HandleChecklistOpenButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        if (parts.Length != 2)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var result = _checklists.TryOpen(chatId, parts[1], messageId, out var checklist);
        if (result == ChecklistActionResult.Stale)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        if (result == ChecklistActionResult.AlreadyOpen)
        {
            await Send(chatId, "Список с отметками уже открыт.", null, ct);
            return;
        }

        var activeChecklist = checklist!;
        var copyMessageIds = activeChecklist.CopyMessageIds.Count > 0
            ? activeChecklist.CopyMessageIds
            : activeChecklist.CopyMessageId is { } singleCopyMessageId
                ? new List<int> { singleCopyMessageId }
                : new List<int>();
        foreach (var copyMessageId in copyMessageIds)
            await _messenger.DeleteMessageAsync(chatId, copyMessageId, ct);

        var page = _checklistRenderer.RenderPage(activeChecklist, 0);
        var checklistMessageId = await _messenger.SendAsync(
            chatId,
            page.Text,
            page.Keyboard,
            ct);
        _checklists.AddInteractiveMessage(activeChecklist, checklistMessageId);
        _checklists.Save(chatId, activeChecklist);
    }

    private async Task HandleChecklistVisibilityButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        var checklist = _checklists.Load(chatId);
        if (parts.Length != 2 || checklist is null)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var pageCount = _checklistRenderer.GetPageCount(checklist);
        if (_checklists.TryToggleVisibility(checklist, parts[1], messageId, pageCount) !=
            ChecklistActionResult.Applied)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        _checklists.Save(chatId, checklist);
        await RefreshChecklistMessagesAsync(chatId, checklist, ct);
    }

    private async Task HandleChecklistButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        var checklist = _checklists.Load(chatId);
        if (parts.Length != 3 || checklist is null || !int.TryParse(parts[2], out var itemId))
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var pageCount = _checklistRenderer.GetPageCount(checklist);
        if (checklist.CurrentPage < 0 || checklist.CurrentPage >= pageCount)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var page = _checklistRenderer.RenderPage(checklist, checklist.CurrentPage);
        if (_checklists.TryToggleItem(checklist, parts[1], itemId, messageId, page.ItemIds) !=
            ChecklistActionResult.Applied)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        _checklists.Save(chatId, checklist);
        await UpdateChecklistMessagesAsync(chatId, checklist, ct);
    }

    private async Task RefreshChecklistMessagesAsync(
        long chatId,
        ShoppingChecklist checklist,
        CancellationToken ct)
    {
        var pageCount = _checklistRenderer.GetPageCount(checklist);
        _checklists.ClampCurrentPage(checklist, pageCount);
        _checklists.Save(chatId, checklist);
        if (checklist.MessageIds.Count > 0)
        {
            var keep = checklist.MessageIds[0];
            foreach (var oldMessageId in checklist.MessageIds.Skip(1))
                await _messenger.DeleteMessageAsync(chatId, oldMessageId, ct);
            _checklists.KeepOnlyInteractiveMessage(checklist, keep);
            var page = _checklistRenderer.RenderPage(checklist, checklist.CurrentPage);
            await _messenger.EditMessageAsync(
                chatId, keep, page.Text, page.Keyboard, ct);
            _checklists.Save(chatId, checklist);
        }
    }

    private async Task HandleChecklistPageButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        var checklist = _checklists.Load(chatId);
        if (parts.Length != 3 || checklist is null || !int.TryParse(parts[2], out var page))
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var pageCount = _checklistRenderer.GetPageCount(checklist);
        if (_checklists.TryChangePage(checklist, parts[1], page, messageId, pageCount) !=
            ChecklistActionResult.Applied)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        _checklists.Save(chatId, checklist);
        var renderedPage = _checklistRenderer.RenderPage(checklist, page);
        await _messenger.EditMessageAsync(chatId, messageId!.Value, renderedPage.Text, renderedPage.Keyboard, ct);
    }

    private async Task UpdateChecklistMessagesAsync(
        long chatId,
        ShoppingChecklist checklist,
        CancellationToken ct)
    {
        var pageCount = _checklistRenderer.GetPageCount(checklist);
        _checklists.ClampCurrentPage(checklist, pageCount);
        if (checklist.MessageIds.Count == 0)
        {
            return;
        }

        var messageId = checklist.MessageIds[0];
        foreach (var oldMessageId in checklist.MessageIds.Skip(1))
            await _messenger.DeleteMessageAsync(chatId, oldMessageId, ct);
        _checklists.KeepOnlyInteractiveMessage(checklist, messageId);
        _checklists.Save(chatId, checklist);
        var current = _checklistRenderer.RenderPage(checklist, checklist.CurrentPage);
        await _messenger.EditMessageAsync(chatId, messageId, current.Text, current.Keyboard, ct);
    }

    private Task<int> Send(
        long chatId,
        string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard,
        CancellationToken ct)
        => _messenger.SendAsync(chatId, html, keyboard, ct);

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
            await _messenger.SendTypingAsync(chatId, ct);
    }

    private static string Esc(string value) => WebUtility.HtmlEncode(value);
}
