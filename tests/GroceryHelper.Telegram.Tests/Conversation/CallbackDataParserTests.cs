using GroceryHelper.Telegram.Messaging.Models;
using GroceryHelper.Telegram.Messaging.Services;

namespace GroceryHelper.Telegram.Tests.Conversation;

public class CallbackDataParserTests
{
    [Fact]
    public void Parses_prefix_and_argument()
    {
        var parsed = CallbackDataParser.TryParse("co:token", out var callback);

        Assert.True(parsed);
        Assert.Equal(new CallbackData("co", "token"), callback);
    }

    [Fact]
    public void Keeps_additional_colons_in_argument()
    {
        var parsed = CallbackDataParser.TryParse("ck:token:4", out var callback);

        Assert.True(parsed);
        Assert.Equal(new CallbackData("ck", "token:4"), callback);
    }

    [Fact]
    public void Rejects_data_without_a_separator()
    {
        var parsed = CallbackDataParser.TryParse("invalid", out var callback);

        Assert.False(parsed);
        Assert.Equal(default, callback);
    }
}
