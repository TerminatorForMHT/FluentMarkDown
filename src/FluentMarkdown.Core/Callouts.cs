using System.Text;
using System.Text.RegularExpressions;

namespace FluentMarkdown.Core;

/// <summary>
/// 把以 <c>**[标签]**</c> 开头的引用块转换成提示块（callout）。
/// 只处理 Markdig 输出的 HTML 片段；嵌套引用保持原样。
/// </summary>
public static partial class MarkdownCallouts
{
    private static readonly Dictionary<string, string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["提示"] = "tip",
        ["注意"] = "note",
        ["警告"] = "warning",
        ["重要"] = "important",
        ["tip"] = "tip",
        ["note"] = "note",
        ["warning"] = "warning",
        ["important"] = "important",
        ["caution"] = "warning",
    };

    private const string InfoIcon =
        "<svg viewBox=\"0 0 20 20\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" " +
        "stroke-linecap=\"round\" aria-hidden=\"true\">" +
        "<circle cx=\"10\" cy=\"10\" r=\"7.25\"/><path d=\"M10 9.2v4.3\"/>" +
        "<circle cx=\"10\" cy=\"6.5\" r=\"0.7\" fill=\"currentColor\" stroke=\"none\"/></svg>";

    private const string WarningIcon =
        "<svg viewBox=\"0 0 20 20\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" " +
        "stroke-linecap=\"round\" stroke-linejoin=\"round\" aria-hidden=\"true\">" +
        "<path d=\"M10 3.4 17 15.6H3L10 3.4Z\"/><path d=\"M10 8.3v3.1\"/>" +
        "<circle cx=\"10\" cy=\"13.4\" r=\"0.7\" fill=\"currentColor\" stroke=\"none\"/></svg>";

    public static string Apply(string html)
    {
        if (string.IsNullOrEmpty(html) || !html.Contains("<blockquote>", StringComparison.Ordinal))
        {
            return html;
        }

        const string open = "<blockquote>";
        const string close = "</blockquote>";

        var result = new StringBuilder(html.Length);
        var index = 0;

        while (true)
        {
            var start = html.IndexOf(open, index, StringComparison.Ordinal);
            if (start < 0)
            {
                result.Append(html, index, html.Length - index);
                break;
            }

            var end = html.IndexOf(close, start, StringComparison.Ordinal);
            if (end < 0)
            {
                result.Append(html, index, html.Length - index);
                break;
            }

            result.Append(html, index, start - index);

            var innerStart = start + open.Length;
            var inner = html[innerStart..end];
            var whole = html[start..(end + close.Length)];

            // 嵌套引用不转换，保持原样。
            result.Append(inner.Contains(open, StringComparison.Ordinal) ? whole : Convert(inner) ?? whole);
            index = end + close.Length;
        }

        return result.ToString();
    }

    private static string? Convert(string inner)
    {
        var match = PrefixRegex().Match(inner);
        if (!match.Success)
        {
            return null;
        }

        var label = match.Groups[1].Value.Trim();
        if (!Kinds.TryGetValue(label, out var kind))
        {
            return null;
        }

        var rest = "<p>" + inner[match.Length..];
        var icon = kind == "warning" ? WarningIcon : InfoIcon;
        return $"<div class=\"callout callout-{kind}\"><span class=\"callout-icon\">{icon}</span>" +
               $"<div class=\"callout-body\">{rest}</div></div>";
    }

    [GeneratedRegex(@"^\s*<p><strong>([^<]{1,12})</strong>[：:]?\s*")]
    private static partial Regex PrefixRegex();
}
