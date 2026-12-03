using GroceryHelper.Core.Parsing;

namespace GroceryHelper.Telegram.Admin.Services;

internal static class RenameInputValidator
{
    public static bool TryGetName(string input, out string name)
    {
        name = input.Trim();
        return TextNormalizer.Normalize(name).Length > 0;
    }
}
