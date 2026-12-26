namespace FluentMarkdown.Core.Tests;

public class MarkdownHtmlTests
{
    [Fact]
    public void ToBody_RendersHeadingsAndEmphasis()
    {
        var html = MarkdownHtml.ToBody("# Title\n\n**bold** *italic*");

        Assert.Contains(">Title</h1>", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<em>italic</em>", html);
    }

    [Fact]
    public void ToBody_EscapesRawHtml()
    {
        var html = MarkdownHtml.ToBody("<script>alert(1)</script>\n\ntext");

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void ToBody_NullInput_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, MarkdownHtml.ToBody(null!));
    }

    [Theory]
    [InlineData("> **提示** 记得先备份。", "callout-tip")]
    [InlineData("> **注意**：这里有坑。", "callout-note")]
    [InlineData("> **警告** 危险操作。", "callout-warning")]
    [InlineData("> **重要** 必读。", "callout-important")]
    [InlineData("> **tip** english label.", "callout-tip")]
    [InlineData("> **note** english label.", "callout-note")]
    [InlineData("> **CAUTION** 大声一点。", "callout-warning")]
    public void ToBody_ConvertsCalloutBlockquotes(string markdown, string expectedClass)
    {
        var html = MarkdownHtml.ToBody(markdown);

        Assert.Contains("class=\"callout " + expectedClass + "\"", html);
        Assert.Contains("class=\"callout-body\"", html);
        Assert.Contains("<svg", html);
        Assert.DoesNotContain("<blockquote>", html);
        Assert.DoesNotContain("<strong>", html);
    }

    [Fact]
    public void ToBody_PlainBlockquote_StaysBlockquote()
    {
        var html = MarkdownHtml.ToBody("> 只是一段普通引用。");

        Assert.Contains("<blockquote>", html);
        Assert.DoesNotContain("callout", html);
    }

    [Fact]
    public void ToBody_UnknownLabel_StaysBlockquote()
    {
        var html = MarkdownHtml.ToBody("> **未知标签** 不是提示块。");

        Assert.Contains("<blockquote>", html);
        Assert.DoesNotContain("callout", html);
    }

    [Fact]
    public void ToBody_CalloutKeepsBodyContent()
    {
        var html = MarkdownHtml.ToBody("> **提示** 第一句，带 `code`。\n>\n> 第二段。");

        Assert.Contains("第一句，带 <code>code</code>。", html);
        Assert.Contains("<p>第二段。</p>", html);
    }

    [Fact]
    public void ToBody_NestedBlockquote_IsNotConverted()
    {
        var html = MarkdownHtml.ToBody("> **提示** 外层\n>\n> > 内层引用");

        Assert.Contains("<blockquote>", html);
        Assert.DoesNotContain("callout-tip", html);
    }

    [Fact]
    public void ToBody_RendersTaskListCheckboxes()
    {
        var html = MarkdownHtml.ToBody("- [ ] todo\n- [x] done");

        Assert.Contains("contains-task-list", html);
        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("checked", html);
    }
}
