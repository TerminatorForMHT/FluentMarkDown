using System.Text.RegularExpressions;

namespace FluentMarkdown.Core;

/// <summary>
/// 把预览 HTML 中指向本地文档目录的图片地址改写为 WebView2 虚拟主机 URL。
/// 预览把文档所在目录映射到虚拟域名，相对路径与目录内的绝对路径经校验后改写成
/// https://host/...，其余地址（http/data、协议相对、目录外路径）原样保留。
/// </summary>
public static partial class MarkdownImages
{
    [GeneratedRegex("""(<img\b[^>]*?\bsrc=")([^"]+)(")""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ImgSrcRegex();

    // 至少两个字符才算协议，避免把 Windows 盘符（如 C:\...）误判为 scheme。
    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.\-]+:")]
    private static partial Regex SchemeRegex();

    public static string RewriteLocalSources(string html, string virtualHostBase, string? documentDirectory)
    {
        if (string.IsNullOrEmpty(html) || string.IsNullOrEmpty(virtualHostBase) || string.IsNullOrWhiteSpace(documentDirectory))
        {
            return html ?? string.Empty;
        }

        string root;
        try
        {
            root = Path.GetFullPath(documentDirectory);
        }
        catch
        {
            return html;
        }

        if (!Directory.Exists(root))
        {
            return html;
        }

        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        var prefix = virtualHostBase.EndsWith('/') ? virtualHostBase : virtualHostBase + "/";

        return ImgSrcRegex().Replace(html, match =>
        {
            var rewritten = TryRewrite(match.Groups[2].Value, root, rootWithSeparator, prefix);
            return rewritten is null
                ? match.Value
                : match.Groups[1].Value + rewritten + match.Groups[3].Value;
        });
    }

    private static string? TryRewrite(string raw, string root, string rootWithSeparator, string prefix)
    {
        var src = raw.Trim();
        if (src.Length == 0 || src.StartsWith('#') || src.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        var suffixIndex = src.IndexOfAny(['?', '#']);
        var pathPart = suffixIndex >= 0 ? src[..suffixIndex] : src;
        var suffix = suffixIndex >= 0 ? src[suffixIndex..] : string.Empty;
        if (pathPart.Length == 0 || SchemeRegex().IsMatch(pathPart))
        {
            return null;
        }

        try
        {
            var decoded = Uri.UnescapeDataString(pathPart).Replace('\\', '/');
            var candidate = Path.GetFullPath(Path.IsPathRooted(decoded) ? decoded : Path.Combine(root, decoded));
            if (!candidate.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            {
                return null;
            }

            var relative = Path.GetRelativePath(root, candidate).Replace('\\', '/');
            var encoded = string.Join('/', relative.Split('/').Select(Uri.EscapeDataString));
            return prefix + encoded + suffix;
        }
        catch
        {
            // 非法路径（空字节、非法字符等）保持原地址。
            return null;
        }
    }
}
