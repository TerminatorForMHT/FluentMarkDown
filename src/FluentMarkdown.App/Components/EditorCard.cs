using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;
using WindowsText = Windows.UI.Text;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

/// <summary>
/// 编辑卡片：顶部行内格式栏 + 宿主一个原生 RichEditBox，编辑区横向撑满整张卡片。
/// 文本缓冲区完全由控件自己持有，Reactor 不参与键入路径，因此打字不会触发整棵树重渲染。
/// </summary>
internal static class EditorCard
{
    public static Element Render(
        Palette p,
        Action onOpenAi,
        bool showAi,
        FindBarMode findMode,
        Action<FindBarMode> setFindMode,
        Action<FrameworkElement>? onMount = null)
    {
        EditorBridge.SetPalette(p);

        // 编辑区、竖条与格式条浮层、查找栏同处一个单元格：都横向撑满卡片，坐标系天然一致。
        var editorArea = Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            MarkdownSurface(p).Grid(row: 0),
            Component<CaretLineLayer, CaretLineProps>(new CaretLineProps(p)).Grid(row: 0),
            Component<FormatBarLayer, FormatBarProps>(new FormatBarProps(p, showAi, onOpenAi)).Grid(row: 0),
            Component<FindBarLayer, FindBarProps>(new FindBarProps(p, findMode, setFindMode)).Grid(row: 0));

        var card = Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Auto, GridSize.Auto, GridSize.Star()],
            FormatHeader(p).Grid(row: 0),
            Prim.Divider(p).Grid(row: 1),
            editorArea.Grid(row: 2));

        return Prim.CardSurface(card, p, p.Panel)
            .OnMount(fe =>
            {
                if (fe is FrameworkElement host)
                {
                    onMount?.Invoke(host);
                }
            });
    }

    private static Element FormatHeader(Palette p) =>
        Border(HStack(2,
                FormatButton("B", p, () => EditorBridge.ToggleWrap("**", "**"), bold: true, automationName: "加粗"),
                FormatButton("I", p, () => EditorBridge.ToggleWrap("_", "_"), italic: true, automationName: "斜体"),
                FormatButton("S", p, () => EditorBridge.ToggleWrap("~~", "~~"), strike: true, automationName: "删除线"),
                VerticalRule(p),
                FormatButton("代码", p, () => EditorBridge.ToggleWrap("`", "`"), automationName: "行内代码"),
                FormatButton("链接", p, EditorBridge.InsertLink, automationName: "插入链接"),
                FormatButton("引用", p, EditorBridge.ToggleQuote, automationName: "引用块"),
                VerticalRule(p),
                FormatButton("图片", p, () => _ = DocumentSession.InsertImageFromPickerAsync(), automationName: "插入图片"))
            .VAlign(VerticalAlignment.Center)
            .HAlign(HorizontalAlignment.Left))
        .Height(40)
        .Padding(left: 8, top: 0, right: 10, bottom: 0);

    private static Element MarkdownSurface(Palette p) =>
        RichEditBox()
            .AcceptsReturn()
            .IsSpellCheckEnabled(false)
            .AutomationName("Markdown 编辑区")
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(p.TextPrimary)
            .Background(p.Clear)
            .BorderThickness(0)
            .FontFamily(Fonts.Text)
            .FontSize(Metrics.EditorFontSize)
            .Padding(left: 16, top: Metrics.EditorPaddingTop, right: 16, bottom: Metrics.EditorPaddingBottom)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(fe =>
            {
                var rb = (RichEditBox)fe;
                // 去掉键盘焦点时的系统焦点框，避免编辑区四周再出现一圈矩形线
                rb.UseSystemFocusVisuals = false;
                Initialize(rb);
            });

    private static Element FormatButton(
        string label,
        Palette p,
        Action onClick,
        bool bold = false,
        bool italic = false,
        bool strike = false,
        string? automationName = null)
    {
        var text = TextBlock(label)
            .FontFamily(Fonts.Text)
            .FontSize(12)
            .Foreground(p.TextSecondary)
            .Center();

        if (bold)
        {
            text = text.SemiBold();
        }

        if (italic)
        {
            text = text.FontStyle(WindowsText.FontStyle.Italic);
        }

        if (strike)
        {
            text = text.TextDecorations(WindowsText.TextDecorations.Strikethrough);
        }

        return Border(text)
            .Height(28)
            .MinWidth(28)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover, pressedScale: 0.94f)
            .Padding(left: 8, top: 0, right: 8, bottom: 0)
            .Clickable(onClick)
            .AutomationName(automationName ?? label);
    }

    private static Element VerticalRule(Palette p) =>
        Border(Empty())
            .Width(1)
            .Height(16)
            .Background(p.Divider)
            .Margin(left: 8, top: 0, right: 8, bottom: 0);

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

        // 这里取到的包装对象用完即弃：登记后由 TomObjects 在界面线程空闲时统一释放（见该类说明）。
        TomObjects.Keep(document);
        TomObjects.Keep(paragraph);
        TomObjects.Keep(character);
        TomObjects.FlushLater();

        EditorBridge.Attach(box);
        EditorBridge.HookScrollSync(box);
    }
}
