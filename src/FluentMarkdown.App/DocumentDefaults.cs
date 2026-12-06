namespace FluentMarkdown.App;

/// <summary>首次启动时的示例文档，同时也作为预览的初始内容。</summary>
internal static class DocumentDefaults
{
    public const string Sample = """
        # Fluent Markdown

        让写作回到内容本身。

        ## 设计原则

        内容优先 · 材质克制 · 原生手感

        > 打字时，界面退场。

        **内容优先**：输入时不出现多余的按钮与色彩。
        **材质克制**：Mica 是底噪，层级只在边缘出现。
        **原生手感**：滚动、选择、输入法，都像系统本身。
        """;
}
