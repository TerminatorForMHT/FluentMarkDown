using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Theming;

internal sealed record TitleBarProps(
    Palette P,
    bool Dark,
    double WindowWidth,
    Action OnOpenPalette,
    Action ToggleTheme);

/// <summary>
/// 标题栏：外观参考 Windows 设置界面。原生 TitleBar 提供拖拽区与系统按钮；
/// 左侧品牌名、居中的白色胶囊搜索框（宽约窗口 20%）与右侧主题切换按钮都放在 TitleBar.Content 内
/// （交互控件会被自动排除出拖拽区），并把内容槽位扩展到整条标题栏宽度，
/// 让搜索框相对窗口严格居中、右侧按钮紧邻系统按钮。设置与关于入口已移至侧栏底部。
/// </summary>
internal sealed class TitleBarArea : Component<TitleBarProps>
{
    /// <summary>右侧按钮组距窗口右边缘的留白：3 个 48 DIP 系统按钮 + 8 DIP 间隙。</summary>
    private const double CaptionReserve = 152;

    public override Element Render()
    {
        var p = Props.P;
        var (searchHovered, setSearchHovered) = UseState(false);
        // 参考 Windows 设置：搜索框宽度约为窗口宽度的 20%，窄窗口保底 260，宽屏封顶 520。
        var searchWidth = Math.Clamp(Props.WindowWidth * 0.2, 260, 520);

        var brand = HStack(8,
                Image(AppInfo.IconPngUri)
                    .Size(20, 20)
                    .AccessibilityHidden(),
                TextBlock("Fluent Markdown")
                    .FontFamily(Fonts.Text)
                    .FontSize(14)
                    .SemiBold()
                    .Foreground(p.TextPrimary)
                    .VAlign(VerticalAlignment.Center))
            .VAlign(VerticalAlignment.Center)
            .HAlign(HorizontalAlignment.Left)
            .Margin(left: 16, top: 0, right: 0, bottom: 0)
            .IsHitTestVisible(false);

        var right = HStack(2,
            IconButton(
                Props.Dark ? Glyphs.Sun : Glyphs.Moon,
                p,
                Props.Dark ? "切换到浅色主题" : "切换到深色主题",
                Props.ToggleTheme));

        var content = Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                brand.Grid(row: 0, column: 0),
                SearchEntry(
                        p,
                        Props.OnOpenPalette,
                        searchWidth,
                        searchHovered,
                        () => setSearchHovered(true),
                        () => setSearchHovered(false))
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(row: 0, column: 0),
                right
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Margin(left: 0, top: 0, right: CaptionReserve, bottom: 0)
                    .Grid(row: 0, column: 0))
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(ExpandToTitleBar);

        return TitleBar(string.Empty)
            .NoIcon()
            .Content(content)
            .AutoRefreshDragRegions(true)
            .HeightOption(WindowTitleBarHeight.Tall);
    }

    /// <summary>
    /// TitleBar 模板里的 ContentPresenter 水平居中且按内容自适应宽度，内容槽位只在
    /// 「标题与右侧预留区」之间居中，导致搜索框偏左。挂载后先把 ContentPresenter 改为拉伸铺满星列，
    /// 等布局稳定后再用负边距抵消槽位左右留白，让内容容器铺满整条标题栏，从而居中与靠右都精确成立。
    /// </summary>
    private static void ExpandToTitleBar(object fe)
    {
        if (fe is not FrameworkElement content)
        {
            return;
        }

        var expanded = false;

        void Calibrate()
        {
            if (expanded || content.ActualWidth <= 0)
            {
                return;
            }

            FrameworkElement? titleBar = null;
            ContentPresenter? presenter = null;
            for (DependencyObject? cur = VisualTreeHelper.GetParent(content); cur is not null; cur = VisualTreeHelper.GetParent(cur))
            {
                if (cur is ContentPresenter cp && presenter is null)
                {
                    presenter = cp;
                }
                else if (cur is Microsoft.UI.Xaml.Controls.TitleBar tb)
                {
                    titleBar = tb;
                    break;
                }
            }

            if (titleBar is null || presenter is null || titleBar.ActualWidth <= 0)
            {
                return;
            }

            if (presenter.HorizontalAlignment != HorizontalAlignment.Stretch)
            {
                presenter.HorizontalAlignment = HorizontalAlignment.Stretch;
                presenter.SizeChanged += (_, _) => Calibrate();
                presenter.DispatcherQueue.TryEnqueue(Calibrate);
                return;
            }

            // 拉伸后的布局还没落定时 presenter 与内容的宽度不一致，继续等 SizeChanged。
            if (presenter.ActualWidth <= 0 || Math.Abs(content.ActualWidth - presenter.ActualWidth) > 1)
            {
                return;
            }

            var origin = content.TransformToVisual(titleBar).TransformPoint(new Point(0, 0));
            var rightReserve = titleBar.ActualWidth - origin.X - content.ActualWidth;
            if (origin.X < -0.5 || rightReserve < -0.5)
            {
                return;
            }

            expanded = true;
            content.Margin = new Thickness(-origin.X, 0, -rightReserve, 0);
        }

        content.Loaded += (_, _) => Calibrate();
        content.SizeChanged += (_, _) => Calibrate();
    }

    private static Element SearchEntry(
        Palette p,
        Action onSearch,
        double width,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut) =>
        Border(Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                Prim.GlyphIcon(Glyphs.Search, p, 13, p.TextSecondary)
                    .Grid(column: 0),
                TextBlock("搜索或运行命令")
                    .FontFamily(Fonts.Text)
                    .FontSize(13)
                    .Foreground(p.TextSecondary)
                    .VAlign(VerticalAlignment.Center)
                    .Margin(left: 8, top: 0, right: 8, bottom: 0)
                    .Grid(column: 1),
                TextBlock("Ctrl K")
                    .FontFamily(Fonts.Code)
                    .FontSize(10.5)
                    .Foreground(p.TextTertiary)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2)))
            .Width(width)
            .Height(32)
            .CornerRadius(16)
            .Background(p.Card)
            .WithBorder(hovered ? p.StrongStroke : p.Hairline, 1)
            .Interactive(pressedScale: 0.985f, pressedOpacity: 0.94f)
            .Padding(left: 12, top: 0, right: 12, bottom: 0)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Clickable(onSearch)
            .AutomationName("打开命令面板")
            .IsDragRegion(false);

    private static Element IconButton(
        string glyph,
        Palette p,
        string automationName,
        Action onClick) =>
        Border(Prim.GlyphIcon(glyph, p, 15, p.TextSecondary))
            .Size(32, 32)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover)
            .Clickable(onClick)
            .AutomationName(automationName)
            .IsDragRegion(false);
}
