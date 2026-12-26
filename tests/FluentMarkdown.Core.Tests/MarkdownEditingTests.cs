using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class MarkdownEditingTests
{
    [Fact]
    public void ContinueOnEnter_ContinuesUnorderedAndTaskLists()
    {
        var bullet = MarkdownEditing.ContinueOnEnter("- item", 6);
        Assert.NotNull(bullet);
        Assert.False(bullet!.Value.ExitList);
        Assert.Equal("- ", bullet.Value.Prefix);

        var task = MarkdownEditing.ContinueOnEnter("  * [x] done", 12);
        Assert.NotNull(task);
        Assert.False(task!.Value.ExitList);
        Assert.Equal("  * [ ] ", task.Value.Prefix);

        var empty = MarkdownEditing.ContinueOnEnter("- ", 2);
        Assert.NotNull(empty);
        Assert.True(empty!.Value.ExitList);
    }

    [Fact]
    public void ContinueOnEnter_ContinuesOrderedListsAndQuotes()
    {
        var ordered = MarkdownEditing.ContinueOnEnter("3) step", 7);
        Assert.Equal("4) ", ordered!.Value.Prefix);

        var quoted = MarkdownEditing.ContinueOnEnter("> hello", 7);
        Assert.Equal("> ", quoted!.Value.Prefix);

        var quotedList = MarkdownEditing.ContinueOnEnter("> - item", 8);
        Assert.Equal("> - ", quotedList!.Value.Prefix);

        var emptyQuote = MarkdownEditing.ContinueOnEnter("> ", 2);
        Assert.True(emptyQuote!.Value.ExitList);

        var plain = MarkdownEditing.ContinueOnEnter("plain text", 10);
        Assert.Null(plain);

        // 光标在列表前缀内部时不拦截，交给默认换行。
        Assert.Null(MarkdownEditing.ContinueOnEnter("- item", 1));
    }

    [Fact]
    public void IndentAndOutdentLines_HandleNonEmptyLines()
    {
        var block = "one\n\ntwo";
        Assert.Equal("  one\n\n  two", MarkdownEditing.IndentLines(block));
        Assert.Equal("one\n\ntwo", MarkdownEditing.OutdentLines("  one\n  \n  two"));

        var tabs = MarkdownEditing.OutdentLines("\tfoo\n    bar", 2);
        Assert.Equal("foo\n  bar", tabs);
    }

    [Fact]
    public void ToggleHeadingLines_SwitchesLevelAndRemoves()
    {
        Assert.Equal("## Title", MarkdownEditing.ToggleHeadingLine("Title", 2));
        Assert.Equal("Title", MarkdownEditing.ToggleHeadingLine("## Title", 2));
        Assert.Equal("### Title", MarkdownEditing.ToggleHeadingLine("## Title", 3));
        Assert.Equal("  # Indented", MarkdownEditing.ToggleHeadingLine("  Indented", 1));

        var block = MarkdownEditing.ToggleHeadingLines("a\n\nb", 2);
        Assert.Equal("## a\n\n## b", block);
    }

    [Fact]
    public void NormalizePastedUrl_AcceptsSingleUrlOnly()
    {
        Assert.Equal("https://example.com/a", MarkdownEditing.NormalizePastedUrl("  https://example.com/a  "));
        Assert.Equal("https://www.example.com", MarkdownEditing.NormalizePastedUrl("www.example.com"));
        Assert.Equal("mailto:hi@example.com", MarkdownEditing.NormalizePastedUrl("mailto:hi@example.com"));
        Assert.Null(MarkdownEditing.NormalizePastedUrl("just text"));
        Assert.Null(MarkdownEditing.NormalizePastedUrl("https://example.com two words"));
        Assert.Null(MarkdownEditing.NormalizePastedUrl("https://a.com\nhttps://b.com"));
    }

    [Fact]
    public void FormatLink_CollapsesLabelAndEscapesBrackets()
    {
        Assert.Equal("[链接 文字](https://example.com)", MarkdownEditing.FormatLink("  链接\n文字 ", "https://example.com"));
        Assert.Equal("[a\\]b](https://x.y)", MarkdownEditing.FormatLink("a]b", "https://x.y"));
        Assert.Equal("[https://x.y](https://x.y)", MarkdownEditing.FormatLink("  ", "https://x.y"));
    }
}
