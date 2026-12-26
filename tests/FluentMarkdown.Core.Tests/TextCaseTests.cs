using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class TextCaseTests
{
    [Fact]
    public void Convert_UpperAndLower_UseInvariantCase()
    {
        Assert.Equal("HELLO WORLD", TextCase.Convert("hello World", TextCaseMode.Upper));
        Assert.Equal("hello world", TextCase.Convert("HELLO World", TextCaseMode.Lower));
        Assert.Equal(string.Empty, TextCase.Convert(null, TextCaseMode.Upper));
    }

    [Fact]
    public void Convert_TitleCapitalizesWordsAndKeepsPunctuation()
    {
        Assert.Equal("Hello World", TextCase.Convert("hello WORLD", TextCaseMode.Title));
        Assert.Equal("Hello-World Foo", TextCase.Convert("hello-world foo", TextCaseMode.Title));
        Assert.Equal("Don't Stop", TextCase.Convert("don't stop", TextCaseMode.Title));
        Assert.Equal("中文 Title", TextCase.Convert("中文 title", TextCaseMode.Title));
    }
}
