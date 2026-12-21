namespace FluentMarkdown.Core.Tests;

public class TextStatsTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("hello world", 2)]
    [InlineData("你好世界", 4)]
    [InlineData("你好，世界！", 4)]
    [InlineData("Hello 你好 world", 4)]
    [InlineData("one-two three_four", 4)]
    public void CountWords_CountsCjkPerCharAndLatinPerWord(string? text, int expected)
    {
        Assert.Equal(expected, TextStats.CountWords(text!));
    }

    [Fact]
    public void CountWords_IgnoresPunctuationAndSymbols()
    {
        Assert.Equal(0, TextStats.CountWords("，。！？——…（）【】"));
        Assert.Equal(2, TextStats.CountWords("a, b."));
    }

    [Fact]
    public void CountCharacters_IncludesSpacesButSkipsCarriageReturns()
    {
        Assert.Equal(4, TextStats.CountCharacters("a b\r\n"));
        Assert.Equal(4, TextStats.CountCharacters("a b\n"));
    }

    [Fact]
    public void CountCharacters_ExcludesWhitespaceWhenRequested()
    {
        Assert.Equal(2, TextStats.CountCharacters("a b\r\n", includeSpaces: false));
        Assert.Equal(0, TextStats.CountCharacters("   \t\r\n", includeSpaces: false));
    }

    [Fact]
    public void CountCharacters_HandlesEmpty()
    {
        Assert.Equal(0, TextStats.CountCharacters(null!));
        Assert.Equal(0, TextStats.CountCharacters(""));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   \n\n  ", 0)]
    [InlineData("one paragraph", 1)]
    [InlineData("line one\nline two", 1)]
    [InlineData("para one\n\npara two", 2)]
    [InlineData("para one\r\npara one continues\r\n\r\npara two\r\n", 2)]
    [InlineData("a\n\n\n\nb\n  \nc", 3)]
    public void CountParagraphs_SeparatedByBlankLines(string? text, int expected)
    {
        Assert.Equal(expected, TextStats.CountParagraphs(text!));
    }
}
