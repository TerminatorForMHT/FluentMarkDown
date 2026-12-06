using Markdig;

namespace FluentMarkdown.Core;

/// <summary>Markdown → HTML 片段。只负责语法，不负责外观。</summary>
public static class MarkdownHtml
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .DisableHtml()
        .Build();

    public static string ToBody(string markdown) =>
        Markdown.ToHtml(markdown ?? string.Empty, Pipeline);
}
