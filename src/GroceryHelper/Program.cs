using GroceryHelper.Conversation;
using GroceryHelper.Core;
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
if (string.IsNullOrWhiteSpace(telegram.EnrollmentPin))
    throw new InvalidOperationException("Telegram:EnrollmentPin is not configured (env var Telegram__EnrollmentPin).");

var llm = builder.Configuration.GetSection("Llm").Get<LlmOptions>() ?? new LlmOptions();
var dbPath = builder.Configuration["Database:Path"] ?? "data/grocery.db";
var directory = Path.GetDirectoryName(Path.GetFullPath(dbPath));
if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

builder.Services.AddSingleton<IGroceryStore>(_ => new SqliteGroceryStore(dbPath));
builder.Services.AddSingleton(telegram);
builder.Services.AddSingleton<ITelegramBotClient>(_ => new TelegramBotClient(telegram.Token));
builder.Services.AddSingleton<IMessenger, TelegramMessenger>();
builder.Services.AddSingleton<PinEnrollmentHandler>();

if (string.IsNullOrWhiteSpace(llm.Url) || string.IsNullOrWhiteSpace(llm.ApiKey))
    builder.Services.AddSingleton<ILlmClient, NullLlmClient>();
else
    builder.Services.AddSingleton<ILlmClient>(services => new OpenAiCompatibleLlmClient(
        new HttpClient(),
        llm,
        services.GetRequiredService<ILogger<OpenAiCompatibleLlmClient>>()));

builder.Services.AddSingleton<ConversationEngine>();
builder.Services.AddSingleton<BackupRunner>();
builder.Services.AddSingleton<AdminListDefinition<DishSummary>>(services =>
{
    var store = services.GetRequiredService<IGroceryStore>();
    return new AdminListDefinition<DishSummary>(
        AdminListKind.Dishes,
        "Выберите блюдо:",
        "Блюд не найдено.",
        "dp",
        store.ListDishes,
        dish => dish.Id,
        dish => dish.Name,
        "d");
});
builder.Services.AddSingleton<AdminListDefinition<ProductInfo>>(services =>
{
    var store = services.GetRequiredService<IGroceryStore>();
    return new AdminListDefinition<ProductInfo>(
        AdminListKind.Products,
        "Выберите продукт:",
        "Продуктов не найдено.",
        "pp",
        store.ListProducts,
        product => product.Id,
        product => $"{product.Name} — {product.Category}",
        "p");
});
builder.Services.AddSingleton<AdminListPresenter<DishSummary>>();
builder.Services.AddSingleton<AdminListPresenter<ProductInfo>>();
builder.Services.AddSingleton<CommandHandler>();
builder.Services.AddSingleton<BotController>();
builder.Services.AddHostedService<BotService>();
builder.Services.AddHostedService<BackupService>();

await builder.Build().RunAsync();
