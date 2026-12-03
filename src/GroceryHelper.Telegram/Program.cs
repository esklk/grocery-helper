using GroceryHelper.Core;
using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Llm;
using GroceryHelper.Core.Llm.Services;
using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram;
using GroceryHelper.Telegram.Admin.Services;
using GroceryHelper.Telegram.Backup;
using GroceryHelper.Telegram.Bot;
using GroceryHelper.Telegram.Messaging.Services;
using Telegram.Bot;

var builder = Host.CreateApplicationBuilder(args);

var telegram = builder.Configuration.GetSection("Telegram").Get<TelegramOptions>() ?? new TelegramOptions();
if (string.IsNullOrWhiteSpace(telegram.Token))
{
    throw new InvalidOperationException("Telegram:Token is not configured (env var Telegram__Token).");
}

if (string.IsNullOrWhiteSpace(telegram.EnrollmentPin))
{
    throw new InvalidOperationException("Telegram:EnrollmentPin is not configured (env var Telegram__EnrollmentPin).");
}

var llm = builder.Configuration.GetSection("Llm").Get<LlmOptions>() ?? new LlmOptions();
var dbPath = builder.Configuration["Database:Path"] ?? "data/grocery.db";
var directory = Path.GetDirectoryName(Path.GetFullPath(dbPath));
if (!string.IsNullOrEmpty(directory))
{
    Directory.CreateDirectory(directory);
}

builder.Services.AddSingleton<SqliteGroceryStore>(_ => new SqliteGroceryStore(dbPath));
builder.Services.AddSingleton<IDishRepository>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<IProductRepository>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<ICategoryRepository>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<ISettingsStore>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<ISessionStore>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<IChecklistStore>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<IAuthorizationStore>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<IUpdateReceiptStore>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton<IDatabaseBackup>(services => services.GetRequiredService<SqliteGroceryStore>());
builder.Services.AddSingleton(telegram);
builder.Services.AddSingleton<ITelegramBotClient>(_ => new TelegramBotClient(telegram.Token));
builder.Services.AddSingleton<IMessenger, TelegramMessenger>();
builder.Services.AddSingleton<PinEnrollmentHandler>();

if (string.IsNullOrWhiteSpace(llm.Url) || string.IsNullOrWhiteSpace(llm.ApiKey))
{
    builder.Services.AddSingleton<ILlmClient, NullLlmClient>();
}
else
{
    builder.Services.AddSingleton<ILlmClient>(services => new OpenAiCompatibleLlmClient(
        new HttpClient(),
        llm,
        services.GetRequiredService<ILogger<OpenAiCompatibleLlmClient>>()));
}

builder.Services.AddSingleton<ConversationEngine>();
builder.Services.AddSingleton<BackupRunner>();
builder.Services.AddSingleton<AdminListPresenter<DishSummary>>(services =>
    AdminListPresenters.CreateDishes(
        services.GetRequiredService<IDishRepository>(),
        services.GetRequiredService<ISessionStore>(),
        services.GetRequiredService<IMessenger>()));
builder.Services.AddSingleton<AdminListPresenter<ProductInfo>>(services =>
    AdminListPresenters.CreateProducts(
        services.GetRequiredService<IProductRepository>(),
        services.GetRequiredService<ISessionStore>(),
        services.GetRequiredService<IMessenger>()));
builder.Services.AddSingleton<CategoryOrderFlow>();
builder.Services.AddSingleton<DishAdminFlow>(services =>
    new DishAdminFlow(
        services.GetRequiredService<IDishRepository>(),
        services.GetRequiredService<ISessionStore>(),
        services.GetRequiredService<IMessenger>(),
        services.GetRequiredService<AdminListPresenter<DishSummary>>()));
builder.Services.AddSingleton<ProductAdminFlow>(services =>
    new ProductAdminFlow(
        services.GetRequiredService<IProductRepository>(),
        services.GetRequiredService<ICategoryRepository>(),
        services.GetRequiredService<ISessionStore>(),
        services.GetRequiredService<IMessenger>(),
        services.GetRequiredService<AdminListPresenter<ProductInfo>>()));
builder.Services.AddSingleton<CommandHandler>();
builder.Services.AddSingleton<CommandRouter>();
builder.Services.AddSingleton<BotController>();
builder.Services.AddHostedService<BotService>();
builder.Services.AddHostedService<BackupService>();

await builder.Build().RunAsync();
