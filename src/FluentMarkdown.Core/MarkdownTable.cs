using System.Text;

namespace FluentMarkdown.Core;

/// <summary>格式化结果：把 [Start, End) 区间替换为 Replacement。</summary>
public sealed record TableSpan(int Start, int End, string Replacement);

/// <summary>
/// Markdown 管道表格格式化：按显示宽度（中文等全角字符按 2 列）对齐各列，
/// 保留 :--- / :---: / ---: 对齐标记，并补齐缺失单元格。
/// </summary>
public static class MarkdownTable
{
    private enum ColumnAlign
    {
        None,
        Left,
        Right,
        Center,
    }

    private readonly record struct LineInfo(string Text, int Start, int ContentEnd);

    /// <summary>把整段表格文本格式化为对齐后的版本（换行使用 \n）。</summary>
    public static string Format(string? table) => FormatBlock(table ?? string.Empty, "\n");

    /// <summary>定位光标所在（或选区开头所在）的表格块；不在表格内返回 null。</summary>
    public static (int StartLine, int EndLine)? FindTableAt(string? markdown, int caret)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return null;
        }

        var lines = SplitLines(markdown);
        if (lines.Count < 2)
        {
            return null;
        }

        caret = Math.Clamp(caret, 0, markdown.Length);
        var index = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (caret >= lines[i].Start && caret <= lines[i].ContentEnd)
            {
                index = i;
                break;
            }

            if (i == lines.Count - 1)
            {
                index = i;
            }
        }

        if (!LooksLikeRow(lines[index].Text))
        {
            return null;
        }

        var start = index;
        while (start > 0 && LooksLikeRow(lines[start - 1].Text))
        {
            start--;
        }

        var end = index;
        while (end + 1 < lines.Count && LooksLikeRow(lines[end + 1].Text))
        {
            end++;
        }

        if (end - start < 1 || !IsSeparatorRow(lines[start + 1].Text))
        {
            return null;
        }

        return (start, end);
    }

    /// <summary>格式化选区所在的表格块；不在表格内或格式化后无变化时返回 false。</summary>
    public static bool TryFormatSelection(string? markdown, int selectionStart, int selectionEnd, out TableSpan span)
    {
        span = null!;
        if (string.IsNullOrEmpty(markdown))
        {
            return false;
        }

        var anchor = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, markdown.Length);
        var range = FindTableAt(markdown, anchor);
        if (range is null)
        {
            return false;
        }

        var lines = SplitLines(markdown);
        var (startLine, endLine) = range.Value;
        var start = lines[startLine].Start;
        var end = lines[endLine].ContentEnd;
        var block = markdown[start..end];
        var newline = block.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var formatted = FormatBlock(block, newline);
        if (string.Equals(formatted, block, StringComparison.Ordinal))
        {
            return false;
        }

        span = new TableSpan(start, end, formatted);
        return true;
    }

    private static string FormatBlock(string block, string newline)
    {
        var rawLines = block.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var rows = new List<string[]>();
        foreach (var line in rawLines)
        {
            var cells = ParseCells(line);
            if (cells is not null)
            {
                rows.Add(cells);
            }
        }

        if (rows.Count < 2)
        {
            return block;
        }

        var alignments = ParseAlignments(rows[1]);
        var columns = 0;
        foreach (var row in rows)
        {
            columns = Math.Max(columns, row.Length);
        }

        columns = Math.Max(columns, alignments.Length);
        if (columns == 0)
        {
            return block;
        }

        var widths = new int[columns];
        for (var r = 0; r < rows.Count; r++)
        {
            if (r == 1)
            {
                continue;
            }

            for (var c = 0; c < rows[r].Length; c++)
            {
                widths[c] = Math.Max(widths[c], Math.Max(1, DisplayWidth(rows[r][c])));
            }
        }

        for (var c = 0; c < columns; c++)
        {
            widths[c] = Math.Max(widths[c], 3);
        }

        var builder = new StringBuilder();
        for (var r = 0; r < rows.Count; r++)
        {
            if (r > 0)
            {
                builder.Append(newline);
            }

            builder.Append("| ");
            for (var c = 0; c < columns; c++)
            {
                if (c > 0)
                {
                    builder.Append(" | ");
                }

                var align = c < alignments.Length ? alignments[c] : ColumnAlign.None;
                var cell = c < rows[r].Length ? rows[r][c] : string.Empty;
                builder.Append(r == 1
                    ? SeparatorCell(widths[c], align)
                    : PadCell(cell, widths[c], align));
            }

            builder.Append(" |");
        }

        return builder.ToString();
    }

    private static List<LineInfo> SplitLines(string text)
    {
        var lines = new List<LineInfo>();
        var offset = 0;
        while (offset <= text.Length)
        {
            var newline = text.IndexOf('\n', offset);
            var hasBreak = newline >= 0;
            var contentEnd = hasBreak ? newline : text.Length;
            if (contentEnd > offset && text[contentEnd - 1] == '\r')
            {
                contentEnd--;
            }

            lines.Add(new LineInfo(text[offset..contentEnd], offset, contentEnd));
            if (!hasBreak)
            {
                break;
            }

            offset = newline + 1;
        }

        return lines;
    }

    private static bool LooksLikeRow(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length > 0 && trimmed.Contains('|');
    }

    private static string[]? ParseCells(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || !trimmed.Contains('|'))
        {
            return null;
        }

        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|'))
        {
            trimmed = trimmed[..^1];
        }

        var cells = new List<string>();
        var builder = new StringBuilder();
        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (ch == '\\' && i + 1 < trimmed.Length && trimmed[i + 1] == '|')
            {
                builder.Append("\\|");
                i++;
                continue;
            }

            if (ch == '|')
            {
                cells.Add(builder.ToString().Trim());
                builder.Clear();
                continue;
            }

            builder.Append(ch);
        }

        cells.Add(builder.ToString().Trim());
        return cells.ToArray();
    }

    private static bool IsSeparatorRow(string line)
    {
        var cells = ParseCells(line);
        return cells is { Length: > 0 } && cells.All(IsSeparatorCell);
    }

    private static bool IsSeparatorCell(string cell)
    {
        var value = cell.Trim();
        if (value.Length == 0)
        {
            return false;
        }

        if (value.StartsWith(':'))
        {
            value = value[1..];
        }

        if (value.EndsWith(':'))
        {
            value = value[..^1];
        }

        return value.Length > 0 && value.All(ch => ch == '-');
    }

    private static ColumnAlign[] ParseAlignments(string[] separatorCells)
    {
        var result = new ColumnAlign[separatorCells.Length];
        for (var i = 0; i < separatorCells.Length; i++)
        {
            var value = separatorCells[i].Trim();
            var left = value.StartsWith(':');
            var right = value.EndsWith(':');
            result[i] = (left, right) switch
            {
                (true, true) => ColumnAlign.Center,
                (true, false) => ColumnAlign.Left,
                (false, true) => ColumnAlign.Right,
                _ => ColumnAlign.None,
            };
        }

        return result;
    }

    private static string PadCell(string text, int width, ColumnAlign align)
    {
        var padding = Math.Max(0, width - DisplayWidth(text));
        return align switch
        {
            ColumnAlign.Right => new string(' ', padding) + text,
            ColumnAlign.Center => new string(' ', padding / 2) + text + new string(' ', padding - (padding / 2)),
            _ => text + new string(' ', padding),
        };
    }

    private static string SeparatorCell(int width, ColumnAlign align)
    {
        width = Math.Max(width, 3);
        return align switch
        {
            ColumnAlign.Left => ":" + new string('-', width - 1),
            ColumnAlign.Right => new string('-', width - 1) + ":",
            ColumnAlign.Center => ":" + new string('-', width - 2) + ":",
            _ => new string('-', width),
        };
    }

    private static int DisplayWidth(string text)
    {
        var width = 0;
        foreach (var ch in text)
        {
            width += CharWidth(ch);
        }

        return width;
    }

    private static int CharWidth(char ch)
    {
        if (ch == '\t')
        {
            return 4;
        }

        if (ch < 32)
        {
            return 0;
        }

        if (ch < 128)
        {
            return 1;
        }

        // CJK、韩文、全角符号按两列宽计算，保证中文表格在等宽/比例字体下视觉对齐。
        if ((ch >= 0x1100 && ch <= 0x115F) ||
            (ch >= 0x2E80 && ch <= 0xA4CF) ||
            (ch >= 0xAC00 && ch <= 0xD7A3) ||
            (ch >= 0xF900 && ch <= 0xFAFF) ||
            (ch >= 0xFE30 && ch <= 0xFE4F) ||
            (ch >= 0xFF00 && ch <= 0xFF60) ||
            (ch >= 0xFFE0 && ch <= 0xFFE6))
        {
            return 2;
        }

        return 1;
    }
}
