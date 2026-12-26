using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class MarkdownTableTests
{
    [Fact]
    public void Format_AlignsColumnsAndKeepsAlignmentMarkers()
    {
        var table = "| Name | Age | City |\n|:---|:---:|---:|\n| Alice | 30 | Beijing |\n| Bob | 7 | Shanghai |";

        var formatted = MarkdownTable.Format(table);

        Assert.Equal(
            "| Name  | Age |     City |\n" +
            "| :---- | :-: | -------: |\n" +
            "| Alice | 30  |  Beijing |\n" +
            "| Bob   |  7  | Shanghai |",
            formatted);
    }

    [Fact]
    public void Format_PadsMissingCellsAndShortRows()
    {
        var formatted = MarkdownTable.Format("| a | b |\n|---|---|\n| 1 |");

        Assert.Equal("| a   | b   |\n| --- | --- |\n| 1   |     |", formatted);
    }

    [Fact]
    public void Format_CountsWideCharactersAsTwoColumns()
    {
        var formatted = MarkdownTable.Format("| 名称 | x |\n| --- | --- |\n| ab | 1 |");

        Assert.Equal("| 名称 | x   |\n| ---- | --- |\n| ab   | 1   |", formatted);
    }

    [Fact]
    public void FindTableAt_DetectsContainingBlock()
    {
        var text = "intro\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\nafter";
        var tableStart = text.IndexOf('|');

        var range = MarkdownTable.FindTableAt(text, tableStart + 8);

        Assert.NotNull(range);
        Assert.Equal(2, range!.Value.StartLine);
        Assert.Equal(4, range.Value.EndLine);
        Assert.Equal(2, MarkdownTable.FindTableAt(text, tableStart)!.Value.StartLine);
    }

    [Fact]
    public void FindTableAt_SeparatorLineCaret_StillFindsTable()
    {
        var text = "| a | b |\n|---|---|\n| 1 | 2 |";
        var separatorCaret = text.IndexOf("---");

        var range = MarkdownTable.FindTableAt(text, separatorCaret);

        Assert.NotNull(range);
        Assert.Equal((0, 2), range!.Value);
    }

    [Fact]
    public void FindTableAt_NotATable_ReturnsNull()
    {
        Assert.Null(MarkdownTable.FindTableAt("a | b\nc | d", 0));
        Assert.Null(MarkdownTable.FindTableAt("plain text", 3));
    }

    [Fact]
    public void TryFormatSelection_ReturnsSpanAndSkipsAlreadyFormatted()
    {
        var text = "before\n\n|a|b|\n|-|-|\n|1|2|\n\nafter";
        var start = text.IndexOf("|a|");
        var end = text.IndexOf("\n\nafter");

        Assert.True(MarkdownTable.TryFormatSelection(text, start + 1, start + 1, out var span));
        Assert.Equal(start, span.Start);
        Assert.Equal(end, span.End);
        Assert.Equal("| a   | b   |\n| --- | --- |\n| 1   | 2   |", span.Replacement);

        var formatted = text[..span.Start] + span.Replacement + text[span.End..];
        Assert.False(MarkdownTable.TryFormatSelection(formatted, start + 1, start + 1, out _));
    }
}
