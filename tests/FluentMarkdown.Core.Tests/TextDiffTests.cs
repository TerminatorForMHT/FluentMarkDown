namespace FluentMarkdown.Core.Tests;

public class TextDiffTests
{
    [Fact]
    public void Compute_IdenticalText_IsAllSame()
    {
        var diff = TextDiff.Compute("a\nb\nc", "a\nb\nc");

        Assert.Equal(3, diff.Count);
        Assert.All(diff, line => Assert.Equal(DiffKind.Same, line.Kind));
        Assert.Equal(0, TextDiff.CountChanged(diff));
    }

    [Fact]
    public void Compute_DetectsAddedAndRemovedLines()
    {
        var diff = TextDiff.Compute("a\nb\nc", "a\nx\nc");

        Assert.Contains(new DiffLine(DiffKind.Same, "a"), diff);
        Assert.Contains(new DiffLine(DiffKind.Same, "c"), diff);
        Assert.Contains(new DiffLine(DiffKind.Removed, "b"), diff);
        Assert.Contains(new DiffLine(DiffKind.Added, "x"), diff);
        Assert.Equal(2, TextDiff.CountChanged(diff));
    }

    [Fact]
    public void Compute_EmptyToContent_RemovesBlankLineAndAddsContent()
    {
        // 空文本按含一个空行处理：先移除空行，再逐行新增。
        var diff = TextDiff.Compute("", "one\ntwo");

        Assert.Equal(new[] { "", "one", "two" }, diff.Select(line => line.Text));
        Assert.Equal(DiffKind.Removed, diff[0].Kind);
        Assert.Equal(DiffKind.Added, diff[1].Kind);
        Assert.Equal(DiffKind.Added, diff[2].Kind);
    }

    [Fact]
    public void Compute_ContentToEmpty_RemovesContentAndAddsBlankLine()
    {
        var diff = TextDiff.Compute("one\ntwo", "");

        Assert.Equal(DiffKind.Removed, diff[0].Kind);
        Assert.Equal(DiffKind.Removed, diff[1].Kind);
        Assert.Equal(DiffKind.Added, diff[2].Kind);
        Assert.Equal("", diff[2].Text);
    }

    [Fact]
    public void Compute_NormalizesLineEndings()
    {
        var diff = TextDiff.Compute("a\r\nb\r\nc", "a\nb\nc");

        Assert.Equal(0, TextDiff.CountChanged(diff));
    }

    [Fact]
    public void Compute_ReconstructsBothSides()
    {
        const string oldText = "alpha\nbeta\ngamma\ndelta";
        const string newText = "alpha\nbeta changed\ngamma\nepsilon\ndelta";
        var diff = TextDiff.Compute(oldText, newText);

        var oldSide = string.Join("\n", diff.Where(l => l.Kind != DiffKind.Added).Select(l => l.Text));
        var newSide = string.Join("\n", diff.Where(l => l.Kind != DiffKind.Removed).Select(l => l.Text));

        Assert.Equal(oldText, oldSide);
        Assert.Equal(newText, newSide);
    }

    [Fact]
    public void Compute_HugeInput_DegradesToReplaceWithoutThrowing()
    {
        var oldLines = Enumerable.Range(0, 600).Select(i => $"old {i}");
        var newLines = Enumerable.Range(0, 600).Select(i => $"new {i}");
        var diff = TextDiff.Compute(string.Join("\n", oldLines), string.Join("\n", newLines));

        var removed = diff.Where(l => l.Kind == DiffKind.Removed).ToList();
        var added = diff.Where(l => l.Kind == DiffKind.Added).ToList();
        Assert.Equal(600, removed.Count);
        Assert.Equal(600, added.Count);
        Assert.DoesNotContain(diff, l => l.Kind == DiffKind.Same);
    }
}
