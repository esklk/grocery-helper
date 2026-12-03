using System.Text;

namespace GroceryHelper.Core.Parsing;

public static class TextNormalizer
{
    public static string Normalize(string input)
    {
        var sb = new StringBuilder(input.Length);
        var pendingSpace = false;
        foreach (var ch in input.ToLowerInvariant())
        {
            var c = ch == 'ё' ? 'е' : ch;
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(c);
                pendingSpace = false;
            }
            else
            {
                pendingSpace = true;
            }
        }
        return sb.ToString();
    }
}
