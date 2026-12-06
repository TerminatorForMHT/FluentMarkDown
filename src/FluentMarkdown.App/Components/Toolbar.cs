using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using Windows.UI.Text;

/// <summary>工具栏：视图三段控件 + 行内格式 + AI / 专注入口，透明浮于 Mica。</summary>
internal static class Toolbar
{
    public static Element Render(
        Palette p,
        ViewMode mode,
        Action<ViewMode> setMode,
        bool aiOpen,
        Action toggleAi,
        Action toggleSidebar,
        Action toggleFocus)
    {
        var left = HStack(10,
            IconButton(Glyphs.Menu, p, toggleSidebar),
            ModeSwitch(p, mode, setMode));

        var middle = HStack(2,
            FormatButton("B", p, () => EditorBridge.ToggleWrap("**", "**"), bold: true),
            FormatButton("I", p, () => EditorBridge.ToggleWrap("_", "_"), italic: true),
            FormatButton("S", p, () => EditorBridge.ToggleWrap("~~", "~~"), strike: true),
            VerticalRule(p),
            FormatButton("代码", p, () => EditorBridge.ToggleWrap("`", "`")),
            FormatButton("链接", p, EditorBridge.InsertLink),
            FormatButton("引用", p, EditorBridge.ToggleQuote));

        var right = HStack(8,
            AiEntry(p, aiOpen, toggleAi),
            TextButton("专注", p, toggleFocus));

        return Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                left.Grid(column: 0),
                middle.Grid(column: 1).HAlign(HorizontalAlignment.Center),
                right.Grid(column: 2))
            .Height(Metrics.ToolbarHeight)
            .Padding(left: 12, top: 0, right: 12, bottom: 0);
    }

    private static Element ModeSwitch(Palette p, ViewMode mode, Action<ViewMode> setMode) =>
        Border(HStack(0,
                ModeItem("编辑", p, mode == ViewMode.Edit, () => setMode(ViewMode.Edit)),
                ModeItem("分栏", p, mode == ViewMode.Split, () => setMode(ViewMode.Split)),
                ModeItem("预览", p, mode == ViewMode.Preview, () => setMode(ViewMode.Preview))))
            .Height(26)
            .CornerRadius(6)
            .Background(p.Hover)
            .Padding(2);

    private static Element ModeItem(string label, Palette p, bool active, Action onClick) =>
        Border(TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(11.5)
                .Foreground(active ? p.TextPrimary : p.TextSecondary)
                .Center())
            .Height(22)
            .CornerRadius(4)
            .Background(active ? p.PanelStrong : p.Clear)
            .WithBorder(active ? p.Hairline : p.Clear, 1)
            .Padding(left: 10, top: 0, right: 10, bottom: 0)
            .Clickable(onClick);

    private static Element FormatButton(
        string label,
        Palette p,
        Action onClick,
        bool bold = false,
        bool italic = false,
        bool strike = false)
    {
        var text = TextBlock(label)
            .FontFamily(Fonts.Text)
            .FontSize(11.5)
            .Foreground(p.TextSecondary)
            .Center();

        if (bold) text = text.SemiBold();
        if (italic) text = text.FontStyle(FontStyle.Italic);
        if (strike) text = text.TextDecorations(TextDecorations.Strikethrough);

        return Border(text)
            .Height(26)
            .MinWidth(26)
            .CornerRadius(4)
            .Background(p.Clear)
            .Padding(left: 7, top: 0, right: 7, bottom: 0)
            .Clickable(onClick);
    }

    private static Element VerticalRule(Palette p) =>
        Border(Empty()).Width(1).Height(14).Background(p.Divider).Margin(left: 6, top: 0, right: 6, bottom: 0);

    private static Element AiEntry(Palette p, bool active, Action onClick) =>
        Border(HStack(5,
                Prim.GlyphIcon("\uE99A", p, 11, p.Accent),
                TextBlock("AI 助手")
                    .FontFamily(Fonts.Text)
                    .FontSize(11.5)
                    .Foreground(p.Accent)
                    .VCenter()))
            .Height(26)
            .CornerRadius(6)
            .Background(active ? p.AccentSoft : p.Clear)
            .Padding(left: 8, top: 0, right: 9, bottom: 0)
            .Clickable(onClick);

    private static Element TextButton(string label, Palette p, Action onClick) =>
        Border(TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(11.5)
                .Foreground(p.TextSecondary)
                .VCenter())
            .Height(26)
            .CornerRadius(6)
            .Background(p.Clear)
            .Padding(left: 9, top: 0, right: 9, bottom: 0)
            .Clickable(onClick);

    private static Element IconButton(string glyph, Palette p, Action onClick) =>
        Border(Prim.GlyphIcon(glyph, p, 13))
            .Size(26, 26)
            .CornerRadius(6)
            .Background(p.Clear)
            .Clickable(onClick);
}
