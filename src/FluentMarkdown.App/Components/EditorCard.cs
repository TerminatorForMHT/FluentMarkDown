using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

/// <summary>
/// 编辑卡片：宿主一个原生 RichEditBox。
/// 文本缓冲区完全由控件自己持有，Reactor 不参与键入路径，因此打字不会触发整棵树重渲染。
/// </summary>
internal static class EditorCard
{
    public static Element Render(Palette p, Action onOpenAi)
    {
        EditorBridge.SetPalette(p);

        return Prim.CardSurface(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                MarkdownSurface(p).Grid(row: 0),
                Component<FormatBarLayer, FormatBarProps>(new FormatBarProps(p, onOpenAi)).Grid(row: 0)),
            p,
            p.Panel);
    }

    private static Element MarkdownSurface(Palette p) =>
        RichEditBox()
            .AcceptsReturn()
            .IsSpellCheckEnabled(false)
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(p.TextPrimary)
            .Background(p.Clear)
            .BorderThickness(0)
            .FontFamily(Fonts.Text)
            .FontSize(Metrics.EditorFontSize)
            .Padding(left: 16, top: Metrics.EditorPaddingTop, right: 16, bottom: Metrics.EditorPaddingBottom)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(fe =>
            {
                var rb = (RichEditBox)fe;
                // 去掉键盘焦点时的系统焦点框，避免编辑区四周再出现一圈矩形线
                rb.UseSystemFocusVisuals = false;
                Initialize(rb);
            });

    private static void Initialize(RichEditBox box)
    {
        var document = box.Document;

        var paragraph = document.GetDefaultParagraphFormat();
        paragraph.SetLineSpacing(LineSpacingRule.Exactly, (float)(Metrics.EditorLineHeight * 72.0 / 96.0));
        paragraph.SpaceBefore = 0;
        paragraph.SpaceAfter = 10;
        document.SetDefaultParagraphFormat(paragraph);

        var character = document.GetDefaultCharacterFormat();
        character.Name = Fonts.Text;
        character.Size = (float)Metrics.EditorFontSize;
        document.SetDefaultCharacterFormat(character);

        // 撤销由 DocumentSession 的文本快照负责，关闭 RichEdit 自带的撤销栈，
        // 避免每次语法着色都向原生撤销栈塞入无意义的格式记录。
        document.UndoLimit = 0;

        EditorBridge.Attach(box);
    }
}
