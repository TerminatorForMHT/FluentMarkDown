using System.Net;
using System.Text.RegularExpressions;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Windows.ApplicationModel.DataTransfer;

namespace FluentMarkdown.App.Hosting;

/// <summary>导出 HTML / PDF 与复制为 HTML / 纯文本。PDF 复用预览模板走 WebView2.PrintToPdfAsync，保证所见即所得。</summary>
internal static class Exporter
{
    private static readonly Regex BlockBreakPattern = new(
        @"</(?:p|div|h[1-6]|li|tr|pre|blockquote|table|ul|ol)>|<br\s*/?>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TagPattern = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex ExcessNewlines = new(@"\n{3,}", RegexOptions.Compiled);

    public static async Task ExportHtmlAsync(string markdown, Palette palette)
    {
        var tab = DocumentSession.Active;
        var path = await FilePickers.PickSaveAsync(tab.Title, "HTML 文档", ".html");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            // 导出页会把本地图片改为 file:// 绝对地址，需要文档所在目录作为基准。
            var directory = string.IsNullOrEmpty(tab.Path) ? null : Path.GetDirectoryName(tab.Path);
            var title = Path.GetFileNameWithoutExtension(tab.Title);
            var html = PreviewDocument.BuildForExport(markdown, palette, directory, title);
            await Task.Run(() => File.WriteAllText(path, html));
        }
        catch
        {
            // 导出失败不打断编辑。
        }
    }

    public static async Task ExportPdfAsync()
    {
        var path = await FilePickers.PickSaveAsync(DocumentSession.Active.Title, "PDF 文档", ".pdf");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        if (!await PreviewBridge.WaitUntilReadyAsync())
        {
            return;
        }

        await PreviewBridge.PrintToPdfAsync(path);
    }

    /// <summary>把 Markdown 渲染结果以富文本（HTML + 纯文本回退）写入剪贴板，粘贴到 Word / 邮件等保留排版。</summary>
    public static void CopyAsHtml(string markdown)
    {
        try
        {
            var body = MarkdownHtml.ToBody(markdown ?? string.Empty);
            var fragment = $"<html><body><!--StartFragment-->{body}<!--EndFragment--></body></html>";
            var package = new DataPackage();
            package.SetText(ToPlainText(body));
            package.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat(fragment));
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch
        {
            // 剪贴板被占用或渲染失败时忽略本次复制。
        }
    }

    /// <summary>把 Markdown 渲染结果的纯文本写入剪贴板（去掉 Markdown 标记）。</summary>
    public static void CopyAsPlainText(string markdown)
    {
        try
        {
            var text = ToPlainText(MarkdownHtml.ToBody(markdown ?? string.Empty));
            SystemActions.CopyText(text);
        }
        catch
        {
            // 渲染失败时忽略本次复制。
        }
    }

    private static string ToPlainText(string html)
    {
        var text = BlockBreakPattern.Replace(html, "\n");
        text = TagPattern.Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        text = ExcessNewlines.Replace(text, "\n\n");
        return text.Trim();
    }
}
