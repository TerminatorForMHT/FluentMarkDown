namespace FluentMarkdown.Core;

/// <summary>单条搜索命中：Line / Column 从 1 开始，Offset 为文件文本中的 0 起始字符偏移。</summary>
public sealed record SearchHit(
    string Path,
    string RelativePath,
    int Line,
    int Column,
    int Offset,
    int Length,
    string Snippet);

/// <summary>搜索汇总：命中列表、扫描文件数、命中文件数与是否因达到上限被截断。</summary>
public sealed record WorkspaceSearchOutcome(
    IReadOnlyList<SearchHit> Hits,
    int FilesScanned,
    int FilesMatched,
    bool Truncated);

/// <summary>工作区全文搜索：逐行查找所有不重叠匹配，产出带行号与摘录的命中列表。</summary>
public static class WorkspaceSearch
{
    public static WorkspaceSearchOutcome Search(
        string? root,
        string? query,
        bool matchCase = false,
        int maxHits = 200,
        int maxFileBytes = 2_000_000)
    {
        if (string.IsNullOrWhiteSpace(root) ||
            string.IsNullOrWhiteSpace(query) ||
            maxHits <= 0 ||
            !Directory.Exists(root))
        {
            return new WorkspaceSearchOutcome(Array.Empty<SearchHit>(), 0, 0, false);
        }

        var hits = new List<SearchHit>();
        var scanned = 0;
        var matched = 0;
        var truncated = false;

        var entries = WorkspaceScanner.Scan(root, maxEntries: 2000, maxDepth: 8);
        foreach (var entry in entries)
        {
            if (entry.IsDirectory || truncated)
            {
                continue;
            }

            var full = Path.Combine(root, entry.RelativePath);
            try
            {
                var info = new FileInfo(full);
                if (!info.Exists || info.Length > maxFileBytes)
                {
                    continue;
                }

                scanned++;
                var text = File.ReadAllText(full);
                var before = hits.Count;
                CollectHits(text, full, entry.RelativePath, query, matchCase, maxHits, hits, ref truncated);
                if (hits.Count > before)
                {
                    matched++;
                }
            }
            catch
            {
                // 不可读的文件直接跳过，不中断整个工作区搜索。
            }
        }

        return new WorkspaceSearchOutcome(hits, scanned, matched, truncated);
    }

    /// <summary>在内存中的单篇文本里搜索（未打开工作区时搜索当前文档）。</summary>
    public static WorkspaceSearchOutcome SearchText(
        string? text,
        string? query,
        string path,
        string relativePath,
        bool matchCase = false,
        int maxHits = 200)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(query) || maxHits <= 0)
        {
            return new WorkspaceSearchOutcome(Array.Empty<SearchHit>(), 0, 0, false);
        }

        var hits = new List<SearchHit>();
        var truncated = false;
        CollectHits(text, path ?? string.Empty, relativePath ?? string.Empty, query, matchCase, maxHits, hits, ref truncated);
        return new WorkspaceSearchOutcome(hits, 1, hits.Count > 0 ? 1 : 0, truncated);
    }

    private static void CollectHits(
        string text,
        string path,
        string relativePath,
        string query,
        bool matchCase,
        int maxHits,
        List<SearchHit> output,
        ref bool truncated)
    {
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var lineNumber = 1;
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

            var line = text[offset..contentEnd];
            var index = 0;
            while (line.Length >= query.Length && index <= line.Length - query.Length)
            {
                var found = line.IndexOf(query, index, comparison);
                if (found < 0)
                {
                    break;
                }

                if (output.Count >= maxHits)
                {
                    truncated = true;
                    return;
                }

                output.Add(new SearchHit(
                    path,
                    relativePath,
                    lineNumber,
                    found + 1,
                    offset + found,
                    query.Length,
                    MakeSnippet(line, found)));

                index = found + Math.Max(1, query.Length);
            }

            if (!hasBreak)
            {
                break;
            }

            offset = newline + 1;
            lineNumber++;
        }
    }

    private static string MakeSnippet(string line, int matchStart)
    {
        var trimmedStart = 0;
        while (trimmedStart < line.Length && char.IsWhiteSpace(line[trimmedStart]))
        {
            trimmedStart++;
        }

        var trimmedEnd = line.Length;
        while (trimmedEnd > trimmedStart && char.IsWhiteSpace(line[trimmedEnd - 1]))
        {
            trimmedEnd--;
        }

        var content = line[trimmedStart..trimmedEnd];
        const int maxLength = 160;
        if (content.Length <= maxLength)
        {
            return content;
        }

        var relativeMatch = Math.Max(0, matchStart - trimmedStart);
        var start = Math.Clamp(relativeMatch - (maxLength / 2), 0, content.Length - maxLength);
        var snippet = content.Substring(start, maxLength);
        if (start > 0)
        {
            snippet = "…" + snippet[1..];
        }

        if (start + maxLength < content.Length)
        {
            snippet = snippet[..^1] + "…";
        }

        return snippet;
    }
}
