using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class MarkdownTocTests
{
    [Fact]
    public void Parse_ExtractsAtxHeadingsAndSkipsFences()
    {
        var markdown = "# 标题\n\n正文\n\n```md\n# 注释里的井号行\n```\n\n## 子标题 ##\n####### 七级不算\n#没有空格\n";

        var headings = MarkdownToc.Parse(markdown);

        Assert.Equal(2, headings.Count);
        Assert.Equal(("标题", 1, 0), (headings[0].Title, headings[0].Level, headings[0].Line));
        Assert.Equal(("子标题", 2, 8), (headings[1].Title, headings[1].Level, headings[1].Line));
    }

    [Fact]
    public void Parse_StripsInlineFormatting()
    {
        var headings = MarkdownToc.Parse("## **重点** 与 `code` 和 [链接](https://example.com)\n");

        Assert.Single(headings);
        Assert.Equal("重点 与 code 和 链接", headings[0].Title);
    }

    [Fact]
    public void Parse_DeduplicatesSlugs()
    {
        var headings = MarkdownToc.Parse("# Intro\n# Intro\n# Intro\n");

        Assert.Equal(["intro", "intro-1", "intro-2"], headings.Select(item => item.Slug).ToArray());
    }

    [Fact]
    public void Slugify_MatchesMarkdigHeadingIds()
    {
        var cases = new[]
        {
            "# Hello World!",
            "# 你好 世界",
            "## **重点** 内容",
            "### `code` & more",
            "# Intro\n# Intro",
        };

        foreach (var markdown in cases)
        {
            var headings = MarkdownToc.Parse(markdown);
            var html = MarkdownHtml.ToBody(markdown);
            foreach (var heading in headings)
            {
                Assert.Contains($"id=\"{heading.Slug}\"", html);
            }
        }
    }

    [Fact]
    public void Build_IndentsNestedHeadings()
    {
        var toc = MarkdownToc.Build("# 一\n## 二\n### 三\n# 四");

        Assert.Equal(
            "- [一](#一)\n  - [二](#二)\n    - [三](#三)\n- [四](#四)",
            toc);
    }

    [Fact]
    public void Build_WithoutHeadings_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, MarkdownToc.Build("just text"));
        Assert.Equal(string.Empty, MarkdownToc.Build(null));
    }
}
