using System.Text;
using System.Text.RegularExpressions;
using Markdig.Helpers;

namespace FluentMarkdown.Core;

/// <summary>文档中的一个标题：Level 1–6，Line 为 0 起始行号，Slug 与预览 HTML 的标题 id 一致。</summary>
public sealed record TocHeading(int Level, string Title, int Line, string Slug);

/// <summary>
/// 目录（TOC）生成：解析 ATX 标题（跳过围栏代码块），清洗行内标记，
/// 生成与 Markdig GitHub 自动标识一致的锚点，并输出可插入文档的嵌套链接列表。
/// </summary>
public static partial class MarkdownToc
{
    private static readonly Regex ClosingHashes = new(@"\s+#+\s*$", RegexOptions.Compiled);
    private static readonly Regex ImagePattern = new(@"!\[([^\]]*)\]\([^)]*\)", RegexOptions.Compiled);
    private static readonly Regex LinkPattern = new(@"\[([^\]]*)\]\([^)]*\)", RegexOptions.Compiled);
    private static readonly Regex HtmlTagPattern = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex EmphasisEdgePattern = new(@"(?<!\w)[*_]|[*_](?!\w)", RegexOptions.Compiled);
    private static readonly Regex EscapePattern = new(@"\\([\\`*_{}\[\]()#+\-.!])", RegexOptions.Compiled);
    private static readonly Regex WhitespacePattern = new(@"\s+", RegexOptions.Compiled);

    /// <summary>解析文档标题列表，重复标题按 -1、-2 后缀区分。</summary>
    public static IReadOnlyList<TocHeading> Parse(string? markdown)
    {
        var headings = new List<TocHeading>();
        if (string.IsNullOrEmpty(markdown))
        {
            return headings;
        }

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var fenceChar = '\0';
        var fenceLength = 0;
        var slugCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmedStart = line.TrimStart();

            if (fenceChar != '\0')
            {
                if (IsFenceClose(trimmedStart, fenceChar, fenceLength))
                {
                    fenceChar = '\0';
                    fenceLength = 0;
                }

                continue;
            }

            if (trimmedStart.StartsWith("```", StringComparison.Ordinal) ||
                trimmedStart.StartsWith("~~~", StringComparison.Ordinal))
            {
                fenceChar = trimmedStart[0];
                fenceLength = 0;
                while (fenceLength < trimmedStart.Length && trimmedStart[fenceLength] == fenceChar)
                {
                    fenceLength++;
                }

                continue;
            }

            // ATX 标题：最多 3 个前导空格，1–6 个 #，后跟空白。
            var indent = 0;
            while (indent < line.Length && indent <= 3 && line[indent] == ' ')
            {
                indent++;
            }

            if (indent > 3 || indent >= line.Length)
            {
                continue;
            }

            var cursor = indent;
            var hashes = 0;
            while (cursor < line.Length && hashes < 7 && line[cursor] == '#')
            {
                hashes++;
                cursor++;
            }

            if (hashes is < 1 or > 6 || cursor >= line.Length || (line[cursor] != ' ' && line[cursor] != '\t'))
            {
                continue;
            }

            var title = CleanTitle(line[cursor..]);
            if (title.Length == 0)
            {
                continue;
            }

            var baseSlug = Slugify(title);
            if (baseSlug.Length == 0)
            {
                baseSlug = "section";
            }

            string slug;
            if (slugCounts.TryGetValue(baseSlug, out var used))
            {
                slug = baseSlug + "-" + used;
                slugCounts[baseSlug] = used + 1;
            }
            else
            {
                slug = baseSlug;
                slugCounts[baseSlug] = 1;
            }

            headings.Add(new TocHeading(hashes, title, i, slug));
        }

        return headings;
    }

    /// <summary>把标题转换为 GitHub 风格的锚点（保留中文，小写，空格转连字符，去标点）。</summary>
    public static string Slugify(string? title)
    {
        var plain = CleanTitle(title ?? string.Empty);
        if (plain.Length == 0)
        {
            return string.Empty;
        }

        return LinkHelper.UrilizeAsGfm(plain).Trim('-');
    }

    /// <summary>生成按层级缩进的 Markdown 任务列表式目录；没有标题时返回空字符串。</summary>
    public static string Build(string? markdown)
    {
        var headings = Parse(markdown);
        if (headings.Count == 0)
        {
            return string.Empty;
        }

        var minLevel = headings.Min(item => item.Level);
        var builder = new StringBuilder();
        foreach (var heading in headings)
        {
            if (builder.Length > 0)
            {
                builder.Append('\n');
            }

            builder.Append(' ', Math.Max(0, (heading.Level - minLevel) * 2));
            builder.Append("- [").Append(EscapeLabel(heading.Title)).Append("](#").Append(heading.Slug).Append(')');
        }

        return builder.ToString();
    }

    /// <summary>去掉标题里的行内标记（强调、行内代码、链接、HTML 标签等），返回纯文字。</summary>
    private static string CleanTitle(string raw)
    {
        var text = raw.Trim();
        text = ClosingHashes.Replace(text, string.Empty);
        text = ImagePattern.Replace(text, "$1");
        text = LinkPattern.Replace(text, "$1");
        text = HtmlTagPattern.Replace(text, string.Empty);
        text = WhitespacePattern.Replace(text, " ").Trim();
        text = text.Replace("`", string.Empty).Replace("**", string.Empty).Replace("__", string.Empty).Replace("~~", string.Empty);
        text = EmphasisEdgePattern.Replace(text, string.Empty);
        text = EscapePattern.Replace(text, "$1");
        return WhitespacePattern.Replace(text, " ").Trim();
    }

    private static string EscapeLabel(string title) =>
        title.Replace("\\", "\\\\").Replace("[", "\\[").Replace("]", "\\]");

    private static bool IsFenceClose(string trimmed, char fenceChar, int fenceLength)
    {
        if (trimmed.Length < fenceLength || trimmed[0] != fenceChar)
        {
            return false;
        }

        var run = 0;
        while (run < trimmed.Length && trimmed[run] == fenceChar)
        {
            run++;
        }

        return run >= fenceLength && string.IsNullOrWhiteSpace(trimmed[run..]);
    }
}
