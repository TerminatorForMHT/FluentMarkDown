using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Windows.UI.Text;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record FormatBarProps(Palette P, bool ShowAi, Action OnOpenAi);

internal sealed record CaretLineProps(Palette P);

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
                var last = default(SelectionInfo);
                Action onSelection = () =>
                {
                    var next = EditorBridge.Selection;
                    if (next == last)
                    {
                        return;
                    }

                    last = next;
                    update(_ => next);
                };
                Action onEscape = () =>
                {
                    last = default;
                    update(_ => default);
                };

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

        // 外层铺满编辑内容列（与 RichEditBox 处在同一单元格），坐标系与 RichEditBox 客户区一致。
        return Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                FormatBar(info, p))
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);
    }

    private Element FormatBar(SelectionInfo info, Palette p)
    {
        // 隐藏 AI 改写时工具条更窄，位置估算同步收窄。
        var barWidth = Props.ShowAi ? 316 : 264;
        const double barHeight = 32;

        // 位于选区上方 8px；上方空间不足时尽量贴近顶部，底部不越出可视区。
        var left = Math.Clamp(info.CenterX - (barWidth / 2), 8, Math.Max(8, info.EditorWidth - barWidth - 8));
        var top = Math.Clamp(info.Top - barHeight - 8, 4, Math.Max(4, info.EditorHeight - barHeight - 8));

        var actions = new List<Element>
        {
            Action("B", p, () => EditorBridge.ToggleWrap("**", "**"), bold: true, automationName: "加粗"),
            Action("I", p, () => EditorBridge.ToggleWrap("_", "_"), italic: true, automationName: "斜体"),
            Action("S", p, () => EditorBridge.ToggleWrap("~~", "~~"), strike: true, automationName: "删除线"),
            Rule(p),
            Action("代码", p, () => EditorBridge.ToggleWrap("`", "`"), automationName: "行内代码"),
            Action("链接", p, EditorBridge.InsertLink, automationName: "插入链接"),
            Action("引用", p, EditorBridge.ToggleQuote, automationName: "引用块"),
        };

        if (Props.ShowAi)
        {
            actions.Add(Rule(p));
            actions.Add(AiAction(p, Props.OnOpenAi));
        }

        return Border(HStack(2, actions.ToArray()))
            .Height(barHeight)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 4, top: 3, right: 4, bottom: 3)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Top)
            .Margin(left: left, top: top)
            .PopMotion(140)
            .Grid(row: 0, column: 0);
    }

    private static Element Action(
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
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover)
            .Padding(left: 6, top: 0, right: 6, bottom: 0)
            .Clickable(onClick)
            .AutomationName(automationName ?? label);
    }

    private static Element AiAction(Palette p, Action onOpenAi) =>
        Border(HStack(4,
                Prim.GlyphIcon(Glyphs.Ai, p, 10, p.Accent),
                TextBlock("AI")
                    .FontFamily(Fonts.Text)
                    .FontSize(10.5)
                    .Foreground(p.Accent)
                    .VCenter()))
            .Height(30)
            .CornerRadius(Metrics.Radius)
            .Background(p.AccentSoft)
            .Interactive(hoverFill: p.Selection, pressedScale: 0.94f)
            .Padding(left: 7, top: 0, right: 8, bottom: 0)
            .Clickable(onOpenAi)
            .AutomationName("用 AI 改写");

    private static Element Rule(Palette p) =>
        Border(Empty())
            .Width(1)
            .Height(14)
            .Background(p.Divider)
            .Margin(left: 3, top: 0, right: 3, bottom: 0);
}

/// <summary>
/// 光标行左侧 2 px 强调竖条（滚出视口即隐藏）。位置由 EditorBridge.CaretLineChanged 直接驱动：
/// 只改写 TranslateTransform（合成层属性，不触发布局），滚动时不再经过 Reactor 状态重渲染。
/// </summary>
internal sealed class CaretLineLayer : Component<CaretLineProps>
{
    private Microsoft.UI.Xaml.FrameworkElement? _bar;
    private Microsoft.UI.Xaml.Media.TranslateTransform? _transform;

    public override Element Render()
    {
        var p = Props.P;

        UseEffect(
            () =>
            {
                EditorBridge.CaretLineChanged += Apply;
                Apply(EditorBridge.CaretLine);
                return () => EditorBridge.CaretLineChanged -= Apply;
            },
            Array.Empty<object>());

        return Border(Empty())
            .Width(2)
            .Height(24)
            .CornerRadius(1)
            .Background(p.Accent)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Top)
            .Margin(left: 1, top: 0)
            .Grid(row: 0, column: 0)
            .OnMount(fe =>
            {
                _bar = fe;
                fe.IsHitTestVisible = false;
                _transform = new Microsoft.UI.Xaml.Media.TranslateTransform();
                fe.RenderTransform = _transform;
                Apply(EditorBridge.CaretLine);
            });
    }

    private void Apply(CaretLineInfo info)
    {
        if (_bar is null || _transform is null)
        {
            return;
        }

        if (!info.Visible)
        {
            _bar.Visibility = Visibility.Collapsed;
            return;
        }

        var height = Math.Max(16, info.Height - 4);
        if (Math.Abs(_bar.Height - height) > 0.01)
        {
            _bar.Height = height;
        }

        _transform.Y = Math.Max(0, info.Top + 2);
        _bar.Visibility = Visibility.Visible;
    }
}
