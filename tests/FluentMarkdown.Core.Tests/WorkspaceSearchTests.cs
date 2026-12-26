using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class WorkspaceSearchTests : IDisposable
{
    private readonly string _root;

    public WorkspaceSearchTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "fmd_search_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // 临时目录清理失败不影响测试结果。
        }
    }

    private void WriteFile(string relativePath, string content)
    {
        var full = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    [Fact]
    public void Search_FindsHitsAcrossWorkspaceWithLineAndColumn()
    {
        WriteFile("readme.md", "Alpha beta\nsecond alpha line\n");
        WriteFile("docs\\guide.md", "no match here\nALPHA again\n");
        WriteFile("docs\\image.png", "alpha");

        var outcome = WorkspaceSearch.Search(_root, "alpha");

        Assert.Equal(2, outcome.FilesScanned);
        Assert.Equal(2, outcome.FilesMatched);
        Assert.Equal(3, outcome.Hits.Count);
        Assert.False(outcome.Truncated);

        // WorkspaceScanner 先扫描子目录再扫描根目录文件，命中顺序与之一致。
        var first = outcome.Hits[0];
        Assert.Equal(Path.Combine("docs", "guide.md"), first.RelativePath);
        Assert.Equal(2, first.Line);
        Assert.Equal(1, first.Column);
        Assert.Equal("ALPHA again", first.Snippet);

        var second = outcome.Hits[1];
        Assert.Equal("readme.md", second.RelativePath);
        Assert.Equal(1, second.Line);
        Assert.Equal(1, second.Column);
        Assert.Equal("Alpha beta", second.Snippet);
        Assert.Equal(0, second.Offset);
        Assert.Equal(5, second.Length);

        var third = outcome.Hits[2];
        Assert.Equal("readme.md", third.RelativePath);
        Assert.Equal(2, third.Line);
        Assert.Equal(8, third.Column);
        Assert.Equal("second alpha line", third.Snippet);
    }

    [Fact]
    public void Search_MatchCase_FiltersDifferently()
    {
        WriteFile("a.md", "Alpha\nalpha");

        var insensitive = WorkspaceSearch.Search(_root, "Alpha");
        var sensitive = WorkspaceSearch.Search(_root, "Alpha", matchCase: true);

        Assert.Equal(2, insensitive.Hits.Count);
        Assert.Single(sensitive.Hits);
        Assert.Equal(1, sensitive.Hits[0].Line);
    }

    [Fact]
    public void Search_RespectsMaxHitsAndMarksTruncated()
    {
        WriteFile("a.md", "x x x x\nx x");

        var outcome = WorkspaceSearch.Search(_root, "x", maxHits: 3);

        Assert.Equal(3, outcome.Hits.Count);
        Assert.True(outcome.Truncated);
    }

    [Fact]
    public void Search_EmptyQueryOrMissingRoot_ReturnsEmpty()
    {
        Assert.Empty(WorkspaceSearch.Search(_root, "  ").Hits);
        Assert.Empty(WorkspaceSearch.Search(Path.Combine(_root, "missing"), "x").Hits);
    }

    [Fact]
    public void SearchText_FindsMultipleMatchesOnOneLine()
    {
        var outcome = WorkspaceSearch.SearchText("one two one\none", "one", string.Empty, "doc.md");

        Assert.Equal(1, outcome.FilesScanned);
        Assert.Equal(1, outcome.FilesMatched);
        Assert.Equal(3, outcome.Hits.Count);
        Assert.Equal([1, 9, 1], outcome.Hits.Select(hit => hit.Column).ToArray());
        Assert.Equal([1, 1, 2], outcome.Hits.Select(hit => hit.Line).ToArray());
        Assert.Equal("doc.md", outcome.Hits[0].RelativePath);
    }
}
