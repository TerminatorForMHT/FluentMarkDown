namespace FluentMarkdown.Core.Tests;

public class WorkspaceScannerTests : IDisposable
{
    private readonly string _root;

    public WorkspaceScannerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "fmd_ws_" + Guid.NewGuid().ToString("N"));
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

    private void WriteFile(string relativePath, string content = "# test")
    {
        var full = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    [Fact]
    public void IsMarkdownFile_MatchesSupportedExtensions()
    {
        Assert.True(WorkspaceScanner.IsMarkdownFile("readme.md"));
        Assert.True(WorkspaceScanner.IsMarkdownFile("README.MARKDOWN"));
        Assert.True(WorkspaceScanner.IsMarkdownFile(Path.Combine("docs", "notes.txt")));
        Assert.False(WorkspaceScanner.IsMarkdownFile("Program.cs"));
        Assert.False(WorkspaceScanner.IsMarkdownFile("logo.png"));
        Assert.False(WorkspaceScanner.IsMarkdownFile("noext"));
    }

    [Fact]
    public void Scan_ReturnsDirectoriesFirstThenSortedFilesAndSkipsNoise()
    {
        WriteFile("readme.md");
        WriteFile("notes.txt");
        WriteFile("guides\\intro.md");
        WriteFile("guides\\deep\\more.markdown");
        WriteFile("guides\\pic.png");
        WriteFile("image.png");
        WriteFile("obj\\ignored.md");
        Directory.CreateDirectory(Path.Combine(_root, "empty"));

        var hidden = Path.Combine(_root, ".hidden");
        Directory.CreateDirectory(hidden);
        File.WriteAllText(Path.Combine(hidden, "secret.md"), "# secret");
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var entries = WorkspaceScanner.Scan(_root);

        Assert.Equal(
            ["guides", "deep", "more.markdown", "intro.md", "notes.txt", "readme.md"],
            entries.Select(entry => entry.Name).ToArray());
        Assert.Equal([0, 1, 2, 1, 0, 0], entries.Select(entry => entry.Depth).ToArray());
        Assert.Equal([true, true, false, false, false, false], entries.Select(entry => entry.IsDirectory).ToArray());
        Assert.Equal(Path.Combine("guides", "deep", "more.markdown"), entries[2].RelativePath);
        Assert.Equal(Path.Combine("guides", "intro.md"), entries[3].RelativePath);
    }

    [Fact]
    public void Scan_MissingRoot_ReturnsEmpty()
    {
        var entries = WorkspaceScanner.Scan(Path.Combine(_root, "does-not-exist"));

        Assert.Empty(entries);
    }

    [Fact]
    public void Scan_EmptyRoot_ReturnsEmpty()
    {
        Assert.Empty(WorkspaceScanner.Scan(_root));
    }

    [Fact]
    public void Scan_RespectsMaxEntries()
    {
        for (var i = 0; i < 6; i++)
        {
            WriteFile($"note{i}.md");
        }

        var entries = WorkspaceScanner.Scan(_root, maxEntries: 3);

        Assert.Equal(3, entries.Count);
    }

    [Fact]
    public void Scan_RespectsMaxDepth()
    {
        WriteFile("a\\rootfile.md");
        WriteFile("a\\b\\leaf.md");

        var entries = WorkspaceScanner.Scan(_root, maxDepth: 1);

        Assert.Equal(["a", "rootfile.md"], entries.Select(entry => entry.Name).ToArray());
        Assert.Equal([0, 1], entries.Select(entry => entry.Depth).ToArray());
    }

    [Fact]
    public void Scan_AllDirectoriesEmpty_ReturnsEmpty()
    {
        Directory.CreateDirectory(Path.Combine(_root, "docs", "nested"));
        WriteFile("docs\\nested\\image.png");

        Assert.Empty(WorkspaceScanner.Scan(_root));
    }
}
