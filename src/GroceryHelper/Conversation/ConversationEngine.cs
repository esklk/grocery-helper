using System.Net;
using System.Text.Json;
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

    public ConversationEngine(IGroceryStore store, IMessenger messenger, ILlmClient llm)
    {
        _store = store;
        _messenger = messenger;
        _llm = llm;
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

        _store.ClearChecklist(chatId);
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

        var checklist = new ShoppingChecklist
        {
            Token = Guid.NewGuid().ToString("N"),
            Items = items.Select((item, index) => new ShoppingChecklistItem { Id = index, Text = item }).ToList(),
            ShowCheckedItems = false
        };
        SaveChecklist(chatId, checklist);

        var copyMessages = ShoppingListFormatter.FormatCopyMessages(items);
        for (var index = 0; index < copyMessages.Count; index++)
        {
            var isLastMessage = index == copyMessages.Count - 1;
            var keyboard = isLastMessage
                ? Buttons.Rows(new[] { new Button("Открыть список с отметками", $"co:{checklist.Token}") })
                : null;
            var messageId = await _messenger.SendAsync(chatId, copyMessages[index], keyboard, ct);
            checklist.CopyMessageIds.Add(messageId);
            if (isLastMessage)
            {
                checklist.CopyMessageId = messageId;
            }

            SaveChecklist(chatId, checklist);
        }
    }

    private async Task HandleChecklistOpenButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        var checklist = LoadChecklist(chatId);
        if (parts.Length != 2 ||
            checklist is null ||
            !string.Equals(checklist.Token, parts[1], StringComparison.Ordinal) ||
            messageId is not { } clickedMessageId ||
            checklist.CopyMessageId != clickedMessageId)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        if (checklist.MessageIds.Count > 0)
        {
            await Send(chatId, "Список с отметками уже открыт.", null, ct);
            return;
        }

        var copyMessageIds = checklist.CopyMessageIds.Count > 0
            ? checklist.CopyMessageIds
            : checklist.CopyMessageId is { } singleCopyMessageId
                ? new List<int> { singleCopyMessageId }
                : new List<int>();
        foreach (var copyMessageId in copyMessageIds)
            await _messenger.DeleteMessageAsync(chatId, copyMessageId, ct);

        checklist.CurrentPage = 0;
        var checklistMessageId = await _messenger.SendAsync(
            chatId,
            ChecklistPageText(0, ChecklistPages(checklist).Count),
            ChecklistKeyboard(checklist, 0),
            ct);
        checklist.MessageIds.Add(checklistMessageId);
        SaveChecklist(chatId, checklist);
    }

    private async Task HandleChecklistVisibilityButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        var checklist = LoadChecklist(chatId);
        if (parts.Length != 2 ||
            checklist is null ||
            !string.Equals(checklist.Token, parts[1], StringComparison.Ordinal) ||
            messageId is not { } clickedMessageId ||
            checklist.MessageIds.Count == 0 ||
            checklist.MessageIds[0] != clickedMessageId)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var showingCheckedItems = checklist.ShowCheckedItems is not false;
        checklist.ShowCheckedItems = !showingCheckedItems;
        SaveChecklist(chatId, checklist);
        await RefreshChecklistMessagesAsync(chatId, checklist, ct);
    }

    private async Task HandleChecklistButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        var checklist = LoadChecklist(chatId);
        if (parts.Length != 3 ||
            checklist is null ||
            !string.Equals(checklist.Token, parts[1], StringComparison.Ordinal) ||
            !int.TryParse(parts[2], out var itemId) ||
            messageId is not { } clickedMessageId)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var pageIndex = checklist.CurrentPage;
        var pages = ChecklistPages(checklist);
        if (!checklist.MessageIds.Contains(clickedMessageId) ||
            pageIndex >= pages.Count ||
            !pages[pageIndex].Any(item => item.Id == itemId))
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var item = checklist.Items.FirstOrDefault(candidate => candidate.Id == itemId);
        if (item is null)
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        item.Checked = !item.Checked;
        SaveChecklist(chatId, checklist);
        await UpdateChecklistMessagesAsync(chatId, checklist, ct);
    }

    private async Task RefreshChecklistMessagesAsync(
        long chatId,
        ShoppingChecklist checklist,
        CancellationToken ct)
    {
        checklist.Token = Guid.NewGuid().ToString("N");
        var pageCount = ChecklistPages(checklist).Count;
        checklist.CurrentPage = Math.Clamp(checklist.CurrentPage, 0, pageCount - 1);
        SaveChecklist(chatId, checklist);
        if (checklist.MessageIds.Count > 0)
        {
            var keep = checklist.MessageIds[0];
            foreach (var oldMessageId in checklist.MessageIds.Skip(1))
                await _messenger.DeleteMessageAsync(chatId, oldMessageId, ct);
            checklist.MessageIds = new List<int> { keep };
            await _messenger.EditMessageAsync(
                chatId, keep, ChecklistPageText(checklist.CurrentPage, pageCount),
                ChecklistKeyboard(checklist, checklist.CurrentPage), ct);
            SaveChecklist(chatId, checklist);
        }
    }

    private async Task HandleChecklistPageButtonAsync(
        long chatId,
        string data,
        int? messageId,
        CancellationToken ct)
    {
        var parts = data.Split(':');
        var checklist = LoadChecklist(chatId);
        if (parts.Length != 3 || checklist is null || checklist.Token != parts[1] ||
            messageId is not { } id || checklist.MessageIds.Count == 0 || checklist.MessageIds[0] != id ||
            !int.TryParse(parts[2], out var page))
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        var pageCount = ChecklistPages(checklist).Count;
        if (page < 0 || page >= pageCount || (page != checklist.CurrentPage - 1 && page != checklist.CurrentPage + 1))
        {
            await Send(chatId, "Этот список уже неактуален.", null, ct);
            return;
        }

        checklist.CurrentPage = page;
        SaveChecklist(chatId, checklist);
        await _messenger.EditMessageAsync(chatId, id, ChecklistPageText(page, pageCount), ChecklistKeyboard(checklist, page), ct);
    }

    private async Task UpdateChecklistMessagesAsync(
        long chatId,
        ShoppingChecklist checklist,
        CancellationToken ct)
    {
        var pages = ChecklistPages(checklist);
        checklist.CurrentPage = Math.Clamp(checklist.CurrentPage, 0, pages.Count - 1);
        var current = new ChecklistPageView(
            ChecklistPageText(checklist.CurrentPage, pages.Count),
            ChecklistKeyboard(checklist, checklist.CurrentPage));
        if (checklist.MessageIds.Count == 0)
        {
            return;
        }

        var messageId = checklist.MessageIds[0];
        foreach (var oldMessageId in checklist.MessageIds.Skip(1))
            await _messenger.DeleteMessageAsync(chatId, oldMessageId, ct);
        checklist.MessageIds = new List<int> { messageId };
        SaveChecklist(chatId, checklist);
        await _messenger.EditMessageAsync(chatId, messageId, current.Text, current.Keyboard, ct);
    }

    private ShoppingChecklist? LoadChecklist(long chatId)
    {
        var json = _store.LoadChecklist(chatId);
        return json is null ? null : JsonSerializer.Deserialize<ShoppingChecklist>(json);
    }

    private void SaveChecklist(long chatId, ShoppingChecklist checklist)
        => _store.SaveChecklist(chatId, JsonSerializer.Serialize(checklist));

    private static List<List<ShoppingChecklistItem>> ChecklistPages(ShoppingChecklist checklist)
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
        => OrderedChecklistItems(checklist)
            .Where(item => checklist.ShowCheckedItems is not false || !item.Checked)
            .ToList();

    private static List<ShoppingChecklistItem> OrderedChecklistItems(ShoppingChecklist checklist)
        => checklist.Items
            .OrderBy(item => item.Checked)
            .ThenBy(item => item.Id)
            .ToList();

    private static string ChecklistPageText(int pageIndex, int pageCount)
        => pageCount == 1
            ? "Список:"
            : pageIndex == 0
                ? $"Список: 1/{pageCount}"
                : $"Продолжение списка: {pageIndex + 1}/{pageCount}";

    private static IReadOnlyList<IReadOnlyList<Button>> ChecklistKeyboard(
        ShoppingChecklist checklist,
        int pageIndex)
    {
        var rows = DisplayedChecklistItems(checklist)
            .Skip(pageIndex * ShoppingChecklist.ItemsPerPage)
            .Take(ShoppingChecklist.ItemsPerPage)
            .Select(item => (IReadOnlyList<Button>)new[]
            {
                new Button(
                    $"{(item.Checked ? "✅" : "⏹")} {item.Text}",
                    $"ck:{checklist.Token}:{item.Id}")
            })
            .ToList();

        var pageCount = ChecklistPages(checklist).Count;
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

        return rows;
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
