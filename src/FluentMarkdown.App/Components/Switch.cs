using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record SwitchProps(
    Palette P,
    bool IsOn,
    Action OnToggle,
    string AutomationName);

/// <summary>
/// Fluent 风格开关：40×20 胶囊轨道 + 14×14 圆形滑块。
/// 开态强调色填充层以合成 Opacity 淡入淡出，滑块以合成 Translation 平移（不参与布局）；
/// 轨道外框承担悬停底色（fill.hover）与按压反馈，AutomationName 暴露“已开启 / 已关闭”状态。
/// </summary>
internal sealed class Switch : Component<SwitchProps>
{
    // 轨道内容区宽 38（40 − 左右各 1 px 描边），滑块左右各留 3 px：38 − 6 − 14 = 18。
    private const float ThumbTravel = 18f;

    private FrameworkElement? _thumb;
    private FrameworkElement? _fill;
    private bool _initialized;
    private bool _lastOn;

    public override Element Render()
    {
        var p = Props.P;
        var on = Props.IsOn;

        // 状态切换：滑块平移 + 开态填充层淡入淡出（160 ms 标准曲线）；首次挂载由 OnMount 直接定位。
        UseEffect(
            () =>
            {
                var animate = _initialized && _lastOn != on;
                _initialized = true;
                _lastOn = on;
                Motion.TranslateX(_thumb, on ? ThumbTravel : 0f, 160, animate);
                Motion.FadeTo(_fill, on ? 1f : 0f, 160, animate);
            },
            on);

        var fill = Border(Empty())
            .CornerRadius(Metrics.Radius)
            .Background(p.Accent)
            .IsHitTestVisible(false)
            .OnMount(fe =>
            {
                _fill = fe as FrameworkElement;
                Motion.FadeTo(_fill, on ? 1f : 0f, 0, animate: false);
            })
            .Grid(row: 0, column: 0);

        var thumb = Border(Empty())
            .Size(14, 14)
            .CornerRadius(Metrics.Radius)
            .Background(on ? (p.IsDark ? p.Base : p.Card) : p.TextSecondary)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Center)
            .Margin(left: 3, top: 0, right: 0, bottom: 0)
            .IsHitTestVisible(false)
            .OnMount(fe =>
            {
                _thumb = fe as FrameworkElement;
                Motion.TranslateX(_thumb, on ? ThumbTravel : 0f, 0, animate: false);
            })
            .Grid(row: 0, column: 0);

        return Border(Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Star()],
                    fill,
                    thumb))
            .Width(40)
            .Height(20)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .WithBorder(on ? p.Accent : p.StrongStroke, 1)
            .Interactive(hoverFill: p.Hover, pressedScale: 0.94f)
            .Clickable(() => Props.OnToggle())
            .AutomationName(Props.AutomationName);
    }
}
