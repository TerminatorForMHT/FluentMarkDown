namespace FluentMarkdown.Core;

public enum TextCaseMode
{
    Upper,
    Lower,
    Title,
}

/// <summary>文本大小写转换：全大写、全小写与标题大小写（逐词首字母大写、其余小写）。</summary>
public static class TextCase
{
    public static string Convert(string? text, TextCaseMode mode)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        return mode switch
        {
            TextCaseMode.Upper => text.ToUpperInvariant(),
            TextCaseMode.Lower => text.ToLowerInvariant(),
            _ => ToTitleCase(text),
        };
    }

    private static string ToTitleCase(string text)
    {
        var chars = text.ToCharArray();
        var atWordStart = true;
        for (var i = 0; i < chars.Length; i++)
        {
            var ch = chars[i];
            if (char.IsLetter(ch))
            {
                chars[i] = atWordStart ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch);
                atWordStart = false;
            }
            else if (ch == '\'')
            {
                // 撇号视为词内字符（don't → Don't），不触发新词首。
            }
            else if (char.IsDigit(ch))
            {
                atWordStart = false;
            }
            else
            {
                atWordStart = true;
            }
        }

        return new string(chars);
    }
}
