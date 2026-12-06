namespace FluentMarkdown.Core;

public enum DiffKind
{
    Same,
    Added,
    Removed,
}

public sealed record DiffLine(DiffKind Kind, string Text);

/// <summary>按行做 LCS 差异，供 AI 改写预览使用。超大文本退化为整段替换。</summary>
public static class TextDiff
{
    public static IReadOnlyList<DiffLine> Compute(string oldText, string newText)
    {
        var oldLines = Split(oldText);
        var newLines = Split(newText);

        if ((long)oldLines.Length * newLines.Length > 250_000)
        {
            var naive = new List<DiffLine>(oldLines.Length + newLines.Length);
            naive.AddRange(oldLines.Select(line => new DiffLine(DiffKind.Removed, line)));
            naive.AddRange(newLines.Select(line => new DiffLine(DiffKind.Added, line)));
            return naive;
        }

        var rows = oldLines.Length;
        var cols = newLines.Length;
        var table = new int[rows + 1, cols + 1];

        for (var i = rows - 1; i >= 0; i--)
        {
            for (var j = cols - 1; j >= 0; j--)
            {
                table[i, j] = oldLines[i] == newLines[j]
                    ? table[i + 1, j + 1] + 1
                    : Math.Max(table[i + 1, j], table[i, j + 1]);
            }
        }

        var result = new List<DiffLine>();
        var x = 0;
        var y = 0;

        while (x < rows && y < cols)
        {
            if (oldLines[x] == newLines[y])
            {
                result.Add(new DiffLine(DiffKind.Same, oldLines[x]));
                x++;
                y++;
            }
            else if (table[x + 1, y] >= table[x, y + 1])
            {
                result.Add(new DiffLine(DiffKind.Removed, oldLines[x]));
                x++;
            }
            else
            {
                result.Add(new DiffLine(DiffKind.Added, newLines[y]));
                y++;
            }
        }

        while (x < rows)
        {
            result.Add(new DiffLine(DiffKind.Removed, oldLines[x++]));
        }

        while (y < cols)
        {
            result.Add(new DiffLine(DiffKind.Added, newLines[y++]));
        }

        return result;
    }

    public static int CountChanged(IReadOnlyList<DiffLine> lines) =>
        lines.Count(line => line.Kind != DiffKind.Same);

    private static string[] Split(string text) =>
        (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
}
