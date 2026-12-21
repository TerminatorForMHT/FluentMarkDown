using System.Text;

namespace FluentMarkdown.Core.Tests;

public sealed class MarkdownFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fluentmd-tests-" + Guid.NewGuid().ToString("N"));

    public MarkdownFileTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // 清理临时目录失败不影响断言结果。
        }
    }

    [Fact]
    public void Read_PlainUtf8_NoBom()
    {
        var path = Path.Combine(_root, "plain.md");
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes("你好 world"));

        var (text, bom) = MarkdownFile.Read(path);

        Assert.Equal("你好 world", text);
        Assert.False(bom);
    }

    [Fact]
    public void Read_Utf8WithBom_StripsBomAndFlagsIt()
    {
        var path = Path.Combine(_root, "bom.md");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("内容")]);

        var (text, bom) = MarkdownFile.Read(path);

        Assert.Equal("内容", text);
        Assert.True(bom);
    }

    [Fact]
    public void Read_Utf16LittleEndian_Decodes()
    {
        var path = Path.Combine(_root, "u16le.md");
        File.WriteAllBytes(path, [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("abc")]);

        var (text, bom) = MarkdownFile.Read(path);

        Assert.Equal("abc", text);
        Assert.False(bom);
    }

    [Fact]
    public void Read_Utf16BigEndian_Decodes()
    {
        var path = Path.Combine(_root, "u16be.md");
        File.WriteAllBytes(path, [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("abc")]);

        var (text, bom) = MarkdownFile.Read(path);

        Assert.Equal("abc", text);
        Assert.False(bom);
    }

    [Fact]
    public void Write_WithBom_RoundTripsThroughRead()
    {
        var path = Path.Combine(_root, "nested", "doc.md");

        MarkdownFile.Write(path, "# 标题\n\n正文", bom: true);
        var (text, bom) = MarkdownFile.Read(path);

        Assert.True(File.Exists(path));
        Assert.Equal("# 标题\n\n正文", text);
        Assert.True(bom);
        Assert.Equal(0xEF, File.ReadAllBytes(path)[0]);
    }

    [Fact]
    public void Write_WithoutBom_RoundTripsThroughRead()
    {
        var path = Path.Combine(_root, "doc.md");

        MarkdownFile.Write(path, "hello", bom: false);
        var (text, bom) = MarkdownFile.Read(path);

        Assert.Equal("hello", text);
        Assert.False(bom);
        Assert.NotEqual(0xEF, File.ReadAllBytes(path)[0]);
    }

    [Fact]
    public void Write_OverwritesExistingFileAndLeavesNoTempFiles()
    {
        var path = Path.Combine(_root, "doc.md");
        MarkdownFile.Write(path, "first", bom: false);
        MarkdownFile.Write(path, "second", bom: true);

        var (text, bom) = MarkdownFile.Read(path);

        Assert.Equal("second", text);
        Assert.True(bom);
        Assert.Equal(new[] { "doc.md" }, Directory.GetFiles(_root).Select(Path.GetFileName));
    }
}
