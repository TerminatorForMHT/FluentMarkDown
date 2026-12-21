namespace FluentMarkdown.Core;

/// <summary>纯文本统计：中文按字计数，拉丁文按词计数，标点不计。</summary>
public static class TextStats
{
    public static int CountWords(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var count = 0;
        var inWord = false;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                inWord = false;
                continue;
            }

            if (IsCjk(ch))
            {
                count++;
                inWord = false;
                continue;
            }

            if (char.IsPunctuation(ch) || char.IsSymbol(ch))
            {
                inWord = false;
                continue;
            }

            if (!inWord)
            {
                count++;
                inWord = true;
            }
        }

        return count;
    }

    /// <summary>字符数：默认含空格与换行（不含 \r），<paramref name="includeSpaces"/> 为 false 时只统计非空白字符。</summary>
    public static int CountCharacters(string text, bool includeSpaces = true)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var count = 0;
        foreach (var ch in text)
        {
            if (ch == '\r')
            {
                continue;
            }

            if (!includeSpaces && char.IsWhiteSpace(ch))
            {
                continue;
            }

            count++;
        }

        return count;
    }

    /// <summary>段落数：连续非空行算一段，空行分隔段落。</summary>
    public static int CountParagraphs(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var count = 0;
        var inParagraph = false;

        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                inParagraph = false;
                continue;
            }

            if (!inParagraph)
            {
                count++;
                inParagraph = true;
            }
        }

        return count;
    }

    private static bool IsCjk(char ch) =>
        (ch >= 0x4E00 && ch <= 0x9FFF) ||
        (ch >= 0x3400 && ch <= 0x4DBF) ||
        (ch >= 0xF900 && ch <= 0xFAFF) ||
        (ch >= 0x3040 && ch <= 0x30FF) ||
        (ch >= 0xAC00 && ch <= 0xD7AF);
}
