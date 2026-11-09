> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 11: Telegram-хост, конфигурация, еженедельная копия

**Files:**
- Create: `src/GroceryHelper/Telegram/TelegramOptions.cs`, `src/GroceryHelper/Telegram/TelegramMessenger.cs`, `src/GroceryHelper/Telegram/BotService.cs`, `src/GroceryHelper/Telegram/BackupService.cs`, `src/GroceryHelper/Telegram/AllowList.cs`, `src/GroceryHelper/appsettings.json`
- Modify: `src/GroceryHelper/Program.cs`
- Test: `tests/GroceryHelper.Tests/Conversation/AllowListTests.cs`

**Interfaces:**
- Consumes: `BotController`, `IMessenger`, `IGroceryStore`, `BackupRunner`, `ILlmClient`.
- Produces: `TelegramOptions { string Token; long[] AllowedUserIds }`, `AllowList(IEnumerable<long> ids)` с `IsAllowed(long? userId)`, `TelegramMessenger : IMessenger`, `BotService : BackgroundService`, `BackupService : BackgroundService`, настроенный `Program.cs`.

Telegram.Bot меняет имена методов между мажорными версиями. Код ниже написан под Telegram.Bot 22.x (`SendMessage`, `SendDocument`, `AnswerCallbackQuery`, `GetUpdates`, `Update.Id`). Если компилятор сообщает об иных именах (`SendTextMessageAsync`, `GetUpdatesAsync`, `UpdateId` в более ранних версиях), правьте их только в `TelegramMessenger.cs` и `BotService.cs`; остальной код от Telegram.Bot не зависит.

- [ ] **Step 1: Написать падающий тест `AllowListTests.cs`**

```csharp
using GroceryHelper.Telegram;

namespace GroceryHelper.Tests.Conversation;

public class AllowListTests
{
    [Fact]
    public void Only_listed_users_are_allowed()
    {
        var list = new AllowList(new long[] { 10, 20 });
        Assert.True(list.IsAllowed(10));
        Assert.True(list.IsAllowed(20));
        Assert.False(list.IsAllowed(30));
        Assert.False(list.IsAllowed(null));
    }

    [Fact]
    public void Empty_list_allows_nobody()
        => Assert.False(new AllowList(Array.Empty<long>()).IsAllowed(10));
}
```

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~AllowListTests"`
Expected: ошибка компиляции.

- [ ] **Step 3: Создать `TelegramOptions.cs` и `AllowList.cs`**

```csharp
// TelegramOptions.cs
namespace GroceryHelper.Telegram;

public sealed class TelegramOptions
{
    public string Token { get; set; } = "";
    public long[] AllowedUserIds { get; set; } = Array.Empty<long>();
}
```

```csharp
// AllowList.cs
namespace GroceryHelper.Telegram;

public sealed class AllowList
{
    private readonly HashSet<long> _ids;
    public AllowList(IEnumerable<long> ids) => _ids = ids.ToHashSet();
    public IReadOnlyCollection<long> Ids => _ids;
    public bool IsAllowed(long? userId) => userId is { } id && _ids.Contains(id);
}
```

- [ ] **Step 4: Запустить тест**

Run: `dotnet test --filter "FullyQualifiedName~AllowListTests"`
Expected: passed.

- [ ] **Step 5: Реализовать `TelegramMessenger.cs`**

```csharp
using GroceryHelper.Conversation;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace GroceryHelper.Telegram;

public sealed class TelegramMessenger : IMessenger
{
    private readonly ITelegramBotClient _bot;

    public TelegramMessenger(ITelegramBotClient bot) => _bot = bot;

    public async Task SendAsync(long chatId, string html,
        IReadOnlyList<IReadOnlyList<Button>>? keyboard = null, CancellationToken ct = default)
    {
        InlineKeyboardMarkup? markup = keyboard is null
            ? null
            : new InlineKeyboardMarkup(keyboard.Select(row =>
                row.Select(b => InlineKeyboardButton.WithCallbackData(b.Text, b.Data))));

        await _bot.SendMessage(chatId, html, parseMode: ParseMode.Html, replyMarkup: markup, cancellationToken: ct);
    }

    public async Task SendFileAsync(long chatId, string path, string caption, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        await _bot.SendDocument(chatId, InputFile.FromStream(stream, Path.GetFileName(path)),
            caption: caption, cancellationToken: ct);
    }
}
```

- [ ] **Step 6: Реализовать `BotService.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace GroceryHelper.Telegram;

public sealed class BotService : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly AllowList _allow;
    private readonly IGroceryStore _store;
    private readonly BotController _controller;
    private readonly IMessenger _msg;
    private readonly ILogger<BotService> _log;

    public BotService(ITelegramBotClient bot, AllowList allow, IGroceryStore store,
        BotController controller, IMessenger messenger, ILogger<BotService> log)
    {
        _bot = bot;
        _allow = allow;
        _store = store;
        _controller = controller;
        _msg = messenger;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_allow.Ids.Count == 0)
            _log.LogWarning("Telegram:AllowedUserIds is empty: the bot will ignore everyone.");

        var offset = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var updates = await _bot.GetUpdates(offset, timeout: 30,
                    allowedUpdates: new[] { UpdateType.Message, UpdateType.CallbackQuery },
                    cancellationToken: ct);
                foreach (var update in updates)
                {
                    offset = update.Id + 1;
                    await HandleAsync(update, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Polling failed, retrying in 5s");
                try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task HandleAsync(Update update, CancellationToken ct)
    {
        long? userId;
        long chatId;
        string? text = null;
        string? data = null;

        if (update.Message?.Text is { } t)
        {
            userId = update.Message.From?.Id;
            chatId = update.Message.Chat.Id;
            text = t;
        }
        else if (update.CallbackQuery is { } cq)
        {
            userId = cq.From.Id;
            chatId = cq.Message?.Chat.Id ?? cq.From.Id;
            data = cq.Data;
        }
        else
        {
            return;
        }

        if (!_allow.IsAllowed(userId)) return;
        if (!_store.TryMarkUpdateProcessed(update.Id)) return;

        try
        {
            if (update.CallbackQuery is { } query)
                await _bot.AnswerCallbackQuery(query.Id, cancellationToken: ct);

            if (text is not null) await _controller.OnTextAsync(chatId, text, ct);
            else if (data is not null) await _controller.OnButtonAsync(chatId, data, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Failed to handle update {UpdateId}", update.Id);
            try { await _msg.SendAsync(chatId, "Что-то пошло не так. Попробуйте ещё раз или отправьте /cancel.", null, ct); }
            catch (Exception inner) { _log.LogError(inner, "Failed to report the error to the user"); }
        }
    }
}
```

- [ ] **Step 7: Реализовать `BackupService.cs`**

```csharp
using System.Globalization;
using GroceryHelper.Conversation;
using GroceryHelper.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GroceryHelper.Telegram;

public sealed class BackupService : BackgroundService
{
    private const string LastBackupKey = "last_backup_utc";
    private static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    private readonly IGroceryStore _store;
    private readonly BackupRunner _runner;
    private readonly AllowList _allow;
    private readonly ILogger<BackupService> _log;

    public BackupService(IGroceryStore store, BackupRunner runner, AllowList allow, ILogger<BackupService> log)
    {
        _store = store;
        _runner = runner;
        _allow = allow;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await TickAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Weekly backup failed");
            }

            try { await Task.Delay(TimeSpan.FromHours(1), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var raw = _store.GetSetting(LastBackupKey);
        if (raw is null || !DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last))
        {
            _store.SetSetting(LastBackupKey, now.ToString("O", CultureInfo.InvariantCulture));
            return;
        }
        if (now - last < Interval) return;

        foreach (var id in _allow.Ids)
        {
            try { await _runner.SendBackupAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Could not send backup to {UserId}", id);
            }
        }
        _store.SetSetting(LastBackupKey, now.ToString("O", CultureInfo.InvariantCulture));
    }
}
```

- [ ] **Step 8: Создать `appsettings.json`**

```json
{
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft": "Warning" } },
  "Database": { "Path": "data/grocery.db" },
  "Telegram": { "Token": "", "AllowedUserIds": [] },
  "Llm": { "Url": "", "ApiKey": "", "Model": "", "ApiKeyHeader": "Authorization" }
}
```

- [ ] **Step 9: Заменить `Program.cs`**

```csharp
using GroceryHelper.Conversation;
using GroceryHelper.Data;
using GroceryHelper.Llm;
using GroceryHelper.Telegram;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;

var builder = Host.CreateApplicationBuilder(args);

var telegram = builder.Configuration.GetSection("Telegram").Get<TelegramOptions>() ?? new TelegramOptions();
if (string.IsNullOrWhiteSpace(telegram.Token))
    throw new InvalidOperationException("Telegram:Token is not configured (env var Telegram__Token).");

var llm = builder.Configuration.GetSection("Llm").Get<LlmOptions>() ?? new LlmOptions();
var dbPath = builder.Configuration["Database:Path"] ?? "data/grocery.db";
var dir = Path.GetDirectoryName(Path.GetFullPath(dbPath));
if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

builder.Services.AddSingleton<IGroceryStore>(_ => new SqliteGroceryStore(dbPath));
builder.Services.AddSingleton(new AllowList(telegram.AllowedUserIds));
builder.Services.AddSingleton<ITelegramBotClient>(_ => new TelegramBotClient(telegram.Token));
builder.Services.AddSingleton<IMessenger, TelegramMessenger>();

if (string.IsNullOrWhiteSpace(llm.Url) || string.IsNullOrWhiteSpace(llm.ApiKey))
    builder.Services.AddSingleton<ILlmClient, NullLlmClient>();
else
    builder.Services.AddSingleton<ILlmClient>(sp => new OpenAiCompatibleLlmClient(
        new HttpClient(), llm, sp.GetRequiredService<ILogger<OpenAiCompatibleLlmClient>>()));

builder.Services.AddSingleton<ConversationEngine>();
builder.Services.AddSingleton<BackupRunner>();
builder.Services.AddSingleton<CommandHandler>();
builder.Services.AddSingleton<BotController>();
builder.Services.AddHostedService<BotService>();
builder.Services.AddHostedService<BackupService>();

await builder.Build().RunAsync();
```

- [ ] **Step 10: Собрать решение и прогнать все тесты**

Run: `dotnet build && dotnet test`
Expected: сборка без ошибок, все тесты passed. Если сборка падает на именах методов Telegram.Bot — поправить по примечанию в начале задачи.

- [ ] **Step 11: Commit**

```bash
git add -A
git commit -m "feat: Telegram long-polling host, access control, weekly backup

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
