using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Bot;
using GroceryHelper.Telegram.Session;
using GroceryHelper.Telegram.Session.States;
using GroceryHelper.Telegram.Shopping.Models;
using GroceryHelper.Telegram.Tests.Support;

namespace GroceryHelper.Telegram.Tests.Conversation;

public class ConversationEngineTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _messenger = new();
    private readonly FakeLlm _llm = new();
    private readonly ConversationEngine _engine;

    public ConversationEngineTests() => _engine = CreateEngine(_llm);

    private ConversationEngine CreateEngine(FakeLlm llm)
        => new(_store, _store, _store, _store, _store, _store, _messenger, llm);

    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task Known_dish_goes_straight_to_the_list()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Обед\n1. Драники х2");

        Assert.Contains("Все блюда распознаны: 1.", _messenger.Messages[0].Html);
        Assert.Contains("<pre>Картошка х8</pre>", _messenger.Last.Html);
        Assert.Contains("Открыть список с отметками", _messenger.Last.ButtonTexts);
        await OpenChecklistAsync();
        Assert.Contains("⏹ Картошка х8", _messenger.Last.ButtonTexts);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Copyable_list_opens_interactive_mode_without_duplicate_pages()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Драники");

        var copyMessage = _messenger.Last;
        var openData = Assert.Single(copyMessage.ButtonData);
        Assert.Contains("<pre>Картошка х4</pre>", copyMessage.Html);
        await _engine.OnButtonAsync(Chat, openData, copyMessage.MessageId);

        var checklist = System.Text.Json.JsonSerializer.Deserialize<ShoppingChecklist>(_store.LoadChecklist(Chat)!);
        Assert.NotNull(checklist);
        Assert.Single(checklist.MessageIds);
        Assert.Contains(copyMessage.MessageId, _messenger.DeletedMessageIds);
        Assert.Contains("⏹ Картошка х4", ProductButtonTexts(CurrentChecklistPage()));

        var messageCount = _messenger.Messages.Count;
        await _engine.OnButtonAsync(Chat, openData, copyMessage.MessageId);

        Assert.Equal(messageCount + 1, _messenger.Messages.Count);
        Assert.Contains("уже открыт", _messenger.Last.Html);
        checklist = System.Text.Json.JsonSerializer.Deserialize<ShoppingChecklist>(_store.LoadChecklist(Chat)!);
        Assert.NotNull(checklist);
        Assert.Single(checklist.MessageIds);
    }

    [Fact]
    public async Task Plan_status_counts_known_dishes_after_the_first_unrecognized_dish()
    {
        _store.SaveDish(null, "Бутерброд с авокадо и солёным лососем", Array.Empty<Ingredient>());
        _store.SaveDish(null, "Карбонара", Array.Empty<Ingredient>());
        _store.SaveDish(null, "Бурито с тунцом", Array.Empty<Ingredient>());
        _store.SaveDish(null, "Сырники с маскарпоне и джемом", Array.Empty<Ingredient>());

        await _engine.OnTextAsync(
            Chat,
            """
            Завтрак
            1. Бутерброд с авокадо и солёным лососем х3

            Обед
            2. Карбонара х2
            3. Рис овощи ипалтус х2

            Ужин
            1. Онигири с запеченым лососем х2
            2. Бурито с тунцом х2
            3. Сырники с маскарпоне и джемом х3
            """);

        Assert.Contains("Распознано блюд: 6. В базе: 4, нужно уточнить: 2.", _messenger.Messages[0].Html);
    }

    [Fact]
    public async Task Unknown_dish_asks_for_ingredients_then_category_then_builds_list()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        Assert.Contains("Новое блюдо", _messenger.Last.Html);
        Assert.DoesNotContain("Подсказка недоступна", _messenger.Last.Html);
        Assert.Contains("Отправьте продукты", _messenger.Last.Html);
        Assert.Equal(new[] { Chat }, _messenger.TypingChats);

        await _engine.OnTextAsync(Chat, "Картошка 2", messageId: 42);
        Assert.Equal(1, _llm.BatchCategoryCalls);
        Assert.Contains(42, _messenger.DeletedMessageIds);
        Assert.Contains("c:1", _messenger.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, "c:1");

        Assert.Contains("Все блюда распознаны: 1.", _messenger.Messages[0].Html);
        await OpenChecklistAsync();
        Assert.Contains("⏹ Картошка х4", _messenger.Last.ButtonTexts);
        Assert.Equal("Овощи", _store.GetProductCategory("Картошка"));
        Assert.Equal("Картошка",
            Assert.Single(_store.GetDish(Assert.Single(_store.ListDishes(null)).Id)!.Ingredients).Product);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Valid_batch_categories_are_saved_without_user_approval()
    {
        _llm.BatchCategories = new[]
        {
            new ProductCategoryAssignment("Молоко", "Молочка"),
            new ProductCategoryAssignment("Картошка", "Овощи")
        };

        await _engine.OnTextAsync(Chat, "Драники");
        await _engine.OnTextAsync(Chat, "Картошка 2\nМолоко 1");

        Assert.Equal(new[] { "Картошка", "Молоко" }, _llm.LastBatchProducts);
        Assert.Equal(1, _llm.BatchCategoryCalls);
        Assert.Equal(0, _llm.SingleCategoryCalls);
        Assert.Equal("Овощи", _store.GetProductCategory("Картошка"));
        Assert.Equal("Молочка", _store.GetProductCategory("Молоко"));
        var notification = Assert.Single(_messenger.Messages, message =>
            message.Html.Contains("автоматически распределены", StringComparison.Ordinal));
        Assert.Contains("Картошка — Овощи", notification.Html);
        Assert.Contains("Молоко — Молочка", notification.Html);
        Assert.DoesNotContain(_messenger.Messages, message =>
            message.Html.StartsWith("В какой категории продукт", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Incomplete_batch_categories_fall_back_without_partial_writes()
    {
        _llm.BatchCategories = new[]
        {
            new ProductCategoryAssignment("Картошка", "Овощи")
        };

        await _engine.OnTextAsync(Chat, "Драники");
        await _engine.OnTextAsync(Chat, "Картошка 2\nМолоко 1");

        Assert.Equal(1, _llm.BatchCategoryCalls);
        Assert.Null(_store.GetProductCategory("Картошка"));
        Assert.Null(_store.GetProductCategory("Молоко"));
        Assert.Contains("В какой категории продукт", _messenger.Last.Html);
        Assert.Equal(1, _llm.SingleCategoryCalls);
    }

    [Fact]
    public async Task Llm_draft_is_shown_and_suggested_category_is_marked()
    {
        _llm.Ingredients = "Свёкла 1\nКартошка 2";
        _llm.Category = "Овощи";

        await _engine.OnTextAsync(Chat, "Борщ");
        Assert.Contains("Черновик", _messenger.Last.Html);
        Assert.Contains("Свёкла 1", _messenger.Last.Html);

        await _engine.OnTextAsync(Chat, "Свёкла 1\nКартошка 2");
        Assert.Contains("Свёкла", _messenger.Last.Html);
        var starred = _messenger.Last.Keyboard!.SelectMany(row => row).First();
        Assert.Equal("⭐ Овощи", starred.Text);
        Assert.Equal("c:1", starred.Data);
        Assert.Equal(new[] { Chat, Chat }, _messenger.TypingChats);
    }

    [Fact]
    public async Task Category_prompt_is_reused_for_next_product_and_deleted_when_done()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        await _engine.OnTextAsync(Chat, "Картошка 2\nМолоко 1");

        var prompt = _messenger.Last;
        var promptMessageCount = _messenger.Messages.Count;
        _messenger.EditedTextMessageIds.Clear();
        await _engine.OnButtonAsync(Chat, "c:1", prompt.MessageId);

        Assert.Equal(promptMessageCount, _messenger.Messages.Count);
        Assert.Equal(new[] { prompt.MessageId }, _messenger.EditedTextMessageIds);
        Assert.Contains("Молоко", _messenger.Messages.Single(message => message.MessageId == prompt.MessageId).Html);

        await _engine.OnButtonAsync(Chat, "c:2", prompt.MessageId);

        Assert.Equal(new[] { prompt.MessageId }, _messenger.DeletedMessageIds);
    }

    [Fact]
    public async Task Known_products_do_not_trigger_category_questions()
    {
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Драники");
        await _engine.OnTextAsync(Chat, "Картошка 2");

        Assert.Equal(0, _llm.BatchCategoryCalls);
        Assert.Equal(0, _llm.SingleCategoryCalls);
        await OpenChecklistAsync();
        Assert.Contains("⏹ Картошка х4", _messenger.Last.ButtonTexts);
    }

    [Fact]
    public async Task Similar_name_is_confirmed_by_button_and_remembered_as_synonym()
    {
        var id = _store.SaveDish(
            null,
            "Паэлья с курицей и овощами",
            new[] { new Ingredient("Рис", null) });
        _store.SetProductCategory("Рис", "Крупы");

        await _engine.OnTextAsync(Chat, "Паэлья с курицей х3");
        var prompt = _messenger.Last;
        Assert.Contains($"m:{id}", prompt.ButtonData);
        Assert.Contains("m:new", prompt.ButtonData);

        await _engine.OnButtonAsync(Chat, $"m:{id}", prompt.MessageId);
        Assert.Contains(prompt.MessageId, _messenger.DeletedMessageIds);
        await OpenChecklistAsync();
        Assert.Contains("⏹ Рис (Паэлья с курицей и овощами х3)", _messenger.Last.ButtonTexts);

        var before = _messenger.Messages.Count;
        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        Assert.Null(_messenger.Messages[before].Keyboard);
        await OpenChecklistAsync();
        Assert.Contains("⏹ Рис", Assert.Single(ProductButtonTexts(_messenger.Last)));
    }

    [Fact]
    public async Task Choosing_new_dish_from_suggestions_deletes_prompt_and_starts_ingredient_entry()
    {
        var id = _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());

        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        var prompt = _messenger.Last;
        await _engine.OnButtonAsync(Chat, "m:new", prompt.MessageId);

        Assert.Contains(prompt.MessageId, _messenger.DeletedMessageIds);
        Assert.Contains("Новое блюдо", _messenger.Last.Html);
        Assert.Single(_store.ListDishes(null));
        Assert.NotEqual(0, id);
    }

    [Fact]
    public async Task Skipping_new_dish_after_suggestion_continues_with_remaining_dishes()
    {
        _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());
        _store.SaveDish(null, "Драники", Array.Empty<Ingredient>());

        await _engine.OnTextAsync(Chat, "Драники\nПаэлья с курицей\nБорщ");
        var matchPrompt = _messenger.Last;
        await _engine.OnButtonAsync(Chat, "m:new", matchPrompt.MessageId);
        var ingredientsPrompt = _messenger.Last;

        await _engine.OnButtonAsync(Chat, "skip", ingredientsPrompt.MessageId);

        Assert.Contains("Новое блюдо: <b>Борщ</b>", _messenger.Last.Html);
        Assert.Contains("Пропущено: 1", _messenger.Messages[0].Html);
    }

    [Fact]
    public async Task Skipping_new_dish_after_suggestion_keeps_later_known_dish_in_list()
    {
        _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());
        _store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
        _store.SetProductCategory("Свёкла", "Овощи");

        await _engine.OnTextAsync(Chat, "Паэлья с курицей\nБорщ");
        var matchPrompt = _messenger.Last;
        await _engine.OnButtonAsync(Chat, "m:new", matchPrompt.MessageId);
        var ingredientsPrompt = _messenger.Last;

        await _engine.OnButtonAsync(Chat, "skip", ingredientsPrompt.MessageId);

        Assert.Contains("<pre>Свёкла х2</pre>", _messenger.Last.Html);
        await OpenChecklistAsync();
        Assert.Contains("Список:", _messenger.Last.Html);
        Assert.Contains("⏹ Свёкла х2", _messenger.Last.ButtonTexts);
        Assert.Contains("пропущено: 1", _messenger.Messages[0].Html);
    }

    [Fact]
    public async Task Slash_separated_dishes_are_two_dishes()
    {
        _store.SaveDish(null, "Ножки", new[] { new Ingredient("Картошка", 1m) });
        _store.SaveDish(null, "Мясо", new[] { new Ingredient("Гречка", 1m) });

        await _engine.OnTextAsync(Chat, "Ножки/Мясо х2");

        Assert.Contains("Все блюда распознаны: 2.", _messenger.Messages[0].Html);
        await OpenChecklistAsync();
        Assert.Contains("⏹ Картошка х4", _messenger.Last.ButtonTexts);
        Assert.Contains("⏹ Гречка х4", _messenger.Last.ButtonTexts);
    }

    [Fact]
    public async Task Skip_removes_the_dish_and_empty_plan_reports_empty_list()
    {
        await _engine.OnTextAsync(Chat, "привет");
        var prompt = _messenger.Last;
        Assert.Contains("skip", prompt.ButtonData);

        await _engine.OnButtonAsync(Chat, "skip", prompt.MessageId);

        Assert.Contains(prompt.MessageId, _messenger.DeletedMessageIds);
        Assert.Contains("Распознано блюд: 0, пропущено: 1", _messenger.Messages[0].Html);
        Assert.Equal("Список пуст.", _messenger.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
        Assert.Empty(_store.ListDishes(null));
    }

    [Fact]
    public async Task Text_without_dishes_gets_help()
    {
        await _engine.OnTextAsync(Chat, "   ");
        Assert.Contains("Не нашёл блюд", _messenger.Last.Html);
    }

    [Fact]
    public async Task Text_during_a_button_question_asks_to_use_buttons()
    {
        _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());
        await _engine.OnTextAsync(Chat, "Паэлья с курицей");

        await _engine.OnTextAsync(Chat, "что-то ещё");

        Assert.Contains("кнопк", _messenger.Last.Html);
    }

    [Fact]
    public async Task Invalid_ingredient_text_is_not_deleted()
    {
        await _engine.OnTextAsync(Chat, "Драники");

        await _engine.OnTextAsync(Chat, "   ", messageId: 42);

        Assert.DoesNotContain(42, _messenger.DeletedMessageIds);
        Assert.Contains("Не увидел ни одного продукта", _messenger.Last.Html);
    }

    [Fact]
    public async Task Stale_button_is_ignored_politely()
    {
        await _engine.OnButtonAsync(Chat, "c:1");
        Assert.Contains("неактуальна", _messenger.Last.Html);
    }

    [Fact]
    public async Task Session_survives_a_new_engine_instance()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        var restarted = CreateEngine(_llm);

        await restarted.OnTextAsync(Chat, "Картошка 2");
        await restarted.OnButtonAsync(Chat, "c:1");

        await OpenChecklistAsync();
        Assert.Contains("⏹ Картошка х4", _messenger.Last.ButtonTexts);
    }

    [Fact]
    public async Task Checklist_toggle_moves_item_to_bottom_and_unchecking_restores_its_order()
    {
        _store.SaveDish(null, "Капуста", new[] { new Ingredient("Капуста", 1m) });
        _store.SaveDish(null, "Молоко", new[] { new Ingredient("Молоко", 1m) });
        _store.SaveDish(null, "Картошка", new[] { new Ingredient("Картошка", 1m) });
        _store.SetProductCategory("Капуста", "Овощи");
        _store.SetProductCategory("Молоко", "Молочка");
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Капуста\nМолоко\nКартошка");
        await OpenChecklistAsync();

        var initial = CurrentChecklistPage();
        var originalTexts = ProductButtonTexts(initial);
        Assert.Equal(new[] { "⏹ Капуста х2", "⏹ Картошка х2", "⏹ Молоко х2" }, originalTexts);
        var potatoData = ProductButtonData(initial).ElementAt(1);
        _messenger.EditedTextMessageIds.Clear();

        await _engine.OnButtonAsync(Chat, potatoData, initial.MessageId);

        var afterCheck = CurrentChecklistPage();
        Assert.Equal(initial.MessageId, afterCheck.MessageId);
        Assert.Equal(new[] { initial.MessageId }, _messenger.EditedTextMessageIds);
        Assert.Equal(new[] { "⏹ Капуста х2", "⏹ Молоко х2" }, ProductButtonTexts(afterCheck));
        var showData = afterCheck.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        _messenger.EditedTextMessageIds.Clear();
        await _engine.OnButtonAsync(Chat, showData, afterCheck.MessageId);

        afterCheck = CurrentChecklistPage();
        Assert.Equal(initial.MessageId, afterCheck.MessageId);
        Assert.Equal(new[] { initial.MessageId }, _messenger.EditedTextMessageIds);
        Assert.Equal(
            new[] { "⏹ Капуста х2", "⏹ Молоко х2", "✅ Картошка х2" },
            ProductButtonTexts(afterCheck));
        Assert.Contains("⏫ Скрыть отмеченные ⏫", afterCheck.ButtonTexts);

        var restarted = CreateEngine(_llm);
        var checkedData = ProductButtonData(afterCheck).Last();
        await restarted.OnButtonAsync(Chat, checkedData, afterCheck.MessageId);

        Assert.Equal(originalTexts, ProductButtonTexts(CurrentChecklistPage()));
    }
    [Fact]
    public async Task Checklist_paginates_in_one_message_and_keeps_checked_item_on_next_page()
    {
        var ingredients = Enumerable.Range(0, ShoppingChecklist.ItemsPerPage + 1)
            .Select(index => new Ingredient($"Продукт {index:00}", 1m))
            .ToArray();
        _store.SaveDish(null, "Большое блюдо", ingredients);
        foreach (var ingredient in ingredients)
            _store.SetProductCategory(ingredient.Product, "Овощи");

        await _engine.OnTextAsync(Chat, "Большое блюдо");
        await OpenChecklistAsync();
        var firstPage = CurrentChecklistPage();
        Assert.Equal(20, ProductButtonTexts(firstPage).Length);
        Assert.Single(firstPage.ButtonData, data => data.StartsWith("cp:", StringComparison.Ordinal));
        Assert.DoesNotContain(firstPage.ButtonData, data => data.StartsWith("cv:", StringComparison.Ordinal));
        var messageId = firstPage.MessageId;

        var nextData = firstPage.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, nextData, messageId);
        var lastPage = CurrentChecklistPage();
        var showData = lastPage.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, showData, messageId);
        var previousData = CurrentChecklistPage().ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, previousData, messageId);
        firstPage = CurrentChecklistPage();
        var checkedItemData = ProductButtonData(firstPage).First();
        await _engine.OnButtonAsync(Chat, checkedItemData, messageId);

        firstPage = CurrentChecklistPage();
        Assert.Equal(messageId, firstPage.MessageId);
        Assert.Equal(20, ProductButtonTexts(firstPage).Length);
        Assert.DoesNotContain("✅ Продукт 00 х2", ProductButtonTexts(firstPage));
        nextData = firstPage.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, nextData, messageId);

        var secondPage = CurrentChecklistPage();
        Assert.Equal(messageId, secondPage.MessageId);
        Assert.Equal("Продолжение списка: 2/2", secondPage.Html);
        Assert.Equal(new[] { "✅ Продукт 00 х2" }, ProductButtonTexts(secondPage));
        Assert.Single(secondPage.ButtonData, data => data.StartsWith("cp:", StringComparison.Ordinal));
        Assert.EndsWith(":0", secondPage.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal)));
        Assert.Single(CurrentChecklistPages());
    }
    [Fact]
    public async Task Checklist_removes_next_page_when_checked_items_are_hidden()
    {
        var ingredients = Enumerable.Range(0, ShoppingChecklist.ItemsPerPage + 1)
            .Select(index => new Ingredient($"Продукт {index:00}", 1m))
            .ToArray();
        _store.SaveDish(null, "Большое блюдо", ingredients);
        foreach (var ingredient in ingredients)
            _store.SetProductCategory(ingredient.Product, "Овощи");

        await _engine.OnTextAsync(Chat, "Большое блюдо");
        await OpenChecklistAsync();
        var firstPage = CurrentChecklistPage();
        var messageId = firstPage.MessageId;
        var nextData = firstPage.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, nextData, messageId);

        var secondPage = CurrentChecklistPage();
        Assert.Single(ProductButtonTexts(secondPage));
        var lastItemData = ProductButtonData(secondPage).Single();
        await _engine.OnButtonAsync(Chat, lastItemData, messageId);

        var current = CurrentChecklistPage();
        Assert.Equal(messageId, current.MessageId);
        Assert.Equal("Список:", current.Html);
        Assert.Equal(20, ProductButtonTexts(current).Length);
        Assert.DoesNotContain(current.ButtonData, data => data.StartsWith("cp:", StringComparison.Ordinal));
        Assert.Single(CurrentChecklistPages());
    }
    [Fact]
    public async Task Checklist_hides_checked_items_and_persists_visibility_across_restart()
    {
        _store.SaveDish(null, "Картошка", new[] { new Ingredient("Картошка", 1m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Картошка");

        await OpenChecklistAsync();
        var page = _messenger.Last;
        var itemData = ProductButtonData(page).Single();
        await _engine.OnButtonAsync(Chat, itemData, page.MessageId);

        page = CurrentChecklistPage();
        Assert.Empty(ProductButtonTexts(page));
        Assert.Contains("⏬ Показать отмеченные ⏬", page.ButtonTexts);

        await _engine.OnButtonAsync(Chat, itemData, page.MessageId);
        Assert.Contains("уже неактуален", _messenger.Last.Html);

        var restarted = CreateEngine(_llm);
        var showData = page.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        await restarted.OnButtonAsync(Chat, showData, page.MessageId);

        page = CurrentChecklistPage();
        Assert.Equal(new[] { "✅ Картошка х2" }, ProductButtonTexts(page));
        Assert.Contains("⏫ Скрыть отмеченные ⏫", page.ButtonTexts);

        var hideData = page.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        await restarted.OnButtonAsync(Chat, hideData, page.MessageId);

        page = CurrentChecklistPage();
        Assert.Empty(ProductButtonTexts(page));
        Assert.Contains("⏬ Показать отмеченные ⏬", page.ButtonTexts);
    }

    [Fact]
    public async Task Checklist_visibility_edits_the_same_message_and_updates_pagination()
    {
        var ingredients = Enumerable.Range(0, ShoppingChecklist.ItemsPerPage + 1)
            .Select(index => new Ingredient($"Продукт {index:00}", 1m))
            .ToArray();
        _store.SaveDish(null, "Большое блюдо", ingredients);
        foreach (var ingredient in ingredients)
            _store.SetProductCategory(ingredient.Product, "Овощи");

        await _engine.OnTextAsync(Chat, "Большое блюдо");
        await OpenChecklistAsync();
        var page = CurrentChecklistPage();
        var messageId = page.MessageId;
        var nextData = page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, nextData, messageId);
        page = CurrentChecklistPage();
        var showData = page.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, showData, messageId);

        page = CurrentChecklistPage();
        var previousData = page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, previousData, messageId);
        page = CurrentChecklistPage();
        var itemData = ProductButtonData(page).First();
        await _engine.OnButtonAsync(Chat, itemData, messageId);
        page = CurrentChecklistPage();
        Assert.Equal(messageId, page.MessageId);
        Assert.Contains("cp:", page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal)));

        nextData = page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, nextData, messageId);
        page = CurrentChecklistPage();
        Assert.Contains("✅ Продукт 00 х2", ProductButtonTexts(page));
        previousData = page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, previousData, messageId);

        page = CurrentChecklistPage();
        nextData = page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, nextData, messageId);
        page = CurrentChecklistPage();
        var hideData = page.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        var staleItemData = ProductButtonData(page).Single();
        await _engine.OnButtonAsync(Chat, hideData, messageId);
        page = CurrentChecklistPage();
        Assert.Equal(messageId, page.MessageId);
        Assert.Equal("Список:", page.Html);
        Assert.DoesNotContain(page.ButtonData, data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, staleItemData, messageId);
        Assert.Contains("уже неактуален", _messenger.Last.Html);

        var showAgainData = page.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, showAgainData, messageId);
        page = CurrentChecklistPage();
        Assert.Equal(messageId, page.MessageId);
        var showCheckedNext = page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, showCheckedNext, messageId);
        page = CurrentChecklistPage();
        Assert.Equal(messageId, page.MessageId);
        Assert.Contains("✅ Продукт 00 х2", ProductButtonTexts(page));
        Assert.Single(CurrentChecklistPages());
    }
    [Fact]
    public async Task Checklist_edits_single_message_when_items_change_across_page_boundary()
    {
        var ingredients = Enumerable.Range(0, ShoppingChecklist.ItemsPerPage + 1)
            .Select(index => new Ingredient($"Продукт {index:00}", 1m))
            .ToArray();
        _store.SaveDish(null, "Большое блюдо", ingredients);
        foreach (var ingredient in ingredients)
            _store.SetProductCategory(ingredient.Product, "Овощи");

        await _engine.OnTextAsync(Chat, "Большое блюдо");
        await OpenChecklistAsync();
        var page = CurrentChecklistPage();
        var messageId = page.MessageId;
        var nextData = page.ButtonData.Single(data => data.StartsWith("cp:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, nextData, messageId);
        page = CurrentChecklistPage();
        var showData = page.ButtonData.Single(data => data.StartsWith("cv:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, showData, messageId);
        page = CurrentChecklistPage();
        var lastItem = ProductButtonData(page).Single();
        _messenger.EditedTextMessageIds.Clear();
        _messenger.DeletedMessageIds.Clear();

        await _engine.OnButtonAsync(Chat, lastItem, messageId);

        Assert.Equal(new[] { messageId }, _messenger.EditedTextMessageIds);
        Assert.Empty(_messenger.DeletedMessageIds);
        Assert.Equal(messageId, CurrentChecklistPage().MessageId);
        Assert.Single(CurrentChecklistPages());
    }
    [Fact]
    public async Task Checklist_callbacks_from_replaced_lists_are_rejected()
    {
        _store.SaveDish(null, "Картошка", new[] { new Ingredient("Картошка", 1m) });
        _store.SetProductCategory("Картошка", "Овощи");
        await _engine.OnTextAsync(Chat, "Картошка");
        var oldCopyMessage = _messenger.Last;
        var oldOpenData = oldCopyMessage.ButtonData.Single(data => data.StartsWith("co:", StringComparison.Ordinal));
        await OpenChecklistAsync();
        var oldChecklistPage = CurrentChecklistPage();
        var oldData = ProductButtonData(oldChecklistPage).Single();

        await _engine.OnTextAsync(Chat, "Картошка");
        await _engine.OnButtonAsync(Chat, oldData, oldChecklistPage.MessageId);

        Assert.Contains("уже неактуален", _messenger.Last.Html);

        await _engine.OnButtonAsync(Chat, oldOpenData, oldCopyMessage.MessageId);
        Assert.Contains("уже неактуален", _messenger.Last.Html);
    }

    [Fact]
    public async Task Opening_checklist_deletes_all_copy_messages_for_a_long_list()
    {
        var ingredients = Enumerable.Range(0, 250)
            .Select(index => new Ingredient($"Продукт {index:000} с длинным названием", 1m))
            .ToArray();
        _store.SaveDish(null, "Большое блюдо", ingredients);
        foreach (var ingredient in ingredients)
            _store.SetProductCategory(ingredient.Product, "Овощи");

        await _engine.OnTextAsync(Chat, "Большое блюдо");

        var copyMessages = _messenger.Messages
            .Where(message => message.Html.StartsWith("<pre>", StringComparison.Ordinal))
            .ToList();
        Assert.True(copyMessages.Count > 1);
        Assert.All(copyMessages, message => Assert.DoesNotContain("☐", message.Html));
        var openData = Assert.Single(copyMessages[^1].ButtonData);

        await _engine.OnButtonAsync(Chat, openData, copyMessages[^1].MessageId);

        Assert.All(copyMessages, message => Assert.Contains(message.MessageId, _messenger.DeletedMessageIds));
        var checklist = System.Text.Json.JsonSerializer.Deserialize<ShoppingChecklist>(_store.LoadChecklist(Chat)!);
        Assert.NotNull(checklist);
        Assert.Single(checklist.MessageIds);
        Assert.Equal(20, ProductButtonTexts(CurrentChecklistPage()).Length);
        Assert.Contains(CurrentChecklistPage().ButtonData, data => data.StartsWith("cp:", StringComparison.Ordinal));
    }

    private static string[] ProductButtonTexts(Sent message)
        => message.ButtonTexts
            .Where(text => text.StartsWith("⏹ ", StringComparison.Ordinal) ||
                           text.StartsWith("✅ ", StringComparison.Ordinal))
            .ToArray();

    private static string[] ProductButtonData(Sent message)
        => message.ButtonData
            .Where(data => data.StartsWith("ck:", StringComparison.Ordinal))
            .ToArray();

    private Sent CurrentChecklistPage(int pageIndex = 0)
        => CurrentChecklistPages()[pageIndex];

    private async Task<Sent> OpenChecklistAsync()
    {
        var copyMessage = _messenger.Last;
        var callback = copyMessage.ButtonData.Single(data => data.StartsWith("co:", StringComparison.Ordinal));
        await _engine.OnButtonAsync(Chat, callback, copyMessage.MessageId);
        var checklist = System.Text.Json.JsonSerializer.Deserialize<ShoppingChecklist>(_store.LoadChecklist(Chat)!);
        Assert.NotNull(checklist);
        return _messenger.Messages.Single(message => message.MessageId == checklist.MessageIds[0]);
    }

    private List<Sent> CurrentChecklistPages()
    {
        var checklist = System.Text.Json.JsonSerializer.Deserialize<ShoppingChecklist>(_store.LoadChecklist(Chat)!);
        Assert.NotNull(checklist);
        return checklist.MessageIds
            .Select(id => _messenger.Messages.Single(message => message.MessageId == id))
            .ToList();
    }

    [Fact]
    public async Task Editing_a_dish_replaces_ingredients()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");
        SessionStorage.Save(_store, Chat, new Session.Session
        {
            ActiveInteraction = InteractionKind.EditingDish,
            DishEdit = new DishEditState { DishId = id }
        });

        await _engine.OnTextAsync(Chat, "Картошка 3\nЯйцо 1");
        await _engine.OnButtonAsync(Chat, "c:12");

        Assert.Equal(
            new[] { new Ingredient("Картошка", 3m), new Ingredient("Яйцо", 1m) },
            _store.GetDish(id)!.Ingredients);
        Assert.Equal("Яйца", _store.GetProductCategory("Яйцо"));
        Assert.Contains("Сохранено", _messenger.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }
}
