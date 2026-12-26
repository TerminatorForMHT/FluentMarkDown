namespace FluentMarkdown.Core;

/// <summary>
/// 子序列模糊匹配：查询的每个非空白字符按顺序出现在文本中即命中，
/// 连续命中、词首命中、靠前命中得分更高，用于「快速打开文件」等过滤排序。
/// </summary>
public static class FuzzyMatcher
{
    /// <summary>计算匹配得分，不匹配返回 -1；空查询返回 0。</summary>
    public static int Score(string? text, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return 0;
        }

        if (string.IsNullOrEmpty(text))
        {
            return -1;
        }

        var position = 0;
        var previous = -1;
        var consecutive = 0;
        var score = 0;

        foreach (var queryChar in query)
        {
            if (char.IsWhiteSpace(queryChar))
            {
                continue;
            }

            var found = -1;
            while (position < text.Length)
            {
                if (CharsEqual(text[position], queryChar))
                {
                    found = position;
                    position++;
                    break;
                }

                position++;
            }

            if (found < 0)
            {
                return -1;
            }

            score += 10;
            if (text[found] == queryChar)
            {
                score += 1;
            }

            if (previous < 0)
            {
                // 首个命中越靠前越好。
                score -= Math.Min(found, 6);
            }
            else if (found == previous + 1)
            {
                consecutive++;
                score += 8 + Math.Min(consecutive, 6) * 4;
            }
            else
            {
                consecutive = 0;
                score -= Math.Min(found - previous - 1, 8);
            }

            if (found == 0 || IsBoundary(text[found - 1]))
            {
                score += 12;
            }

            previous = found;
        }

        if (text.Equals(query, StringComparison.OrdinalIgnoreCase))
        {
            score += 60;
        }
        else if (text.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            score += 30;
        }
        else if (text.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            score += 15;
        }

        return Math.Max(1, score);
    }

    public static bool IsMatch(string? text, string? query) => Score(text, query) >= 0;

    /// <summary>按得分降序稳定过滤；空查询按原顺序返回前 limit 项。</summary>
    public static List<T> Filter<T>(IEnumerable<T> items, Func<T, string?> selector, string? query, int limit = int.MaxValue)
    {
        var source = items.ToList();
        if (limit <= 0)
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return source.Count <= limit ? source : source.Take(limit).ToList();
        }

        var scored = new List<(T Item, int Score, int Order)>();
        for (var i = 0; i < source.Count; i++)
        {
            var score = Score(selector(source[i]), query);
            if (score >= 0)
            {
                scored.Add((source[i], score, i));
            }
        }

        return scored
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Order)
            .Take(limit)
            .Select(item => item.Item)
            .ToList();
    }

    private static bool CharsEqual(char a, char b) =>
        a == b || char.ToLowerInvariant(a) == char.ToLowerInvariant(b);

    private static bool IsBoundary(char ch) =>
        char.IsWhiteSpace(ch) || ch is '/' or '\\' or '-' or '_' or '.' or '(' or '[' or ':' or '#' or '+';
}
