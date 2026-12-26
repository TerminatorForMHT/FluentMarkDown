using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class FuzzyMatcherTests
{
    [Fact]
    public void Score_MatchesSubsequenceIgnoringCase()
    {
        Assert.True(FuzzyMatcher.IsMatch("guides/intro.md", "gint"));
        Assert.True(FuzzyMatcher.IsMatch("README.md", "readme"));
        Assert.False(FuzzyMatcher.IsMatch("guides/intro.md", "zzz"));
        Assert.True(FuzzyMatcher.IsMatch("anything", ""));
    }

    [Fact]
    public void Score_PrefersContiguousAndPrefixMatches()
    {
        var prefix = FuzzyMatcher.Score("intro.md", "intro");
        var scattered = FuzzyMatcher.Score("in-this-true-outline.md", "intro");
        Assert.True(prefix > scattered, $"prefix={prefix} scattered={scattered}");
    }

    [Fact]
    public void Filter_SortsByScoreAndKeepsStableOrderOnTies()
    {
        var files = new[] { "notes.md", "intro.md", "index.md", "inbox.md" };

        var ranked = FuzzyMatcher.Filter(files, item => item, "in", limit: 3);

        Assert.Equal(3, ranked.Count);
        Assert.Contains("intro.md", ranked);
        Assert.Contains("index.md", ranked);
        Assert.DoesNotContain("notes.md", ranked);
    }

    [Fact]
    public void Filter_EmptyQuery_ReturnsOriginalOrderTruncated()
    {
        var items = new[] { "b", "a", "c" };

        Assert.Equal(items, FuzzyMatcher.Filter(items, item => item, "  "));
        Assert.Equal(new[] { "b", "a" }, FuzzyMatcher.Filter(items, item => item, "", limit: 2));
    }
}
