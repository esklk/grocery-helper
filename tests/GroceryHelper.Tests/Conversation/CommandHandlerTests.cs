using GroceryHelper.Conversation;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Tests.Support;

namespace GroceryHelper.Tests.Conversation;

public class CommandHandlerTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _messenger = new();
    private readonly BotController _bot;

    public CommandHandlerTests()
    {
        var engine = new ConversationEngine(_store, _messenger, new FakeLlm());
        var commands = new CommandHandler(_store, _messenger, new BackupRunner(_store, _messenger));
        _bot = new BotController(engine, commands);
    }

    public void Dispose() => _store.Dispose();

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
        _store.SetProductCategory("Картошка", "Овощи");

        await _bot.OnTextAsync(Chat, "/dishes дран");
        Assert.Contains($"d:{id}", _messenger.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        Assert.Contains("Картошка 2", _messenger.Last.Html);
        Assert.Contains($"de:{id}", _messenger.Last.ButtonData);
        Assert.Contains($"dd:{id}", _messenger.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"de:{id}");
        await _bot.OnTextAsync(Chat, "Картошка 3");
        Assert.Equal(3m, _store.GetDish(id)!.Ingredients[0].Quantity);
        Assert.Contains("Сохранено", _messenger.Last.Html);

        await _bot.OnButtonAsync(Chat, $"dd:{id}");
        Assert.Contains($"dx:{id}", _messenger.Last.ButtonData);
        Assert.NotNull(_store.GetDish(id));

        await _bot.OnButtonAsync(Chat, $"dx:{id}");
        Assert.Null(_store.GetDish(id));
    }

    [Fact]
    public async Task Dishes_with_no_matches_says_so()
    {
        await _bot.OnTextAsync(Chat, "/dishes нету");
        Assert.Contains("не найдено", _messenger.Last.Html);
    }

    [Fact]
    public async Task Viewing_a_deleted_dish_is_handled()
    {
        await _bot.OnButtonAsync(Chat, "d:999");
        Assert.Contains("не найдено", _messenger.Last.Html);
    }

    [Fact]
    public async Task Products_command_lets_user_change_category()
    {
        _store.SetProductCategory("Картошка", "Овощи");
        var product = _store.ListProducts(null).Single();

        await _bot.OnTextAsync(Chat, "/products");
        Assert.Contains($"p:{product.Id}", _messenger.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"p:{product.Id}");
        var categoryPrompt = _messenger.Last;
        Assert.Contains("c:0", categoryPrompt.ButtonData);

        await _bot.OnButtonAsync(Chat, "c:9");

        Assert.Equal("Заморозка", _store.GetProductCategory("Картошка"));
        Assert.Null(_store.LoadSession(Chat));
        Assert.Equal(new[] { categoryPrompt.MessageId }, _messenger.DeletedMessageIds);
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

        Assert.Contains(_messenger.Last.ButtonTexts, text => text.Contains("Картошка", StringComparison.Ordinal));
    }
}
