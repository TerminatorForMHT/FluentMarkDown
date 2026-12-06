using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Windows.UI.Text;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record FormatBarProps(Palette P, Action OnOpenAi);

/// <summary>选中文字后浮出的迷你格式条，位置跟随选区；不改动选区即可再次操作。</summary>
internal sealed class FormatBarLayer : Component<FormatBarProps>
{
    public override Element Render()
    {
        var p = Props.P;
        var (info, update) = UseReducer<SelectionInfo>(default);

        UseEffect(
            () =>
            {
                Action onSelection = () => update(_ => EditorBridge.Selection);
                Action onEscape = () => update(_ => default);

                EditorBridge.SelectionSettled += onSelection;
                EditorBridge.Escape += onEscape;

                return () =>
                {
                    EditorBridge.SelectionSettled -= onSelection;
                    EditorBridge.Escape -= onEscape;
                };
            },
            Array.Empty<object>());

        if (!info.HasSelection)
        {
            return Empty();
        }

        const double barWidth = 316;
        const double barHeight = 32;

        // 纵向固定在卡片顶部留白内，横向跟随选区中心，避免遮住正文首行。
        var left = Math.Clamp(info.CenterX - (barWidth / 2), 8, Math.Max(8, info.EditorWidth - barWidth - 8));

        return Border(HStack(2,
                Action("B", p, () => EditorBridge.ToggleWrap("**", "**"), bold: true),
                Action("I", p, () => EditorBridge.ToggleWrap("_", "_"), italic: true),
                Action("S", p, () => EditorBridge.ToggleWrap("~~", "~~"), strike: true),
                Rule(p),
                Action("代码", p, () => EditorBridge.ToggleWrap("`", "`")),
                Action("链接", p, EditorBridge.InsertLink),
                Action("引用", p, EditorBridge.ToggleQuote),
                Rule(p),
                AiAction(p, Props.OnOpenAi)))
            .Height(barHeight)
            .CornerRadius(8)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 4, top: 3, right: 4, bottom: 3)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Top)
            .Margin(left: left, top: 2);
    }

    private static Element Action(
        string label,
        Palette p,
        Action onClick,
        bool bold = false,
        bool italic = false,
        bool strike = false)
    {
        var text = TextBlock(label)
            .FontFamily(Fonts.Text)
            .FontSize(11)
            .Foreground(p.TextSecondary)
            .Center();

        if (bold)
        {
            text = text.SemiBold();
        }

        if (italic)
        {
            text = text.FontStyle(FontStyle.Italic);
        }

        if (strike)
        {
            text = text.TextDecorations(TextDecorations.Strikethrough);
        }

        return Border(text)
            .Height(30)
            .MinWidth(26)
            .CornerRadius(5)
            .Background(p.Clear)
            .Padding(left: 6, top: 0, right: 6, bottom: 0)
            .Clickable(onClick);
    }

    private static Element AiAction(Palette p, Action onOpenAi) =>
        Border(HStack(4,
                Prim.GlyphIcon("\uE99A", p, 10, p.Accent),
                TextBlock("AI")
                    .FontFamily(Fonts.Text)
                    .FontSize(10.5)
                    .Foreground(p.Accent)
                    .VCenter()))
            .Height(30)
            .CornerRadius(5)
            .Background(p.AccentSoft)
            .Padding(left: 7, top: 0, right: 8, bottom: 0)
            .Clickable(onOpenAi);

    private static Element Rule(Palette p) =>
        Border(Empty())
            .Width(1)
            .Height(14)
            .Background(p.Divider)
            .Margin(left: 3, top: 0, right: 3, bottom: 0);
}
