> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 10: Команды и управление базой

**Files:**
- Create: `src/GroceryHelper/Conversation/BackupRunner.cs`, `src/GroceryHelper/Conversation/CommandHandler.cs`, `src/GroceryHelper/Conversation/BotController.cs`
- Test: `tests/GroceryHelper.Tests/Conversation/CommandHandlerTests.cs`

**Interfaces:**
- Consumes: `IGroceryStore`, `IMessenger`, `SessionStorage`, `ConversationEngine`, `IngredientTextParser`.
- Produces:
  - `BackupRunner(IGroceryStore store, IMessenger messenger)` с `Task SendBackupAsync(long chatId, CancellationToken ct = default)`.
  - `CommandHandler(IGroceryStore store, IMessenger messenger, BackupRunner backup)` с `Task<bool> TryHandleAsync(long chatId,string text,CancellationToken ct = default)` (true, если текст — команда `/…`) и `Task<bool> TryHandleButtonAsync(long chatId,string data,CancellationToken ct = default)` (true, если кнопка с префиксом `d`, `de`, `dd`, `dx`, `cu`, `p`).
  - `BotController(ConversationEngine engine, CommandHandler commands)` с `OnTextAsync(long,string,CancellationToken = default)` и `OnButtonAsync(long,string,CancellationToken = default)`.
  - Команды: `/start`, `/help`, `/cancel`, `/portions [N]` (1–10), `/categories`, `/dishes [поиск]`, `/products [поиск]`, `/backup`. Кнопки: `d:{id}` показать, `de:{id}` править, `dd:{id}` спросить об удалении, `dx:{id}` удалить, `cu:{i}` поднять категорию, `p:{id}` сменить категорию продукта (дальше работает `c:{i}` из Task 9).

- [ ] **Step 1: Создать `BackupRunner.cs`**

```csharp
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class BackupRunner
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _msg;

    public BackupRunner(IGroceryStore store, IMessenger messenger)
    {
        _store = store;
        _msg = messenger;
    }

    public async Task SendBackupAsync(long chatId, CancellationToken ct = default)
    {
        var path = Path.Combine(Path.GetTempPath(), $"grocery-{DateTime.UtcNow:yyyyMMdd-HHmm}.db");
        try
        {
            _store.BackupTo(path);
            await _msg.SendFileAsync(chatId, path, "Резервная копия базы", ct);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
```

- [ ] **Step 2: Написать падающие тесты `CommandHandlerTests.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Tests.Support;

namespace GroceryHelper.Tests.Conversation;

public class CommandHandlerTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _msg = new();
    private readonly BotController _bot;

    public CommandHandlerTests()
    {
        var engine = new ConversationEngine(_store, _msg, new FakeLlm());
        var commands = new CommandHandler(_store, _msg, new BackupRunner(_store, _msg));
        _bot = new BotController(engine, commands);
    }

    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task Help_lists_commands()
    {
        await _bot.OnTextAsync(Chat, "/start");
        Assert.Contains("/dishes", _msg.Last.Html);
        Assert.Contains("/categories", _msg.Last.Html);
    }

    [Fact]
    public async Task Unknown_command_is_reported()
    {
        await _bot.OnTextAsync(Chat, "/wat");
        Assert.Contains("Неизвестная команда", _msg.Last.Html);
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
    public async Task Portions_out_of_range_are_rejected(string arg)
    {
        await _bot.OnTextAsync(Chat, "/portions " + arg);
        Assert.Equal(2, _store.GetPortions());
        Assert.Contains("от 1 до 10", _msg.Last.Html);
    }

    [Fact]
    public async Task Portions_without_argument_shows_current_value()
    {
        await _bot.OnTextAsync(Chat, "/portions");
        Assert.Contains("2", _msg.Last.Html);
    }

    [Fact]
    public async Task Cancel_clears_a_pending_session()
    {
        await _bot.OnTextAsync(Chat, "привет");
        Assert.NotNull(_store.LoadSession(Chat));

        await _bot.OnTextAsync(Chat, "/cancel");

        Assert.Null(_store.LoadSession(Chat));
        Assert.Contains("Отменено", _msg.Last.Html);
    }

    [Fact]
    public async Task Categories_command_lists_order_and_up_button_moves_category()
    {
        await _bot.OnTextAsync(Chat, "/categories");
        Assert.Contains("1. Фрукты", _msg.Last.Html);
        Assert.Contains("cu:1", _msg.Last.ButtonData);
        Assert.DoesNotContain("cu:0", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, "cu:1");

        Assert.Equal("Овощи", _store.GetCategoryOrder()[0]);
        Assert.Equal("Фрукты", _store.GetCategoryOrder()[1]);
        Assert.Contains("1. Овощи", _msg.Last.Html);
    }

    [Fact]
    public async Task Dishes_list_view_edit_and_delete_flow()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _bot.OnTextAsync(Chat, "/dishes дран");
        Assert.Contains($"d:{id}", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"d:{id}");
        Assert.Contains("Картошка 2", _msg.Last.Html);
        Assert.Contains($"de:{id}", _msg.Last.ButtonData);
        Assert.Contains($"dd:{id}", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"de:{id}");
        await _bot.OnTextAsync(Chat, "Картошка 3");
        Assert.Equal(3m, _store.GetDish(id)!.Ingredients[0].Quantity);
        Assert.Contains("Сохранено", _msg.Last.Html);

        await _bot.OnButtonAsync(Chat, $"dd:{id}");
        Assert.Contains($"dx:{id}", _msg.Last.ButtonData);
        Assert.NotNull(_store.GetDish(id));

        await _bot.OnButtonAsync(Chat, $"dx:{id}");
        Assert.Null(_store.GetDish(id));
    }

    [Fact]
    public async Task Dishes_with_no_matches_says_so()
    {
        await _bot.OnTextAsync(Chat, "/dishes нету");
        Assert.Contains("не найдено", _msg.Last.Html);
    }

    [Fact]
    public async Task Viewing_a_deleted_dish_is_handled()
    {
        await _bot.OnButtonAsync(Chat, "d:999");
        Assert.Contains("не найдено", _msg.Last.Html);
    }

    [Fact]
    public async Task Products_command_lets_user_change_category()
    {
        _store.SetProductCategory("Картошка", "Овощи");
        var product = _store.ListProducts(null).Single();

        await _bot.OnTextAsync(Chat, "/products");
        Assert.Contains($"p:{product.Id}", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, $"p:{product.Id}");
        Assert.Contains("c:0", _msg.Last.ButtonData);

        await _bot.OnButtonAsync(Chat, "c:9"); // Заморозка

        Assert.Equal("Заморозка", _store.GetProductCategory("Картошка"));
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Backup_command_sends_a_file_that_exists_at_send_time_and_is_removed_after()
    {
        _store.SaveDish(null, "Борщ", Array.Empty<Ingredient>());

        await _bot.OnTextAsync(Chat, "/backup");

        var file = Assert.Single(_msg.Files);
        Assert.True(file.ExistedAtSend);
        Assert.False(File.Exists(file.Path));
    }

    [Fact]
    public async Task Plain_text_goes_to_the_conversation_engine()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        await _bot.OnTextAsync(Chat, "Драники");
        Assert.Contains("Картошка", _msg.Last.Html);
    }
}
```

- [ ] **Step 3: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~CommandHandlerTests"`
Expected: ошибка компиляции.

- [ ] **Step 4: Реализовать `CommandHandler.cs`**

```csharp
using System.Net;
using System.Text;
using GroceryHelper.Core;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public sealed class CommandHandler
{
    private const string HelpText =
        "Пришлите список блюд на неделю, и я соберу список покупок.\n\n" +
        "/dishes [поиск] — блюда: смотреть, править, удалять\n" +
        "/products [поиск] — продукты и их категории\n" +
        "/categories — порядок категорий (как вы ходите по магазину)\n" +
        "/portions [N] — порций на приём (сейчас по умолчанию 2)\n" +
        "/backup — прислать копию базы\n" +
        "/cancel — прервать текущий диалог";

    private readonly IGroceryStore _store;
    private readonly IMessenger _msg;
    private readonly BackupRunner _backup;

    public CommandHandler(IGroceryStore store, IMessenger messenger, BackupRunner backup)
    {
        _store = store;
        _msg = messenger;
        _backup = backup;
    }

    public async Task<bool> TryHandleAsync(long chatId, string text, CancellationToken ct = default)
    {
        if (!text.StartsWith('/')) return false;

        var space = text.IndexOf(' ');
        var cmd = (space < 0 ? text : text[..space]).ToLowerInvariant();
        var arg = space < 0 ? "" : text[(space + 1)..].Trim();
        var at = cmd.IndexOf('@');
        if (at >= 0) cmd = cmd[..at];

        switch (cmd)
        {
            case "/start":
            case "/help":
                await Send(chatId, HelpText, null, ct);
                break;
            case "/cancel":
                SessionStorage.Clear(_store, chatId);
                await Send(chatId, "Отменено.", null, ct);
                break;
            case "/portions":
                await PortionsAsync(chatId, arg, ct);
                break;
            case "/categories":
                await ShowCategoriesAsync(chatId, ct);
                break;
            case "/dishes":
                await ListDishesAsync(chatId, arg, ct);
                break;
            case "/products":
                await ListProductsAsync(chatId, arg, ct);
                break;
            case "/backup":
                await _backup.SendBackupAsync(chatId, ct);
                break;
            default:
                await Send(chatId, "Неизвестная команда. Список команд: /help", null, ct);
                break;
        }
        return true;
    }

    public async Task<bool> TryHandleButtonAsync(long chatId, string data, CancellationToken ct = default)
    {
        var colon = data.IndexOf(':');
        if (colon < 0) return false;
        var prefix = data[..colon];
        var arg = data[(colon + 1)..];

        switch (prefix)
        {
            case "d": await ShowDishAsync(chatId, arg, ct); return true;
            case "de": await BeginEditAsync(chatId, arg, ct); return true;
            case "dd": await AskDeleteAsync(chatId, arg, ct); return true;
            case "dx": await DeleteAsync(chatId, arg, ct); return true;
            case "cu": await MoveCategoryUpAsync(chatId, arg, ct); return true;
            case "p": await PickProductAsync(chatId, arg, ct); return true;
            default: return false;
        }
    }

    // ---------- /portions ----------

    private async Task PortionsAsync(long chatId, string arg, CancellationToken ct)
    {
        if (arg.Length == 0)
        {
            await Send(chatId, $"Порций на приём: {_store.GetPortions()}. Изменить: /portions 3", null, ct);
            return;
        }
        if (!int.TryParse(arg, out var n) || n < 1 || n > 10)
        {
            await Send(chatId, "Укажите число порций от 1 до 10, например: /portions 2", null, ct);
            return;
        }
        _store.SetPortions(n);
        await Send(chatId, $"Порций на приём: {n}.", null, ct);
    }

    // ---------- categories ----------

    private async Task ShowCategoriesAsync(long chatId, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder();
        var sb = new StringBuilder("Порядок категорий (как вы идёте по магазину). Нажмите на категорию, чтобы поднять её выше:\n\n");
        for (var i = 0; i < order.Count; i++) sb.Append(i + 1).Append(". ").Append(Esc(order[i])).Append('\n');

        var buttons = order.Select((name, i) => (name, i)).Where(x => x.i > 0)
            .Select(x => new Button($"⬆ {x.name}", $"cu:{x.i}"));
        await Send(chatId, sb.ToString().TrimEnd(), Buttons.Rows(buttons), ct);
    }

    private async Task MoveCategoryUpAsync(long chatId, string arg, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder().ToList();
        if (int.TryParse(arg, out var i) && i > 0 && i < order.Count)
        {
            (order[i - 1], order[i]) = (order[i], order[i - 1]);
            _store.SetCategoryOrder(order);
        }
        await ShowCategoriesAsync(chatId, ct);
    }

    // ---------- dishes ----------

    private async Task ListDishesAsync(long chatId, string search, CancellationToken ct)
    {
        var dishes = _store.ListDishes(search);
        if (dishes.Count == 0)
        {
            await Send(chatId, "Блюд не найдено.", null, ct);
            return;
        }
        await Send(chatId, "Выберите блюдо:",
            Buttons.Rows(dishes.Select(d => new Button(d.Name, $"d:{d.Id}"))), ct);
    }

    private async Task ShowDishAsync(long chatId, string arg, CancellationToken ct)
    {
        var dish = long.TryParse(arg, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }
        var body = dish.Ingredients.Count == 0 ? "(продуктов нет)" : IngredientTextParser.Format(dish.Ingredients);
        await Send(chatId,
            $"<b>{Esc(dish.Name)}</b>\nКоличества — на 1 порцию.\n<pre>{Esc(body)}</pre>",
            Buttons.Rows(new[] { new Button("✏️ Править", $"de:{id}"), new Button("🗑 Удалить", $"dd:{id}") }, 2), ct);
    }

    private async Task BeginEditAsync(long chatId, string arg, CancellationToken ct)
    {
        var dish = long.TryParse(arg, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }
        SessionStorage.Save(_store, chatId, new Session { Phase = Phase.EditingDish, EditDishId = id });
        var current = dish.Ingredients.Count == 0 ? "" : $"\n<pre>{Esc(IngredientTextParser.Format(dish.Ingredients))}</pre>";
        await Send(chatId,
            $"Отправьте новый список продуктов для <b>{Esc(dish.Name)}</b> целиком (по одному в строке, количество на 1 порцию). Отмена: /cancel.{current}",
            null, ct);
    }

    private async Task AskDeleteAsync(long chatId, string arg, CancellationToken ct)
    {
        var dish = long.TryParse(arg, out var id) ? _store.GetDish(id) : null;
        if (dish is null)
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }
        await Send(chatId, $"Удалить блюдо <b>{Esc(dish.Name)}</b>? Это нельзя отменить.",
            Buttons.Rows(new[] { new Button("Да, удалить", $"dx:{id}") }), ct);
    }

    private async Task DeleteAsync(long chatId, string arg, CancellationToken ct)
    {
        if (long.TryParse(arg, out var id) && _store.GetDish(id) is { } dish)
        {
            _store.DeleteDish(id);
            await Send(chatId, $"Блюдо <b>{Esc(dish.Name)}</b> удалено.", null, ct);
        }
        else
        {
            await Send(chatId, "Блюдо не найдено.", null, ct);
        }
    }

    // ---------- products ----------

    private async Task ListProductsAsync(long chatId, string search, CancellationToken ct)
    {
        var products = _store.ListProducts(search);
        if (products.Count == 0)
        {
            await Send(chatId, "Продуктов не найдено.", null, ct);
            return;
        }
        await Send(chatId, "Выберите продукт, чтобы сменить категорию:",
            Buttons.Rows(products.Select(p => new Button($"{p.Name} — {p.Category}", $"p:{p.Id}"))), ct);
    }

    private async Task PickProductAsync(long chatId, string arg, CancellationToken ct)
    {
        var product = long.TryParse(arg, out var id) ? _store.GetProduct(id) : null;
        if (product is null)
        {
            await Send(chatId, "Продукт не найден.", null, ct);
            return;
        }
        SessionStorage.Save(_store, chatId, new Session { Phase = Phase.ChoosingProductCategory, ProductForCategory = product.Name });
        var buttons = _store.GetCategoryOrder().Select((name, i) => new Button(name, $"c:{i}"));
        await Send(chatId, $"Новая категория для <b>{Esc(product.Name)}</b>:", Buttons.Rows(buttons, 2), ct);
    }

    // ---------- helpers ----------

    private Task Send(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard, CancellationToken ct)
        => _msg.SendAsync(chatId, html, keyboard, ct);

    private static string Esc(string s) => WebUtility.HtmlEncode(s);
}
```

- [ ] **Step 5: Реализовать `BotController.cs`**

```csharp
namespace GroceryHelper.Conversation;

public sealed class BotController
{
    private readonly ConversationEngine _engine;
    private readonly CommandHandler _commands;

    public BotController(ConversationEngine engine, CommandHandler commands)
    {
        _engine = engine;
        _commands = commands;
    }

    public async Task OnTextAsync(long chatId, string text, CancellationToken ct = default)
    {
        if (await _commands.TryHandleAsync(chatId, text, ct)) return;
        await _engine.OnTextAsync(chatId, text, ct);
    }

    public async Task OnButtonAsync(long chatId, string data, CancellationToken ct = default)
    {
        if (await _commands.TryHandleButtonAsync(chatId, data, ct)) return;
        await _engine.OnButtonAsync(chatId, data, ct);
    }
}
```

- [ ] **Step 6: Запустить все тесты**

Run: `dotnet test`
Expected: все passed (в том числе тесты Tasks 1–9).

- [ ] **Step 7: Commit**

```bash
git add -A
git commit -m "feat: bot commands for dishes, products, categories, portions, backup

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
