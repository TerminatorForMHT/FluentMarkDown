using System.Text;

namespace FluentMarkdown.Core;

/// <summary>文本查找与替换：不重叠匹配，可选中英文大小写敏感。</summary>
public static class TextSearch
{
    public readonly record struct TextMatch(int Start, int Length)
    {
        public int End => Start + Length;
    }

    /// <summary>找出全部不重叠匹配；空文本或空查询返回空列表。</summary>
    public static IReadOnlyList<TextMatch> FindAll(string? text, string? query, bool matchCase = false)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
        {
            return Array.Empty<TextMatch>();
        }

        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matches = new List<TextMatch>();
        var index = 0;
        while (index <= text.Length - query.Length)
        {
            var found = text.IndexOf(query, index, comparison);
            if (found < 0)
            {
                break;
            }

            matches.Add(new TextMatch(found, query.Length));
            index = found + query.Length;
        }

        return matches;
    }

    /// <summary>从给定偏移找下一个（或上一个）匹配的下标，越界时回绕；没有匹配返回 -1。</summary>
    public static int NextIndex(IReadOnlyList<TextMatch> matches, int from, bool forward = true)
    {
        if (matches.Count == 0)
        {
            return -1;
        }

        if (forward)
        {
            for (var i = 0; i < matches.Count; i++)
            {
                if (matches[i].Start >= from)
                {
                    return i;
                }
            }

            return 0;
        }

        for (var i = matches.Count - 1; i >= 0; i--)
        {
            if (matches[i].Start < from)
            {
                return i;
            }
        }

        return matches.Count - 1;
    }

    /// <summary>替换全部匹配并返回新文本，count 输出实际替换次数。</summary>
    public static string ReplaceAll(string? text, string? query, string? replacement, bool matchCase, out int count)
    {
        text ??= string.Empty;
        replacement ??= string.Empty;
        count = 0;
        if (string.IsNullOrEmpty(query))
        {
            return text;
        }

        var matches = FindAll(text, query, matchCase);
        if (matches.Count == 0)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        var cursor = 0;
        foreach (var match in matches)
        {
            builder.Append(text, cursor, match.Start - cursor);
            builder.Append(replacement);
            cursor = match.End;
        }

        builder.Append(text, cursor, text.Length - cursor);
        count = matches.Count;
        return builder.ToString();
    }
}
