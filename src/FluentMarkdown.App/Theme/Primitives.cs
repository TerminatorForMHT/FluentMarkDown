using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Theming;

/// <summary>跨组件复用的最小可视原语。</summary>
internal static class Prim
{
    /// <summary>内容卡片：半透明面板色 + 1px 发丝描边 + 10px 圆角，不加阴影。</summary>
    public static Element CardSurface(Element child, Palette p, string background) =>
        Border(child)
            .CornerRadius(Metrics.CardRadius)
            .Background(background)
            .WithBorder(p.Hairline, 1);

    /// <summary>卡片内分隔线：1px、两端留白，不与卡片边缘相接。</summary>
    public static Element Divider(Palette p, double inset = 12) =>
        Border(Empty()).Height(1).Background(p.Divider).Margin(left: inset, top: 0, right: inset, bottom: 0);

    /// <summary>图标字形：默认在父级容器内双向居中，避免图标按钮里字形偏上。</summary>
    public static TextBlockElement GlyphIcon(string glyph, Palette p, double size = 14, string? color = null) =>
        TextBlock(glyph)
            .FontFamily(Fonts.Icon)
            .FontSize(size)
            .Foreground(color ?? p.TextSecondary)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center);

    /// <summary>在固定高度的 Border 里让文字双向居中（TextBlock 默认文字顶对齐）。</summary>
    public static TextBlockElement Center(this TextBlockElement text) =>
        text.HAlign(HorizontalAlignment.Center).VAlign(VerticalAlignment.Center);

    /// <summary>在固定高度的 Border 里让文字垂直居中，水平方向仍由 padding/布局决定。</summary>
    public static TextBlockElement VCenter(this TextBlockElement text) =>
        text.VAlign(VerticalAlignment.Center);

    /// <summary>命中区域为透明的可点击元素。</summary>
    public static T Clickable<T>(this T el, Action handler) where T : Element =>
        el.OnTapped((_, e) =>
        {
            e.Handled = true;
            handler();
        });
}
