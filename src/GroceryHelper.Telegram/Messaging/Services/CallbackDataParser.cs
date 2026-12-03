using GroceryHelper.Telegram.Messaging.Models;

namespace GroceryHelper.Telegram.Messaging.Services;

public static class CallbackDataParser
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
