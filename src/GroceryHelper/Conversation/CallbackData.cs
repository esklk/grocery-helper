namespace GroceryHelper.Conversation;

public readonly record struct CallbackData(string Prefix, string Argument)
{
    public static bool TryParse(string data, out CallbackData callback)
    {
        var colon = data.IndexOf(':');
        if (colon < 0)
        {
            callback = default;
            return false;
        }

        callback = new CallbackData(data[..colon], data[(colon + 1)..]);
        return true;
    }
}
