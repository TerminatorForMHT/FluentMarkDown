namespace FluentMarkdown.Core.Tests;

public sealed class MarkdownImagesTests : IDisposable
{
    private const string Host = "https://fmd.local/";

    private readonly string _root;
    private readonly string _notes;

    public MarkdownImagesTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "fmd-images-" + Guid.NewGuid().ToString("N"));
        _notes = Path.Combine(_root, "笔记");
        Directory.CreateDirectory(Path.Combine(_notes, "img"));
        File.WriteAllText(Path.Combine(_notes, "img", "图 1.png"), "x");
        File.WriteAllText(Path.Combine(_notes, "local.png"), "x");
        File.WriteAllText(Path.Combine(_root, "top.png"), "x");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // 清理临时目录失败不影响测试结果。
        }
    }

    [Fact]
    public void RewriteLocalSources_RewritesRelativeImageWithEncoding()
    {
        var html = MarkdownHtml.ToBody("![示例](img/%E5%9B%BE%201.png)");

        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Contains("src=\"https://fmd.local/img/%E5%9B%BE%201.png\"", result);
    }

    [Fact]
    public void RewriteLocalSources_KeepsQueryAndFragmentSuffix()
    {
        var html = "<p><img src=\"local.png?v=1&amp;x=2#frag\" alt=\"a\" /></p>";

        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Contains("src=\"https://fmd.local/local.png?v=1&amp;x=2#frag\"", result);
    }

    [Fact]
    public void RewriteLocalSources_RejectsParentDirectoryThatEscapesDocumentRoot()
    {
        var html = "<img src=\"../top.png\">";

        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Equal(html, result);
    }

    [Fact]
    public void RewriteLocalSources_NormalizesNestedRelativeSegmentsInsideDocumentRoot()
    {
        var html = "<img src=\"img/../local.png\">";

        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Contains("src=\"https://fmd.local/local.png\"", result);
    }

    [Fact]
    public void RewriteLocalSources_NormalizesVirtualHostBaseWithoutTrailingSlash()
    {
        var html = "<img src=\"local.png\">";

        var result = MarkdownImages.RewriteLocalSources(html, "https://example.test", _notes);

        Assert.Contains("src=\"https://example.test/local.png\"", result);
    }

    [Theory]
    [InlineData("https://example.com/a.png")]
    [InlineData("http://example.com/a.png")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("file:///C:/temp/a.png")]
    [InlineData("//cdn.example.com/a.png")]
    [InlineData("../../outside.png")]
    public void RewriteLocalSources_LeavesUnmappableSourcesUntouched(string src)
    {
        var html = $"<img src=\"{src}\">";

        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Equal(html, result);
    }

    [Fact]
    public void RewriteLocalSources_RejectsAbsolutePathOutsideDocumentRoot()
    {
        var outside = Path.Combine(Path.GetTempPath(), "outside.png");
        File.WriteAllText(outside, "x");
        try
        {
            var html = $"<img src=\"{outside.Replace('\\', '/')}\">";

            var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

            Assert.Equal(html, result);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void RewriteLocalSources_RewritesAbsolutePathInsideDocumentRoot()
    {
        var absolute = Path.Combine(_notes, "img", "图 1.png");
        var html = $"<img src=\"{absolute.Replace('\\', '/')}\">";

        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Contains("src=\"https://fmd.local/img/%E5%9B%BE%201.png\"", result);
    }

    [Theory]
    [InlineData("<img src=\"missing.png\">")]
    [InlineData("<img src=\"\">")]
    [InlineData("<img src=\"#anchor\">")]
    public void RewriteLocalSources_LeavesMissingOrEmptySourcesUntouched(string html)
    {
        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Equal(html, result);
    }

    [Fact]
    public void RewriteLocalSources_OnlyRewritesImageSourceAttributes()
    {
        var html = "<a href=\"local.png\">link</a><img alt=\"local.png\" src=\"local.png\">";

        var result = MarkdownImages.RewriteLocalSources(html, Host, _notes);

        Assert.Contains("href=\"local.png\"", result);
        Assert.Contains("alt=\"local.png\"", result);
        Assert.Contains("src=\"https://fmd.local/local.png\"", result);
    }

    [Fact]
    public void RewriteLocalSources_WithoutDocumentDirectory_ReturnsInput()
    {
        var html = "<img src=\"local.png\">";

        Assert.Equal(html, MarkdownImages.RewriteLocalSources(html, Host, null));
        Assert.Equal(html, MarkdownImages.RewriteLocalSources(html, Host, string.Empty));
    }
}
