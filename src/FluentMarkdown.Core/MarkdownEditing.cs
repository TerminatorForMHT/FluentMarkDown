using System.Text.RegularExpressions;

namespace FluentMarkdown.Core;

/// <summary>回车续写结果：ExitList 表示当前项为空、应清除行首前缀离开列表/引用；否则插入 Prefix。</summary>
public readonly record struct EnterContinuation(bool ExitList, string Prefix);

/// <summary>Markdown 块级编辑：列表续写、行缩进、标题切换。</summary>
public static partial class MarkdownEditing
{
    private static readonly Regex QuotePrefix = new(@"^(?<indent>[ \t]*)(?<quotes>(?:>[ \t]?)+)", RegexOptions.Compiled);
    private static readonly Regex UnorderedPrefix = new(@"^(?<indent>[ \t]*)(?<marker>[-*+])(?<spacing>[ \t]+)(?<task>\[[ xX]\][ \t]+)?", RegexOptions.Compiled);
    private static readonly Regex OrderedPrefix = new(@"^(?<indent>[ \t]*)(?<number>\d+)(?<delimiter>[.)])(?<spacing>[ \t]+)", RegexOptions.Compiled);
    private static readonly Regex HeadingPrefix = new(@"^(?<indent>[ \t]*)(?<hashes>#{1,6})(?<space>[ \t]+)", RegexOptions.Compiled);

    /// <summary>
    /// 在列表 / 任务 / 引用行内回车时计算续写前缀。普通行返回 null。
    /// </summary>
    public static EnterContinuation? ContinueOnEnter(string? line, int caretColumn)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        caretColumn = Math.Clamp(caretColumn, 0, line.Length);

        var quote = QuotePrefix.Match(line);
        if (quote.Success)
        {
            var quotePrefix = quote.Value;
            var afterQuote = line[quote.Length..];
            if (caretColumn < quote.Length)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(afterQuote))
            {
                return new EnterContinuation(true, string.Empty);
            }

            var nested = ContinueList(afterQuote, caretColumn - quote.Length, quotePrefix);
            return nested ?? new EnterContinuation(false, quotePrefix);
        }

        return ContinueList(line, caretColumn, string.Empty);
    }

    private static EnterContinuation? ContinueList(string line, int caretColumn, string prefix)
    {
        var unordered = UnorderedPrefix.Match(line);
        if (unordered.Success)
        {
            if (caretColumn < unordered.Length)
            {
                return null;
            }

            var content = line[unordered.Length..];
            if (string.IsNullOrWhiteSpace(content))
            {
                return new EnterContinuation(true, prefix);
            }

            var task = unordered.Groups["task"];
            var next = unordered.Groups["indent"].Value +
                       unordered.Groups["marker"].Value +
                       unordered.Groups["spacing"].Value +
                       (task.Success ? "[ ] " : string.Empty);
            return new EnterContinuation(false, prefix + next);
        }

        var ordered = OrderedPrefix.Match(line);
        if (ordered.Success)
        {
            if (caretColumn < ordered.Length)
            {
                return null;
            }

            var content = line[ordered.Length..];
            if (string.IsNullOrWhiteSpace(content))
            {
                return new EnterContinuation(true, prefix);
            }

            if (!int.TryParse(ordered.Groups["number"].Value, out var number) || number == int.MaxValue)
            {
                return null;
            }

            var next = ordered.Groups["indent"].Value +
                       (number + 1) +
                       ordered.Groups["delimiter"].Value +
                       ordered.Groups["spacing"].Value;
            return new EnterContinuation(false, prefix + next);
        }

        return null;
    }

    /// <summary>给多行文本的每个非空行前加缩进。</summary>
    public static string IndentLines(string block, string indent = "  ")
    {
        if (string.IsNullOrEmpty(block))
        {
            return block ?? string.Empty;
        }

        var lines = block.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length > 0)
            {
                lines[i] = indent + lines[i];
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>移除多行文本每行开头的一个制表符或最多 width 个空格。</summary>
    public static string OutdentLines(string block, int width = 2)
    {
        if (string.IsNullOrEmpty(block))
        {
            return block ?? string.Empty;
        }

        var lines = block.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith('\t'))
            {
                lines[i] = line[1..];
                continue;
            }

            var spaces = 0;
            while (spaces < width && spaces < line.Length && line[spaces] == ' ')
            {
                spaces++;
            }

            if (spaces > 0)
            {
                lines[i] = line[spaces..];
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>切换单行的标题级别：同级则去掉标题，否则设为指定级别（保留缩进）。</summary>
    public static string ToggleHeadingLine(string line, int level)
    {
        if (string.IsNullOrEmpty(line))
        {
            return line ?? string.Empty;
        }

        level = Math.Clamp(level, 1, 6);
        var match = HeadingPrefix.Match(line);
        if (match.Success)
        {
            var indent = match.Groups["indent"].Value;
            var rest = line[match.Length..];
            if (rest.Length == 0)
            {
                return line;
            }

            return match.Groups["hashes"].Length == level
                ? indent + rest
                : indent + new string('#', level) + " " + rest;
        }

        var i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
        {
            i++;
        }

        if (i == line.Length)
        {
            return line;
        }

        return line[..i] + new string('#', level) + " " + line[i..];
    }

    /// <summary>对多行文本逐行切换标题，空白行保持不变。</summary>
    public static string ToggleHeadingLines(string block, int level)
    {
        if (string.IsNullOrEmpty(block))
        {
            return block ?? string.Empty;
        }

        var lines = block.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
            {
                lines[i] = ToggleHeadingLine(lines[i], level);
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>把连续空白折叠为单个空格并去掉首尾空白，供链接文字使用。</summary>
    public static string CollapseLabel(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    /// <summary>
    /// 判断剪贴板文本是否为单个 URL：http/https/mailto/ftp 原样返回，www. 开头补 https://，
    /// 含空白、多行或不是 URL 时返回 null。
    /// </summary>
    public static string? NormalizePastedUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (trimmed.Length > 2048 || trimmed.Any(char.IsWhiteSpace))
        {
            return null;
        }

        foreach (var scheme in new[] { "http://", "https://", "mailto:", "ftp://" })
        {
            if (trimmed.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }
        }

        if (trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4)
        {
            return "https://" + trimmed;
        }

        return null;
    }

    /// <summary>把选中的文字与 URL 组合成 Markdown 行内链接 [label](url)。</summary>
    public static string FormatLink(string? label, string url)
    {
        var text = CollapseLabel(label);
        if (text.Length == 0)
        {
            return $"[{url}]({url})";
        }

        text = text.Replace("\\", "\\\\").Replace("]", "\\]");
        return $"[{text}]({url})";
    }
}
