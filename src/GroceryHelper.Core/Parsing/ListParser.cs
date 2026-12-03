using System.Text.RegularExpressions;
using GroceryHelper.Core.Shopping.Models;

namespace GroceryHelper.Core.Parsing;

public static class ListParser
{
    private static readonly HashSet<string> Headers = new()
    {
        "завтрак", "обед", "ужин", "перекус", "перекусы", "полдник"
    };

    private static readonly Regex Numbering = new(
        @"^\s*(?:\d+\s*[.)]|[-–—•*])\s*",
        RegexOptions.Compiled);

    private static readonly Regex Multiplier = new(
        @"\s*[хx×]\s*(\d+)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<ParsedLine> Parse(string text)
    {
        var result = new List<ParsedLine>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (Headers.Contains(TextNormalizer.Normalize(line)))
            {
                continue;
            }

            line = Numbering.Replace(line, "").Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var meals = 1;
            var multiplier = Multiplier.Match(line);
            if (multiplier.Success &&
                int.TryParse(multiplier.Groups[1].Value, out var count) &&
                count <= 99)
            {
                if (count == 0)
                {
                    continue;
                }

                meals = count;
                line = line[..multiplier.Index].Trim();
            }

            foreach (var part in line.Split('/'))
            {
                var name = part.Trim();
                if (name.Length > 0)
                {
                    result.Add(new ParsedLine(name, meals));
                }
            }
        }

        return result;
    }
}
