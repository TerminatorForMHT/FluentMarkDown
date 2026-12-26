using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class TextSearchTests
{
    [Fact]
    public void FindAll_IsCaseInsensitiveByDefault_AndNonOverlapping()
    {
        var matches = TextSearch.FindAll("Alpha alpha ALPHA", "alpha");
        Assert.Equal(3, matches.Count);
        Assert.Equal(0, matches[0].Start);
        Assert.Equal(6, matches[1].Start);
        Assert.Equal(12, matches[2].Start);

        var overlapping = TextSearch.FindAll("aaaa", "aa");
        Assert.Equal(2, overlapping.Count);
        Assert.Equal(0, overlapping[0].Start);
        Assert.Equal(2, overlapping[1].Start);
    }

    [Fact]
    public void FindAll_RespectsMatchCase_AndEmptyQuery()
    {
        var matches = TextSearch.FindAll("Mark mark MARK", "Mark", matchCase: true);
        Assert.Single(matches);
        Assert.Equal(0, matches[0].Start);
        Assert.Empty(TextSearch.FindAll("abc", ""));
        Assert.Empty(TextSearch.FindAll(null, "a"));
    }

    [Fact]
    public void NextIndex_WrapsAroundInBothDirections()
    {
        var matches = TextSearch.FindAll("a b a b a", "a");
        // 偏移 0 / 4 / 8
        Assert.Equal(1, TextSearch.NextIndex(matches, 1));
        Assert.Equal(0, TextSearch.NextIndex(matches, 9));
        Assert.Equal(2, TextSearch.NextIndex(matches, 0, forward: false));
        Assert.Equal(0, TextSearch.NextIndex(matches, 4, forward: false));
        Assert.Equal(1, TextSearch.NextIndex(matches, 5, forward: false));
        Assert.Equal(-1, TextSearch.NextIndex(Array.Empty<TextSearch.TextMatch>(), 0));
    }

    [Fact]
    public void ReplaceAll_ReplacesEveryMatchAndCounts()
    {
        var result = TextSearch.ReplaceAll("cat Cat dog", "cat", "fox", matchCase: false, out var count);
        Assert.Equal(2, count);
        Assert.Equal("fox fox dog", result);

        var unchanged = TextSearch.ReplaceAll("cat", "cat", "fox", matchCase: true, out var zero);
        Assert.Equal("fox", unchanged);
        Assert.Equal(1, zero);

        Assert.Equal("abc", TextSearch.ReplaceAll("abc", "", "x", false, out var none));
        Assert.Equal(0, none);
    }
}
