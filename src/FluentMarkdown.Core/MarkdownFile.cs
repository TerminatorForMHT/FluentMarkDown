using System.Text;

namespace FluentMarkdown.Core;

/// <summary>Markdown 文件读写：识别 BOM，写入时先落临时文件再原子替换。</summary>
public static class MarkdownFile
{
    public static (string Text, bool Bom) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), true);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), false);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), false);
        }

        return (new UTF8Encoding(false).GetString(bytes), false);
    }

    public static void Write(string path, string text, bool bom)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = Path.Combine(
            directory ?? ".",
            $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");

        var encoding = bom ? new UTF8Encoding(true) : new UTF8Encoding(false);

        try
        {
            File.WriteAllText(temp, text, encoding);
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                    // 临时文件清理失败不影响已完成的原子替换。
                }
            }
        }
    }
}
