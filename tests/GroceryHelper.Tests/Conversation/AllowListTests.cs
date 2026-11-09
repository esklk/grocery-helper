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
