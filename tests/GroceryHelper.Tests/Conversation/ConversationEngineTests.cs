using GroceryHelper.Conversation;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Tests.Support;

namespace GroceryHelper.Tests.Conversation;

public class ConversationEngineTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _messenger = new();
    private readonly FakeLlm _llm = new();
    private readonly ConversationEngine _engine;

    public ConversationEngineTests() => _engine = new ConversationEngine(_store, _messenger, _llm);

    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task Known_dish_goes_straight_to_the_list()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Обед\n1. Драники х2");

        Assert.Contains("Распознано блюд: 1", _messenger.Messages[0].Html);
        Assert.Contains("Картошка х8", _messenger.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Unknown_dish_asks_for_ingredients_then_category_then_builds_list()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        Assert.Contains("Новое блюдо", _messenger.Last.Html);
        Assert.Contains("введите продукты сами", _messenger.Last.Html);

        await _engine.OnTextAsync(Chat, "Картошка 2");
        Assert.Contains("c:1", _messenger.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, "c:1");

        Assert.Contains("Картошка х4", _messenger.Last.Html);
        Assert.Equal("Овощи", _store.GetProductCategory("Картошка"));
        Assert.Equal("Картошка",
            Assert.Single(_store.GetDish(Assert.Single(_store.ListDishes(null)).Id)!.Ingredients).Product);
        Assert.Null(_store.LoadSession(Chat));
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
    }

    [Fact]
    public async Task Known_products_do_not_trigger_category_questions()
    {
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Драники");
        await _engine.OnTextAsync(Chat, "Картошка 2");

        Assert.Contains("Картошка х4", _messenger.Last.Html);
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
        Assert.Contains($"m:{id}", _messenger.Last.ButtonData);
        Assert.Contains("m:new", _messenger.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, $"m:{id}");
        Assert.Contains("Рис (Паэлья с курицей и овощами х3)", _messenger.Last.Html);

        var before = _messenger.Messages.Count;
        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        Assert.All(_messenger.Messages.Skip(before), message => Assert.Null(message.Keyboard));
        Assert.Contains("Рис", _messenger.Last.Html);
    }

    [Fact]
    public async Task Choosing_new_dish_from_suggestions_starts_ingredient_entry()
    {
        var id = _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());

        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        await _engine.OnButtonAsync(Chat, "m:new");

        Assert.Contains("Новое блюдо", _messenger.Last.Html);
        Assert.Single(_store.ListDishes(null));
        Assert.NotEqual(0, id);
    }

    [Fact]
    public async Task Slash_separated_dishes_are_two_dishes()
    {
        _store.SaveDish(null, "Ножки", new[] { new Ingredient("Картошка", 1m) });
        _store.SaveDish(null, "Мясо", new[] { new Ingredient("Гречка", 1m) });

        await _engine.OnTextAsync(Chat, "Ножки/Мясо х2");

        Assert.Contains("Распознано блюд: 2", _messenger.Messages[0].Html);
        Assert.Contains("Картошка х4", _messenger.Last.Html);
        Assert.Contains("Гречка х4", _messenger.Last.Html);
    }

    [Fact]
    public async Task Skip_removes_the_dish_and_empty_plan_reports_empty_list()
    {
        await _engine.OnTextAsync(Chat, "привет");
        Assert.Contains("skip", _messenger.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, "skip");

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
    public async Task Stale_button_is_ignored_politely()
    {
        await _engine.OnButtonAsync(Chat, "c:1");
        Assert.Contains("неактуальна", _messenger.Last.Html);
    }

    [Fact]
    public async Task Session_survives_a_new_engine_instance()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        var restarted = new ConversationEngine(_store, _messenger, _llm);

        await restarted.OnTextAsync(Chat, "Картошка 2");
        await restarted.OnButtonAsync(Chat, "c:1");

        Assert.Contains("Картошка х4", _messenger.Last.Html);
    }

    [Fact]
    public async Task Editing_a_dish_replaces_ingredients()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");
        SessionStorage.Save(_store, Chat, new Session { Phase = Phase.EditingDish, EditDishId = id });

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
