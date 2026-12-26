using Markdig;
using Markdig.Extensions.AutoIdentifiers;

namespace FluentMarkdown.Core;

/// <summary>Markdown → HTML 片段。只负责语法，不负责外观。</summary>
public static class MarkdownHtml
{
    // 先注册 GitHub 风格自动标识（保留中文、重复标题加 -1 后缀），与目录（MarkdownToc）生成的锚点保持一致。
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UseAdvancedExtensions()
        .DisableHtml()
        .Build();

    public static string ToBody(string markdown) =>
        MarkdownCallouts.Apply(Markdown.ToHtml(markdown ?? string.Empty, Pipeline));
}
