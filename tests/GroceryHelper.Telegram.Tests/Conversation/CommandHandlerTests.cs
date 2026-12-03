using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Admin.Services;
using GroceryHelper.Telegram.Backup;
using GroceryHelper.Telegram.Bot;
using GroceryHelper.Telegram.Session;
using GroceryHelper.Telegram.Session.States;
using GroceryHelper.Telegram.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace GroceryHelper.Telegram.Tests.Conversation;

public class CommandHandlerTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _messenger = new();
    private readonly FakeLlm _llm = new();
    private readonly BotController _bot;

    public CommandHandlerTests()
    {
        var engine = CreateEngine();
        var commands = CreateCommandHandler();
        _bot = new BotController(engine, CreateCommandRouter(commands));
    }

    public void Dispose() => _store.Dispose();

    private CommandHandler CreateCommandHandler()
    {
        return new CommandHandler(_store, _store, _messenger, new BackupRunner(_store, _messenger));
    }

    private CommandRouter CreateCommandRouter(CommandHandler handler)
        => new(
            handler,
            new CategoryOrderFlow(_store, _store, _messenger),
            new DishAdminFlow(
                _store,
                _store,
                _messenger,
                AdminListPresenters.CreateDishes(_store, _store, _messenger)),
            new ProductAdminFlow(
                _store,
                _store,
                _store,
                _messenger,
                AdminListPresenters.CreateProducts(_store, _store, _messenger)));

    private ConversationEngine CreateEngine()
        => new(_store, _store, _store, _store, _store, _store, _messenger, _llm);

    [Fact]
    public void Bot_controller_can_be_resolved_from_dependency_injection()
    {
        var engine = CreateEngine();
        var commands = CreateCommandHandler();
        using var services = new ServiceCollection()
            .AddSingleton(engine)
            .AddSingleton(commands)
            .AddSingleton(new CategoryOrderFlow(_store, _store, _messenger))
            .AddSingleton(new DishAdminFlow(
                _store,
                _store,
                _messenger,
                AdminListPresenters.CreateDishes(_store, _store, _messenger)))
            .AddSingleton(new ProductAdminFlow(
                _store,
                _store,
                _store,
                _messenger,
                AdminListPresenters.CreateProducts(_store, _store, _messenger)))
            .AddSingleton<CommandRouter>()
            .AddSingleton<BotController>()
            .BuildServiceProvider();

        Assert.NotNull(services.GetRequiredService<BotController>());
    }

    [Fact]
    public async Task Help_lists_commands()
    {
        await _bot.OnTextAsync(Chat, "/start");
        Assert.Contains("/dishes", _messenger.Last.Html);
        Assert.Contains("/categories", _messenger.Last.Html);
    }

    [Fact]
    public async Task Unknown_command_is_reported()
    {
        await _bot.OnTextAsync(Chat, "/wat");
        Assert.Contains("Неизвестная команда", _messenger.Last.Html);
    }

    [Fact]
    public async Task Command_with_bot_suffix_is_recognized()
    {
        await _bot.OnTextAsync(Chat, "/portions@my_bot 3");
        Assert.Equal(3, _store.GetPortions());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("abc")]
    public async Task Portions_out_of_range_are_rejected(string argument)
    {
        await _bot.OnTextAsync(Chat, "/portions " + argument);
        Assert.Equal(2, _store.GetPortions());
        Assert.Contains("от 1 до 10", _messenger.Last.Html);
    }

    [Fact]
    public async Task Portions_without_argument_shows_current_value()
    {
        await _bot.OnTextAsync(Chat, "/portions");
        Assert.Contains("2", _messenger.Last.Html);
    }

    [Fact]
    public async Task Cancel_clears_a_pending_session()
    {
        await _bot.OnTextAsync(Chat, "привет");
        Assert.NotNull(_store.LoadSession(Chat));

        await _bot.OnTextAsync(Chat, "/cancel");

        Assert.Null(_store.LoadSession(Chat));
        Assert.Contains("Отменено", _messenger.Last.Html);
    }

    [Fact]
    public void Session_storage_clears_obsolete_session_json()
    {
        _store.SaveSession(Chat, """{"Phase":3,"Lines":[]}""");

        var session = SessionStorage.Load(_store, Chat);

        Assert.Equal(InteractionKind.None, session.ActiveInteraction);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Categories_command_lists_order_and_up_button_moves_category()
    {
        await _bot.OnTextAsync(Chat, "/categories");
        var categoriesMessage = _messenger.Last;
        Assert.DoesNotContain("Фрукты", _messenger.Last.Html);
        Assert.Contains("✅ Фрукты", _messenger.Last.ButtonTexts);
        Assert.Contains("⬆ Овощи", _messenger.Last.ButtonTexts);
        Assert.Contains("cu:0", _messenger.Last.ButtonData);
        Assert.Contains("cu:1", _messenger.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, "cu:1", messageId: categoriesMessage.MessageId);

        Assert.Equal("Овощи", _store.GetCategoryOrder()[0]);
        Assert.Equal("Фрукты", _store.GetCategoryOrder()[1]);
        Assert.Single(_messenger.Messages);
        Assert.Equal(new[] { categoriesMessage.MessageId }, _messenger.EditedTextMessageIds);
        Assert.Equal(categoriesMessage.MessageId, _messenger.Last.MessageId);
        Assert.DoesNotContain("Овощи", _messenger.Last.Html);
        Assert.Contains("✅ Овощи", _messenger.Last.ButtonTexts);
    }

    [Fact]
    public async Task Dishes_list_view_edit_and_delete_flow()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.AddSynonym(id, "Дранки");
        _store.SetProductCategory("Картошка", "Овощи");

        await _bot.OnTextAsync(Chat, "/dishes дран");
        var dishList = _messenger.Last;
        Assert.Contains($"d:{id}", _messenger.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"d:{id}", messageId: dishList.MessageId);
        Assert.Contains(dishList.MessageId, _messenger.DeletedMessageIds);
        var dishDetails = _messenger.Last;
        Assert.Contains("Картошка 2", _messenger.Last.Html);
        Assert.Contains("Алиасы: Дранки.", _messenger.Last.Html);
        Assert.Contains($"de:{id}", _messenger.Last.ButtonData);
        Assert.Contains($"rn:{id}", _messenger.Last.ButtonData);
        Assert.Contains($"dd:{id}", _messenger.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"de:{id}", messageId: dishDetails.MessageId);
        Assert.Contains(dishDetails.MessageId, _messenger.DeletedMessageIds);
        await _bot.OnTextAsync(Chat, "Картошка 3");
        Assert.Equal(3m, _store.GetDish(id)!.Ingredients[0].Quantity);
        Assert.Contains("Сохранено", _messenger.Last.Html);

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        var updatedDetails = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"dd:{id}", messageId: updatedDetails.MessageId);
        Assert.Contains(updatedDetails.MessageId, _messenger.DeletedMessageIds);
        Assert.Contains($"dx:{id}", _messenger.Last.ButtonData);
        Assert.NotNull(_store.GetDish(id));

        var deletePrompt = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"dx:{id}", messageId: deletePrompt.MessageId);
        Assert.Contains(deletePrompt.MessageId, _messenger.DeletedMessageIds);
        Assert.Null(_store.GetDish(id));
    }

    [Fact]
    public async Task Dish_edit_uses_its_category_flow_and_completes_after_category_selection()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _bot.OnTextAsync(Chat, "/dishes");
        var list = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"d:{id}", messageId: list.MessageId);
        var details = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"de:{id}", messageId: details.MessageId);
        var editPrompt = _messenger.Last;

        await _bot.OnTextAsync(Chat, "Картошка 3\nЯйцо 1", messageId: 99);

        Assert.Equal(
            new[] { new Ingredient("Картошка", 3m), new Ingredient("Яйцо", 1m) },
            _store.GetDish(id)!.Ingredients);
        Assert.Contains(99, _messenger.DeletedMessageIds);
        Assert.Equal(InteractionKind.AwaitingCategory, SessionStorage.Load(_store, Chat).ActiveInteraction);
        Assert.Contains("В какой категории продукт", _messenger.Last.Html);

        var categoryPrompt = _messenger.Last;
        var restartedEngine = CreateEngine();
        var restarted = new BotController(
            restartedEngine,
            CreateCommandRouter(CreateCommandHandler()));
        await restarted.OnButtonAsync(Chat, "c:12", messageId: categoryPrompt.MessageId);

        Assert.Equal("Яйца", _store.GetProductCategory("Яйцо"));
        Assert.Contains(categoryPrompt.MessageId, _messenger.DeletedMessageIds);
        Assert.Contains("Сохранено", _messenger.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
        Assert.DoesNotContain(editPrompt.MessageId, _messenger.DeletedMessageIds);
    }

    [Fact]
    public async Task Dish_edit_applies_valid_batch_category_suggestions()
    {
        _llm.BatchCategories = new[]
        {
            new ProductCategoryAssignment("Яйцо", "Яйца")
        };
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        await _bot.OnButtonAsync(Chat, $"de:{id}");
        await _bot.OnTextAsync(Chat, "Яйцо 1");

        Assert.Equal("Яйца", _store.GetProductCategory("Яйцо"));
        Assert.Equal(1, _llm.BatchCategoryCalls);
        Assert.Contains("автоматически распределены", _messenger.Messages[^2].Html);
        Assert.Contains("Сохранено", _messenger.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Rename_from_alias_promotes_it_and_keeps_old_names_and_ingredients()
    {
        var id = _store.SaveDish(null, "Борщ", new[] { new Ingredient("Свёкла", 1m) });
        _store.AddSynonym(id, "Красный суп");
        _store.AddSynonym(id, "Свекольник");

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        var details = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"rn:{id}", messageId: details.MessageId);
        Assert.Contains(details.MessageId, _messenger.DeletedMessageIds);
        var prompt = _messenger.Last;

        Assert.Contains("Красный суп", prompt.ButtonTexts);
        Assert.Contains("Свекольник", prompt.ButtonTexts);
        Assert.Contains(
            "Выберите алиас, чтобы сделать его основным, введите новое название или отмените действие (/cancel).",
            prompt.Html);
        Assert.DoesNotContain(prompt.ButtonData, data => data.StartsWith("rnew:", StringComparison.Ordinal));
        var aliasButton = prompt.ButtonData.First(data => data.StartsWith($"ra:{id}:", StringComparison.Ordinal));
        await _bot.OnButtonAsync(Chat, aliasButton, messageId: prompt.MessageId);

        var renamed = _store.GetDish(id)!;
        Assert.Equal("Красный суп", renamed.Name);
        Assert.Equal(new[] { new Ingredient("Свёкла", 1m) }, renamed.Ingredients);
        Assert.Equal(
            new[] { new DishAlias("борщ", "Борщ"), new DishAlias("свекольник", "Свекольник") },
            _store.GetDishAliases(id));
        Assert.Contains(prompt.MessageId, _messenger.DeletedMessageIds);
        Assert.Null(_messenger.Last.Keyboard);
        Assert.NotEqual(prompt.MessageId, _messenger.Last.MessageId);
        Assert.Contains("Блюдо переименовано.", _messenger.Last.Html);
        Assert.Contains("Красный суп", _messenger.Last.Html);
        Assert.Contains("Алиасы: Борщ, Свекольник.", _messenger.Last.Html);
    }

    [Fact]
    public async Task Rename_allows_new_name_when_dish_has_no_aliases()
    {
        var id = _store.SaveDish(null, "Каша", Array.Empty<Ingredient>());

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        var details = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"rn:{id}", messageId: details.MessageId);
        var prompt = _messenger.Last;
        Assert.Contains("Введите новое название или отмените действие (/cancel).", prompt.Html);
        Assert.DoesNotContain(prompt.ButtonData, data => data.StartsWith($"ra:{id}:", StringComparison.Ordinal));
        Assert.Null(prompt.Keyboard);

        await _bot.OnTextAsync(Chat, "Пшённая каша");

        Assert.Equal("Пшённая каша", _store.GetDish(id)!.Name);
        Assert.Contains(prompt.MessageId, _messenger.DeletedMessageIds);
        Assert.Contains("Блюдо переименовано.", _messenger.Last.Html);
        Assert.Null(_messenger.Last.Keyboard);
    }

    [Fact]
    public async Task Rename_with_new_name_rejects_conflict_then_succeeds()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.AddSynonym(id, "Картофельные оладьи");
        _store.SaveDish(null, "Борщ", Array.Empty<Ingredient>());

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        var details = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"rn:{id}", messageId: details.MessageId);
        var choices = _messenger.Last;
        Assert.Contains(
            "Выберите алиас, чтобы сделать его основным, введите новое название или отмените действие (/cancel).",
            choices.Html);

        await _bot.OnTextAsync(Chat, "   ");
        Assert.Contains("не может быть пустым", _messenger.Last.Html);

        await _bot.OnTextAsync(Chat, "Борщ");
        Assert.Contains("уже используется другим блюдом", _messenger.Last.Html);
        Assert.Equal("Драники", _store.GetDish(id)!.Name);

        await _bot.OnTextAsync(Chat, "Домашние драники");

        var renamed = _store.GetDish(id)!;
        Assert.Equal("Домашние драники", renamed.Name);
        Assert.Equal(new[] { new Ingredient("Картошка", 2m) }, renamed.Ingredients);
        Assert.Contains(
            new DishAlias("драники", "Драники"),
            _store.GetDishAliases(id));
        Assert.Contains(
            new DishAlias("картофельные оладьи", "Картофельные оладьи"),
            _store.GetDishAliases(id));
        Assert.Contains(choices.MessageId, _messenger.DeletedMessageIds);
        var confirmation = _messenger.Last;
        Assert.Contains("Домашние драники", confirmation.Html);
        Assert.Null(confirmation.Keyboard);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Rename_aliases_are_paginated_and_can_be_selected_after_restart()
    {
        var id = _store.SaveDish(null, "Суп", Array.Empty<Ingredient>());
        for (var index = 0; index < 16; index++)
            _store.AddSynonym(id, $"Вариант {index:00}");

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        await _bot.OnButtonAsync(Chat, $"rn:{id}");
        var prompt = _messenger.Last;
        var nextPage = prompt.ButtonData.Single(data => data.StartsWith($"rp:{id}:", StringComparison.Ordinal));

        await _bot.OnButtonAsync(Chat, nextPage, messageId: prompt.MessageId);

        Assert.Equal(prompt.MessageId, _messenger.Last.MessageId);
        Assert.Contains("Вариант 15", _messenger.Last.ButtonTexts);
        var aliasButton = _messenger.Last.ButtonData.Single(data =>
            data.StartsWith($"ra:{id}:", StringComparison.Ordinal));
        var restartedCommands = CreateCommandHandler();
        var restartedEngine = new ConversationEngine(
            _store, _store, _store, _store, _store, _store, _messenger, new FakeLlm());
        var restarted = new BotController(
            restartedEngine,
            CreateCommandRouter(restartedCommands));

        await restarted.OnButtonAsync(Chat, aliasButton, messageId: prompt.MessageId);

        Assert.Equal("Вариант 15", _store.GetDish(id)!.Name);
        Assert.Contains(prompt.MessageId, _messenger.DeletedMessageIds);
        Assert.NotEqual(prompt.MessageId, _messenger.Last.MessageId);
    }

    [Fact]
    public async Task Rename_cancel_leaves_dish_unchanged_and_old_alias_buttons_are_stale()
    {
        var id = _store.SaveDish(null, "Борщ", Array.Empty<Ingredient>());
        _store.AddSynonym(id, "Красный суп");

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        var details = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"rn:{id}", messageId: details.MessageId);
        var prompt = _messenger.Last;
        var oldAliasButton = prompt.ButtonData.Single(data => data.StartsWith($"ra:{id}:", StringComparison.Ordinal));

        await _bot.OnTextAsync(Chat, "/cancel");
        await _bot.OnButtonAsync(Chat, oldAliasButton, messageId: prompt.MessageId);

        Assert.Equal("Борщ", _store.GetDish(id)!.Name);
        Assert.Contains("неактуальна", _messenger.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Dishes_with_no_matches_says_so()
    {
        await _bot.OnTextAsync(Chat, "/dishes нету");
        Assert.Contains("не найдено", _messenger.Last.Html);
    }

    [Fact]
    public async Task Products_with_no_matches_says_so()
    {
        await _bot.OnTextAsync(Chat, "/products нету");
        Assert.Contains("Продуктов не найдено.", _messenger.Last.Html);
    }

    [Fact]
    public async Task Viewing_a_deleted_dish_is_handled()
    {
        await _bot.OnButtonAsync(Chat, "d:999");
        Assert.Contains("не найдено", _messenger.Last.Html);
    }

    [Fact]
    public async Task Dishes_list_reaches_results_beyond_30()
    {
        var ids = Enumerable.Range(1, 31)
            .Select(index => _store.SaveDish(null, $"Блюдо {index:00}", Array.Empty<Ingredient>()))
            .ToList();

        await _bot.OnTextAsync(Chat, "/dishes Блюдо");
        var firstPage = _messenger.Last;
        Assert.Contains(" (1/2)", firstPage.Html);

        var nextPage = firstPage.ButtonData.Single(data => data.StartsWith("dp:", StringComparison.Ordinal));
        await _bot.OnButtonAsync(Chat, nextPage, messageId: firstPage.MessageId);

        var lastPage = _messenger.Last;
        Assert.Contains(" (2/2)", lastPage.Html);
        Assert.Equal(11, lastPage.ButtonData.Count(data => data.StartsWith("d:", StringComparison.Ordinal)));
        Assert.Contains($"d:{ids[30]}", lastPage.ButtonData);
    }

    [Fact]
    public async Task Products_list_reaches_results_beyond_30()
    {
        var ids = Enumerable.Range(1, 31)
            .Select(index =>
            {
                var productName = $"Продукт {index:00}";
                _store.SetProductCategory(productName, "Овощи");
                return _store.ListProducts(productName).Single().Id;
            })
            .ToList();

        await _bot.OnTextAsync(Chat, "/products Продукт");
        var firstPage = _messenger.Last;
        Assert.Contains(" (1/2)", firstPage.Html);

        var nextPage = firstPage.ButtonData.Single(data => data.StartsWith("pp:", StringComparison.Ordinal));
        await _bot.OnButtonAsync(Chat, nextPage, messageId: firstPage.MessageId);

        var lastPage = _messenger.Last;
        Assert.Contains(" (2/2)", lastPage.Html);
        Assert.Equal(11, lastPage.ButtonData.Count(data => data.StartsWith("p:", StringComparison.Ordinal)));
        Assert.Contains($"p:{ids[30]}", lastPage.ButtonData);
    }

    [Fact]
    public async Task Stale_dish_list_page_callback_is_rejected_after_a_new_list_is_opened()
    {
        for (var index = 1; index <= 21; index++)
            _store.SaveDish(null, $"Старое {index:00}", Array.Empty<Ingredient>());
        await _bot.OnTextAsync(Chat, "/dishes Старое");
        var oldList = _messenger.Last;
        var oldNext = oldList.ButtonData.Single(data => data.StartsWith("dp:", StringComparison.Ordinal));

        await _bot.OnTextAsync(Chat, "/dishes");
        await _bot.OnButtonAsync(Chat, oldNext, messageId: oldList.MessageId);

        Assert.Contains("неактуальна", _messenger.Last.Html);
    }

    [Fact]
    public async Task Stale_product_list_page_callback_is_rejected_after_a_new_list_is_opened()
    {
        for (var index = 1; index <= 21; index++)
            _store.SetProductCategory($"Старый {index:00}", "Овощи");
        await _bot.OnTextAsync(Chat, "/products Старый");
        var oldList = _messenger.Last;
        var oldNext = oldList.ButtonData.Single(data => data.StartsWith("pp:", StringComparison.Ordinal));

        await _bot.OnTextAsync(Chat, "/products");
        await _bot.OnButtonAsync(Chat, oldNext, messageId: oldList.MessageId);

        Assert.Contains("неактуальна", _messenger.Last.Html);
    }

    [Fact]
    public async Task Dish_list_page_navigation_survives_handler_restart()
    {
        var ids = Enumerable.Range(1, 21)
            .Select(index => _store.SaveDish(null, $"Блюдо {index:00}", Array.Empty<Ingredient>()))
            .ToList();
        await _bot.OnTextAsync(Chat, "/dishes");
        var firstPage = _messenger.Last;
        var nextPage = firstPage.ButtonData.Single(data => data.StartsWith("dp:", StringComparison.Ordinal));
        var restartedCommands = CreateCommandHandler();
        var restartedEngine = new ConversationEngine(
            _store, _store, _store, _store, _store, _store, _messenger, new FakeLlm());
        var restarted = new BotController(
            restartedEngine,
            CreateCommandRouter(restartedCommands));

        await restarted.OnButtonAsync(Chat, nextPage, messageId: firstPage.MessageId);

        Assert.Contains(" (2/2)", _messenger.Last.Html);
        Assert.Contains($"d:{ids[20]}", _messenger.Last.ButtonData);
    }

    [Theory]
    [InlineData("/dishes")]
    [InlineData("/products")]
    public async Task Starting_admin_list_during_planning_preserves_plan_data(string command)
    {
        _store.SaveDish(null, "Драники", Array.Empty<Ingredient>());
        _store.SetProductCategory("Картошка", "Овощи");
        var active = new Session.Session
        {
            ActiveInteraction = InteractionKind.ConfirmingMatch,
            Planning = new PlanningState
            {
                Lines = new List<PlannedLine> { new() { Name = "Паэлья", Meals = 3 } },
                Candidates = new List<long> { 42 },
                Cursor = 1
            }
        };
        SessionStorage.Save(_store, Chat, active);
        await _bot.OnTextAsync(Chat, command);

        var after = SessionStorage.Load(_store, Chat);
        Assert.Equal(active.ActiveInteraction, after.ActiveInteraction);
        Assert.Equal(active.Planning!.Cursor, after.Planning!.Cursor);
        Assert.Equal(active.Planning.Candidates, after.Planning.Candidates);
        Assert.Equal(active.Planning.Lines.Select(line => (line.Name, line.Meals)), after.Planning.Lines.Select(line => (line.Name, line.Meals)));
        Assert.Contains("Сначала завершите текущее действие", _messenger.Last.Html);
    }

    [Theory]
    [InlineData("/dishes")]
    [InlineData("/products")]
    public async Task Starting_admin_list_during_dish_edit_preserves_edit_data(string command)
    {
        var dishId = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");
        var active = new Session.Session
        {
            ActiveInteraction = InteractionKind.EditingDish,
            DishEdit = new DishEditState { DishId = dishId }
        };
        SessionStorage.Save(_store, Chat, active);
        await _bot.OnTextAsync(Chat, command);

        var after = SessionStorage.Load(_store, Chat);
        Assert.Equal(active.ActiveInteraction, after.ActiveInteraction);
        Assert.Equal(active.DishEdit!.DishId, after.DishEdit!.DishId);
        Assert.Contains("Сначала завершите текущее действие", _messenger.Last.Html);
    }

    [Fact]
    public async Task Products_command_shows_details_and_lets_user_change_category()
    {
        _store.SetProductCategory("Картошка", "Овощи");
        var product = _store.ListProducts(null).Single();

        await _bot.OnTextAsync(Chat, "/products");
        var productList = _messenger.Last;
        Assert.Contains($"p:{product.Id}", productList.ButtonData);

        await _bot.OnButtonAsync(Chat, $"p:{product.Id}", messageId: productList.MessageId);
        Assert.Contains(productList.MessageId, _messenger.DeletedMessageIds);
        var details = _messenger.Last;
        Assert.Contains($"pc:{product.Id}", details.ButtonData);
        Assert.Contains($"pn:{product.Id}", details.ButtonData);
        Assert.Contains($"pd:{product.Id}", details.ButtonData);

        await _bot.OnButtonAsync(Chat, $"pc:{product.Id}", messageId: details.MessageId);
        var categoryPrompt = _messenger.Last;
        Assert.Contains("c:0", categoryPrompt.ButtonData);

        await _bot.OnButtonAsync(Chat, "c:9");

        Assert.Equal("Заморозка", _store.GetProductCategory("Картошка"));
        Assert.Null(_store.LoadSession(Chat));
        Assert.Contains(categoryPrompt.MessageId, _messenger.DeletedMessageIds);
    }

    [Fact]
    public async Task Product_details_show_used_dishes_and_support_rename_and_delete()
    {
        var dishId = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");
        var product = _store.ListProducts(null).Single();

        await _bot.OnButtonAsync(Chat, $"p:{product.Id}");
        var details = _messenger.Last;
        Assert.Contains("Категория: Овощи", details.Html);
        Assert.Contains("• Драники", details.Html);

        await _bot.OnButtonAsync(Chat, $"pn:{product.Id}", messageId: details.MessageId);
        var renamePrompt = _messenger.Last;
        await _bot.OnTextAsync(Chat, " \t ");
        Assert.Contains("Название не может быть пустым", _messenger.Last.Html);
        Assert.Equal("Картошка", _store.GetProduct(product.Id)!.Name);

        await _bot.OnTextAsync(Chat, "Картофель");

        Assert.Equal("Картофель", _store.GetProduct(product.Id)!.Name);
        Assert.Equal("Картофель", _store.GetDish(dishId)!.Ingredients.Single().Product);
        Assert.Contains(renamePrompt.MessageId, _messenger.DeletedMessageIds);
        Assert.Contains("Продукт переименован", _messenger.Last.Html);

        await _bot.OnButtonAsync(Chat, $"p:{product.Id}");
        var renamedDetails = _messenger.Last;
        await _bot.OnButtonAsync(Chat, $"pd:{product.Id}", messageId: renamedDetails.MessageId);
        var deletePrompt = _messenger.Last;
        Assert.Contains($"px:{product.Id}", deletePrompt.ButtonData);
        await _bot.OnButtonAsync(Chat, $"px:{product.Id}", messageId: deletePrompt.MessageId);

        Assert.Null(_store.GetProduct(product.Id));
        Assert.Equal("Картофель", _store.GetDish(dishId)!.Ingredients.Single().Product);
    }

    [Fact]
    public async Task Backup_command_sends_a_file_that_exists_at_send_time_and_is_removed_after()
    {
        _store.SaveDish(null, "Борщ", Array.Empty<Ingredient>());

        await _bot.OnTextAsync(Chat, "/backup");

        var file = Assert.Single(_messenger.Files);
        Assert.True(file.ExistedAtSend);
        Assert.False(File.Exists(file.Path));
    }

    [Fact]
    public async Task Plain_text_goes_to_the_conversation_engine()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });

        await _bot.OnTextAsync(Chat, "Драники");

        Assert.Contains("<pre>Картошка х4</pre>", _messenger.Last.Html);
        Assert.Contains("Открыть список с отметками", _messenger.Last.ButtonTexts);
    }
}
