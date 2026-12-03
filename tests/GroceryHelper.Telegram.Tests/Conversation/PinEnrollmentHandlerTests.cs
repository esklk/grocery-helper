using GroceryHelper.Core.Persistence;
using GroceryHelper.Telegram.Bot;
using GroceryHelper.Telegram.Tests.Support;

namespace GroceryHelper.Telegram.Tests.Conversation;

public class PinEnrollmentHandlerTests
{
    [Fact]
    public async Task Private_start_prompts_for_pin_and_valid_pin_registers_user()
    {
        using var store = new SqliteGroceryStore(":memory:");
        var messenger = new FakeMessenger();
        var handler = Create(store, messenger, "4812");

        await handler.HandleTextAsync(10, 10, "/start", isPrivate: true);
        Assert.Contains("Отправьте PIN", messenger.Last.Html);
        Assert.True(store.IsEnrollmentPending(10));

        await handler.HandleTextAsync(10, 10, "4812", isPrivate: true);

        Assert.Contains("Доступ открыт", messenger.Last.Html);
        Assert.True(store.IsUserAuthorized(10));
        Assert.False(store.IsEnrollmentPending(10));
    }

    [Fact]
    public async Task Third_incorrect_pin_permanently_blocks_user()
    {
        using var store = new SqliteGroceryStore(":memory:");
        var messenger = new FakeMessenger();
        var handler = Create(store, messenger, "4812");

        await handler.HandleTextAsync(20, 20, "/start", isPrivate: true);
        await handler.HandleTextAsync(20, 20, "wrong", isPrivate: true);
        Assert.Contains("Осталось попыток: 2", messenger.Last.Html);
        await handler.HandleTextAsync(20, 20, "wrong", isPrivate: true);
        Assert.Contains("Осталось попыток: 1", messenger.Last.Html);
        await handler.HandleTextAsync(20, 20, "wrong", isPrivate: true);

        Assert.Contains("заблокирован", messenger.Last.Html);
        Assert.True(store.IsEnrollmentBlocked(20));
        Assert.False(store.IsUserAuthorized(20));

        await handler.HandleTextAsync(20, 20, "4812", isPrivate: true);
        Assert.Contains("заблокирован", messenger.Last.Html);
    }

    [Fact]
    public async Task Enrollment_is_only_available_in_private_chat()
    {
        using var store = new SqliteGroceryStore(":memory:");
        var messenger = new FakeMessenger();
        var handler = Create(store, messenger, "4812");

        await handler.HandleTextAsync(30, 30, "/start", isPrivate: false);

        Assert.Contains("личный чат", messenger.Last.Html);
        Assert.False(store.IsEnrollmentPending(30));
    }

    [Fact]
    public async Task Missing_pin_disables_enrollment()
    {
        using var store = new SqliteGroceryStore(":memory:");
        var messenger = new FakeMessenger();
        var handler = Create(store, messenger, "");

        await handler.HandleTextAsync(40, 40, "/start", isPrivate: true);

        Assert.Contains("не настроено", messenger.Last.Html);
        Assert.False(store.IsEnrollmentPending(40));
    }

    [Fact]
    public async Task Enrollment_and_lockout_survive_store_reopen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gh-enrollment-{Guid.NewGuid():N}.db");
        try
        {
            using (var store = new SqliteGroceryStore(path))
            {
                store.RegisterUser(50);
                store.BeginEnrollment(60);
                store.RecordEnrollmentFailure(60);
            }

            using var reopened = new SqliteGroceryStore(path);
            Assert.True(reopened.IsUserAuthorized(50));
            Assert.True(reopened.IsEnrollmentPending(60));
            Assert.Equal(2, reopened.RecordEnrollmentFailure(60));
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
                File.Delete(file);
        }
    }

    private static PinEnrollmentHandler Create(SqliteGroceryStore store, FakeMessenger messenger, string pin)
        => new(store, messenger, new TelegramOptions { EnrollmentPin = pin });
}
