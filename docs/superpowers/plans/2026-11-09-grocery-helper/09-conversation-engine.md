> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 9: Диалог со списком блюд

**Files:**
- Create: `src/GroceryHelper/Conversation/IMessenger.cs`, `src/GroceryHelper/Conversation/Session.cs`, `src/GroceryHelper/Conversation/ConversationEngine.cs`, `tests/GroceryHelper.Tests/Support/Fakes.cs`
- Test: `tests/GroceryHelper.Tests/Conversation/ConversationEngineTests.cs`

**Interfaces:**
- Consumes: всё из Tasks 1–8.
- Produces:
  - `record Button(string Text,string Data)`; `static class Buttons { static IReadOnlyList<IReadOnlyList<Button>> Rows(IEnumerable<Button> buttons,int perRow = 1) }`
  - `interface IMessenger { Task SendAsync(long chatId,string html,IReadOnlyList<IReadOnlyList<Button>>? keyboard = null,CancellationToken ct = default); Task SendFileAsync(long chatId,string path,string caption,CancellationToken ct = default); }`
  - `enum Phase { Idle, ConfirmingMatch, AwaitingIngredients, AwaitingCategory, EditingDish, ChoosingProductCategory }`
  - `Session` (`Phase Phase; List<PlannedLine> Lines; int Cursor; List<long> Candidates; List<string> PendingProducts; long? EditDishId; string? ProductForCategory`) и `PlannedLine { string Name; int Meals; long? DishId }`
  - `SessionStorage.Load(IGroceryStore,long) : Session`, `.Save(IGroceryStore,long,Session)`, `.Clear(IGroceryStore,long)`
  - `ConversationEngine(IGroceryStore store,IMessenger messenger,ILlmClient llm)` с `OnTextAsync(long chatId,string text,CancellationToken ct = default)`, `OnButtonAsync(long chatId,string data,CancellationToken ct = default)`. Кнопки: `m:{dishId}` / `m:new`, `skip`, `c:{index}`.
  - Публичный `ConversationEngine.Esc(string)` не нужен; `CommandHandler` (Task 10) использует `System.Net.WebUtility.HtmlEncode` напрямую.

- [ ] **Step 1: Создать `IMessenger.cs`**

```csharp
namespace GroceryHelper.Conversation;

public sealed record Button(string Text, string Data);

public static class Buttons
{
    public static IReadOnlyList<IReadOnlyList<Button>> Rows(IEnumerable<Button> buttons, int perRow = 1)
        => buttons.Chunk(perRow).Select(c => (IReadOnlyList<Button>)c.ToList()).ToList();
}

public interface IMessenger
{
    Task SendAsync(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard = null, CancellationToken ct = default);
    Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default);
}
```

- [ ] **Step 2: Создать `Session.cs`**

```csharp
using System.Text.Json;
using GroceryHelper.Data;

namespace GroceryHelper.Conversation;

public enum Phase { Idle, ConfirmingMatch, AwaitingIngredients, AwaitingCategory, EditingDish, ChoosingProductCategory }

public sealed class PlannedLine
{
    public string Name { get; set; } = "";
    public int Meals { get; set; } = 1;
    public long? DishId { get; set; }
}

public sealed class Session
{
    public Phase Phase { get; set; }
    public List<PlannedLine> Lines { get; set; } = new();
    public int Cursor { get; set; }
    public List<long> Candidates { get; set; } = new();
    public List<string> PendingProducts { get; set; } = new();
    public long? EditDishId { get; set; }
    public string? ProductForCategory { get; set; }
}

public static class SessionStorage
{
    public static Session Load(IGroceryStore store, long chatId)
    {
        var json = store.LoadSession(chatId);
        if (json is null) return new Session();
        try { return JsonSerializer.Deserialize<Session>(json) ?? new Session(); }
        catch (JsonException) { return new Session(); }
    }

    public static void Save(IGroceryStore store, long chatId, Session session)
        => store.SaveSession(chatId, JsonSerializer.Serialize(session));

    public static void Clear(IGroceryStore store, long chatId) => store.ClearSession(chatId);
}
```

- [ ] **Step 3: Создать тестовые заглушки `tests/GroceryHelper.Tests/Support/Fakes.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Support;

public sealed record Sent(long ChatId, string Html, IReadOnlyList<IReadOnlyList<Button>>? Keyboard)
{
    public IEnumerable<string> ButtonData => Keyboard?.SelectMany(r => r).Select(b => b.Data) ?? Enumerable.Empty<string>();
}

public sealed record SentFile(long ChatId, string Path, string Caption, bool ExistedAtSend);

public sealed class FakeMessenger : IMessenger
{
    public List<Sent> Messages { get; } = new();
    public List<SentFile> Files { get; } = new();
    public Sent Last => Messages[^1];

    public Task SendAsync(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard = null, CancellationToken ct = default)
    {
        Messages.Add(new Sent(chatId, html, keyboard));
        return Task.CompletedTask;
    }

    public Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default)
    {
        Files.Add(new SentFile(chatId, path, caption, File.Exists(path)));
        return Task.CompletedTask;
    }
}

public sealed class FakeLlm : ILlmClient
{
    public string? Ingredients { get; set; }
    public string? Category { get; set; }

    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct) => Task.FromResult(Ingredients);
    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct) => Task.FromResult(Category);
}
```

- [ ] **Step 4: Написать падающие тесты `ConversationEngineTests.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Tests.Support;

namespace GroceryHelper.Tests.Conversation;

public class ConversationEngineTests : IDisposable
{
    private const long Chat = 1;
    private readonly SqliteGroceryStore _store = new(":memory:");
    private readonly FakeMessenger _msg = new();
    private readonly FakeLlm _llm = new();
    private readonly ConversationEngine _engine;

    public ConversationEngineTests() => _engine = new ConversationEngine(_store, _msg, _llm);

    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task Known_dish_goes_straight_to_the_list()
    {
        _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Обед\n1. Драники х2");

        Assert.Contains("Распознано блюд: 1", _msg.Messages[0].Html);
        Assert.Contains("Картошка х8", _msg.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Unknown_dish_asks_for_ingredients_then_category_then_builds_list()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        Assert.Contains("Новое блюдо", _msg.Last.Html);
        Assert.Contains("введите продукты сами", _msg.Last.Html);

        await _engine.OnTextAsync(Chat, "Картошка 2");
        Assert.Contains("c:1", _msg.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, "c:1");

        Assert.Contains("Картошка х4", _msg.Last.Html);
        Assert.Equal("Овощи", _store.GetProductCategory("Картошка"));
        Assert.Equal("Картошка", Assert.Single(_store.GetDish(Assert.Single(_store.ListDishes(null)).Id)!.Ingredients).Product);
        Assert.Null(_store.LoadSession(Chat));
    }

    [Fact]
    public async Task Llm_draft_is_shown_and_suggested_category_is_marked()
    {
        _llm.Ingredients = "Свёкла 1\nКартошка 2";
        _llm.Category = "Овощи";

        await _engine.OnTextAsync(Chat, "Борщ");
        Assert.Contains("Черновик", _msg.Last.Html);
        Assert.Contains("Свёкла 1", _msg.Last.Html);

        await _engine.OnTextAsync(Chat, "Свёкла 1\nКартошка 2");
        Assert.Contains("Свёкла", _msg.Last.Html);
        var starred = _msg.Last.Keyboard!.SelectMany(r => r).First();
        Assert.Equal("⭐ Овощи", starred.Text);
        Assert.Equal("c:1", starred.Data);
    }

    [Fact]
    public async Task Known_products_do_not_trigger_category_questions()
    {
        _store.SetProductCategory("Картошка", "Овощи");

        await _engine.OnTextAsync(Chat, "Драники");
        await _engine.OnTextAsync(Chat, "Картошка 2");

        Assert.Contains("Картошка х4", _msg.Last.Html);
    }

    [Fact]
    public async Task Similar_name_is_confirmed_by_button_and_remembered_as_synonym()
    {
        var id = _store.SaveDish(null, "Паэлья с курицей и овощами", new[] { new Ingredient("Рис", null) });
        _store.SetProductCategory("Рис", "Крупы");

        await _engine.OnTextAsync(Chat, "Паэлья с курицей х3");
        Assert.Contains($"m:{id}", _msg.Last.ButtonData);
        Assert.Contains("m:new", _msg.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, $"m:{id}");
        Assert.Contains("Рис (Паэлья с курицей и овощами х3)", _msg.Last.Html);

        var before = _msg.Messages.Count;
        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        Assert.All(_msg.Messages.Skip(before), m => Assert.Null(m.Keyboard));
        Assert.Contains("Рис", _msg.Last.Html);
    }

    [Fact]
    public async Task Choosing_new_dish_from_suggestions_starts_ingredient_entry()
    {
        var id = _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());

        await _engine.OnTextAsync(Chat, "Паэлья с курицей");
        await _engine.OnButtonAsync(Chat, "m:new");

        Assert.Contains("Новое блюдо", _msg.Last.Html);
        Assert.Single(_store.ListDishes(null));
        Assert.NotEqual(0, id);
    }

    [Fact]
    public async Task Slash_separated_dishes_are_two_dishes()
    {
        _store.SaveDish(null, "Ножки", new[] { new Ingredient("Картошка", 1m) });
        _store.SaveDish(null, "Мясо", new[] { new Ingredient("Гречка", 1m) });

        await _engine.OnTextAsync(Chat, "Ножки/Мясо х2");

        Assert.Contains("Распознано блюд: 2", _msg.Messages[0].Html);
        Assert.Contains("Картошка х4", _msg.Last.Html);
        Assert.Contains("Гречка х4", _msg.Last.Html);
    }

    [Fact]
    public async Task Skip_removes_the_dish_and_empty_plan_reports_empty_list()
    {
        await _engine.OnTextAsync(Chat, "привет");
        Assert.Contains("skip", _msg.Last.ButtonData);

        await _engine.OnButtonAsync(Chat, "skip");

        Assert.Equal("Список пуст.", _msg.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
        Assert.Empty(_store.ListDishes(null));
    }

    [Fact]
    public async Task Text_without_dishes_gets_help()
    {
        await _engine.OnTextAsync(Chat, "   ");
        Assert.Contains("Не нашёл блюд", _msg.Last.Html);
    }

    [Fact]
    public async Task Text_during_a_button_question_asks_to_use_buttons()
    {
        _store.SaveDish(null, "Паэлья с курицей и овощами", Array.Empty<Ingredient>());
        await _engine.OnTextAsync(Chat, "Паэлья с курицей");

        await _engine.OnTextAsync(Chat, "что-то ещё");

        Assert.Contains("кнопк", _msg.Last.Html);
    }

    [Fact]
    public async Task Stale_button_is_ignored_politely()
    {
        await _engine.OnButtonAsync(Chat, "c:1");
        Assert.Contains("неактуальна", _msg.Last.Html);
    }

    [Fact]
    public async Task Session_survives_a_new_engine_instance()
    {
        await _engine.OnTextAsync(Chat, "Драники");
        var restarted = new ConversationEngine(_store, _msg, _llm);

        await restarted.OnTextAsync(Chat, "Картошка 2");
        await restarted.OnButtonAsync(Chat, "c:1");

        Assert.Contains("Картошка х4", _msg.Last.Html);
    }

    [Fact]
    public async Task Editing_a_dish_replaces_ingredients()
    {
        var id = _store.SaveDish(null, "Драники", new[] { new Ingredient("Картошка", 2m) });
        _store.SetProductCategory("Картошка", "Овощи");
        SessionStorage.Save(_store, Chat, new Session { Phase = Phase.EditingDish, EditDishId = id });

        await _engine.OnTextAsync(Chat, "Картошка 3\nЯйцо 1");
        await _engine.OnButtonAsync(Chat, "c:12"); // category for the new product "Яйцо" -> Яйца? index 12 = "Яйца"

        Assert.Equal(new[] { new Ingredient("Картошка", 3m), new Ingredient("Яйцо", 1m) }, _store.GetDish(id)!.Ingredients);
        Assert.Equal("Яйца", _store.GetProductCategory("Яйцо"));
        Assert.Contains("Сохранено", _msg.Last.Html);
        Assert.Null(_store.LoadSession(Chat));
    }
}
```

Примечание: индекс категории «Яйца» в `DefaultCategories.All` равен 12 (0-based: Фрукты 0, Овощи 1, …, Хлеб 11, Яйца 12).

- [ ] **Step 5: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~ConversationEngineTests"`
Expected: ошибка компиляции — `ConversationEngine` не существует.

- [ ] **Step 6: Реализовать `src/GroceryHelper/Conversation/ConversationEngine.cs`**

```csharp
using System.Net;
using GroceryHelper.Core;
using GroceryHelper.Data;
using GroceryHelper.Llm;

namespace GroceryHelper.Conversation;

public sealed class ConversationEngine
{
    private readonly IGroceryStore _store;
    private readonly IMessenger _msg;
    private readonly ILlmClient _llm;

    public ConversationEngine(IGroceryStore store, IMessenger messenger, ILlmClient llm)
    {
        _store = store;
        _msg = messenger;
        _llm = llm;
    }

    // ---------- entry points ----------

    public async Task OnTextAsync(long chatId, string text, CancellationToken ct = default)
    {
        var s = SessionStorage.Load(_store, chatId);
        switch (s.Phase)
        {
            case Phase.Idle: await StartPlanAsync(chatId, text, ct); break;
            case Phase.AwaitingIngredients: await HandleIngredientsAsync(chatId, s, text, ct); break;
            case Phase.EditingDish: await HandleEditAsync(chatId, s, text, ct); break;
            default:
                await Send(chatId, "Выберите вариант кнопкой выше или отправьте /cancel.", null, ct);
                break;
        }
    }

    public async Task OnButtonAsync(long chatId, string data, CancellationToken ct = default)
    {
        var s = SessionStorage.Load(_store, chatId);

        if (data.StartsWith("m:", StringComparison.Ordinal) && s.Phase == Phase.ConfirmingMatch)
            await HandleMatchAsync(chatId, s, data[2..], ct);
        else if (data == "skip" && s.Phase == Phase.AwaitingIngredients)
            await HandleSkipAsync(chatId, s, ct);
        else if (data.StartsWith("c:", StringComparison.Ordinal)
                 && s.Phase is Phase.AwaitingCategory or Phase.ChoosingProductCategory)
            await HandleCategoryAsync(chatId, s, data[2..], ct);
        else
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
    }

    // ---------- plan flow ----------

    private async Task StartPlanAsync(long chatId, string text, CancellationToken ct)
    {
        var parsed = ListParser.Parse(text);
        if (parsed.Count == 0)
        {
            await Send(chatId, "Не нашёл блюд в сообщении. Пришлите список вида: «1. Паэлья с курицей х3».", null, ct);
            return;
        }

        var names = _store.GetDishNames();
        var known = parsed.Count(l => DishMatcher.Match(l.Name, names).Kind == MatchKind.Exact);
        var s = new Session
        {
            Lines = parsed.Select(l => new PlannedLine { Name = l.Name, Meals = l.Meals }).ToList()
        };

        await Send(chatId,
            $"Распознано блюд: {parsed.Count}. В базе: {known}, нужно уточнить: {parsed.Count - known}.", null, ct);
        await AdvanceAsync(chatId, s, ct);
    }

    private async Task AdvanceAsync(long chatId, Session s, CancellationToken ct)
    {
        while (s.Cursor < s.Lines.Count)
        {
            var line = s.Lines[s.Cursor];
            if (line.DishId is null)
            {
                var r = DishMatcher.Match(line.Name, _store.GetDishNames());
                if (r.Kind == MatchKind.Exact)
                {
                    line.DishId = r.Candidates[0].DishId;
                }
                else if (r.Kind == MatchKind.Suggest)
                {
                    await AskMatchAsync(chatId, s, line, r, ct);
                    return;
                }
                else
                {
                    await BeginNewDishAsync(chatId, s, line, ct);
                    return;
                }
            }
            s.Cursor++;
        }
        await FinishAsync(chatId, s, ct);
    }

    private async Task AskMatchAsync(long chatId, Session s, PlannedLine line, MatchResult r, CancellationToken ct)
    {
        s.Phase = Phase.ConfirmingMatch;
        s.Candidates = r.Candidates.Select(c => c.DishId).ToList();
        SessionStorage.Save(_store, chatId, s);

        var buttons = new List<Button>();
        foreach (var c in r.Candidates)
        {
            var dish = _store.GetDish(c.DishId);
            if (dish is not null) buttons.Add(new Button(dish.Name, $"m:{c.DishId}"));
        }
        buttons.Add(new Button("➕ Новое блюдо", "m:new"));

        await Send(chatId,
            $"Не нашёл точного совпадения для <b>{Esc(line.Name)}</b>. Это одно из этих блюд?",
            Buttons.Rows(buttons), ct);
    }

    private async Task HandleMatchAsync(long chatId, Session s, string arg, CancellationToken ct)
    {
        var line = s.Lines[s.Cursor];
        if (arg == "new")
        {
            await BeginNewDishAsync(chatId, s, line, ct);
            return;
        }
        if (!long.TryParse(arg, out var id) || !s.Candidates.Contains(id))
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }

        _store.AddSynonym(id, line.Name);
        line.DishId = id;
        s.Phase = Phase.Idle;
        s.Candidates.Clear();
        await AdvanceAsync(chatId, s, ct);
    }

    private async Task BeginNewDishAsync(long chatId, Session s, PlannedLine line, CancellationToken ct)
    {
        s.Phase = Phase.AwaitingIngredients;
        s.Candidates.Clear();
        SessionStorage.Save(_store, chatId, s);

        var draft = await _llm.SuggestIngredientsAsync(line.Name, ct);
        var text = $"Новое блюдо: <b>{Esc(line.Name)}</b>.\n" +
                   "Количества указывайте на одного человека (на 1 порцию): штуки («Куриные ножки 4») или с единицей («Мука 100 г», «Молоко 0,2 л»). Если количество неважно, не пишите его.\n" +
                   "Отправьте продукты, по одному в строке, например:\n<pre>Куриные ножки 4\nЧеснок</pre>\n";
        text += draft is null
            ? "Подсказка недоступна, введите продукты сами."
            : $"Черновик — поправьте и отправьте:\n<pre>{Esc(draft)}</pre>";

        await Send(chatId, text, Buttons.Rows(new[] { new Button("Пропустить блюдо", "skip") }), ct);
    }

    private async Task HandleIngredientsAsync(long chatId, Session s, string text, CancellationToken ct)
    {
        var ingredients = IngredientTextParser.Parse(text);
        if (ingredients.Count == 0)
        {
            await Send(chatId, "Не увидел ни одного продукта. Отправьте их по одному в строке.", null, ct);
            return;
        }

        var line = s.Lines[s.Cursor];
        line.DishId = _store.SaveDish(null, line.Name, ingredients);
        s.Phase = Phase.Idle;
        s.PendingProducts = UnknownProducts(ingredients);
        await AfterCategoriesAsync(chatId, s, ct);
    }

    private async Task HandleSkipAsync(long chatId, Session s, CancellationToken ct)
    {
        s.Lines.RemoveAt(s.Cursor);
        s.Phase = Phase.Idle;
        await AdvanceAsync(chatId, s, ct);
    }

    // ---------- categories ----------

    private List<string> UnknownProducts(IEnumerable<Ingredient> ingredients)
        => ingredients
            .Select(i => i.Product)
            .Where(p => _store.GetProductCategory(p) is null)
            .GroupBy(TextNormalizer.Normalize)
            .Select(g => g.First())
            .ToList();

    private async Task AfterCategoriesAsync(long chatId, Session s, CancellationToken ct)
    {
        if (s.PendingProducts.Count > 0)
            await AskNextCategoryAsync(chatId, s, ct);
        else if (s.Lines.Count == 0)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Сохранено.", null, ct);
        }
        else
            await AdvanceAsync(chatId, s, ct);
    }

    private async Task AskNextCategoryAsync(long chatId, Session s, CancellationToken ct)
    {
        var product = s.PendingProducts[0];
        var order = _store.GetCategoryOrder();
        var suggested = await _llm.SuggestCategoryAsync(product, order, ct);

        s.Phase = Phase.AwaitingCategory;
        SessionStorage.Save(_store, chatId, s);

        var buttons = order
            .Select((name, i) => (name, i))
            .OrderBy(x => x.name == suggested ? 0 : 1)
            .Select(x => new Button(x.name == suggested ? $"⭐ {x.name}" : x.name, $"c:{x.i}"));

        await Send(chatId, $"В какой категории продукт <b>{Esc(product)}</b>?", Buttons.Rows(buttons, 2), ct);
    }

    private async Task HandleCategoryAsync(long chatId, Session s, string arg, CancellationToken ct)
    {
        var order = _store.GetCategoryOrder();
        if (!int.TryParse(arg, out var index) || index < 0 || index >= order.Count)
        {
            await Send(chatId, "Эта кнопка уже неактуальна.", null, ct);
            return;
        }
        var category = order[index];

        if (s.Phase == Phase.ChoosingProductCategory)
        {
            var product = s.ProductForCategory!;
            _store.SetProductCategory(product, category);
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, $"Категория продукта <b>{Esc(product)}</b>: {Esc(category)}.", null, ct);
            return;
        }

        _store.SetProductCategory(s.PendingProducts[0], category);
        s.PendingProducts.RemoveAt(0);
        s.Phase = Phase.Idle;
        await AfterCategoriesAsync(chatId, s, ct);
    }

    // ---------- editing ----------

    private async Task HandleEditAsync(long chatId, Session s, string text, CancellationToken ct)
    {
        var ingredients = IngredientTextParser.Parse(text);
        if (ingredients.Count == 0)
        {
            await Send(chatId, "Не увидел ни одного продукта. Отправьте новый список целиком или /cancel.", null, ct);
            return;
        }

        var dish = s.EditDishId is { } id ? _store.GetDish(id) : null;
        if (dish is null)
        {
            SessionStorage.Clear(_store, chatId);
            await Send(chatId, "Блюдо не найдено.", null, ct);
            return;
        }

        _store.SaveDish(dish.Id, dish.Name, ingredients);
        s.Phase = Phase.Idle;
        s.EditDishId = null;
        s.PendingProducts = UnknownProducts(ingredients);
        await AfterCategoriesAsync(chatId, s, ct);
    }

    // ---------- finish ----------

    private async Task FinishAsync(long chatId, Session s, CancellationToken ct)
    {
        var plan = new List<PlannedDish>();
        foreach (var l in s.Lines)
            if (l.DishId is { } id && _store.GetDish(id) is { } dish)
                plan.Add(new PlannedDish(dish, l.Meals));

        SessionStorage.Clear(_store, chatId);

        var list = ShoppingListBuilder.Build(plan, _store.GetPortions(), _store.GetCategoryOrder(), _store.GetProductCategory);
        foreach (var message in ShoppingListFormatter.Format(list))
            await Send(chatId, message, null, ct);
    }

    // ---------- helpers ----------

    private Task Send(long chatId, string html, IReadOnlyList<IReadOnlyList<Button>>? keyboard, CancellationToken ct)
        => _msg.SendAsync(chatId, html, keyboard, ct);

    private static string Esc(string s) => WebUtility.HtmlEncode(s);
}
```

- [ ] **Step 7: Запустить тесты**

Run: `dotnet test --filter "FullyQualifiedName~ConversationEngineTests"`
Expected: все passed. Если `Unknown_dish_asks_for_ingredients...` падает на `Assert.Contains("c:1", ...)`, проверить, что в `AskNextCategoryAsync` кнопки не теряют исходный индекс категории (`i` берётся из `Select((name,i))` до сортировки).

- [ ] **Step 8: Commit**

```bash
git add -A
git commit -m "feat: conversation engine for weekly dish lists

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
