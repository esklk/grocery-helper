using GroceryHelper.Core.Parsing;

namespace GroceryHelper.Core.Tests.Core;

public class TextNormalizerTests
{
    [Fact]
    public void Lowercases_trims_and_strips_punctuation()
        => Assert.Equal("паэлья с курицей", TextNormalizer.Normalize("  Паэлья,  с КУРИЦЕЙ! "));

    [Fact]
    public void Replaces_yo_with_ye()
        => Assert.Equal("солено лосось", TextNormalizer.Normalize("Солёно Лосось"));

    [Fact]
    public void Keeps_digits()
        => Assert.Equal("пицца 4 сыра", TextNormalizer.Normalize("Пицца 4 сыра"));

    [Fact]
    public void Empty_and_punctuation_only_give_empty_string()
    {
        Assert.Equal("", TextNormalizer.Normalize("   "));
        Assert.Equal("", TextNormalizer.Normalize("-.,"));
    }
}
