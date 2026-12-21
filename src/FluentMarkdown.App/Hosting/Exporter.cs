using FluentMarkdown.App.Theming;

namespace FluentMarkdown.App.Hosting;

/// <summary>导出 HTML / PDF。PDF 复用预览模板走 WebView2.PrintToPdfAsync，保证所见即所得。</summary>
internal static class Exporter
{
    public static async Task ExportHtmlAsync(string markdown, Palette palette)
    {
        var path = await FilePickers.PickSaveAsync(DocumentSession.Active.Title, "HTML 文档", ".html");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            var html = PreviewDocument.Build(markdown, palette);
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
}
