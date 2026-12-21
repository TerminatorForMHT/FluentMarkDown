using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using XControls = Microsoft.UI.Xaml.Controls;
using XMedia = Microsoft.UI.Xaml.Media;

/// <summary>跨组件复用的最小可视原语与 Fluent 动效助手。</summary>
internal static class Prim
{
    /// <summary>内容卡片：半透明面板色 + 1px 发丝描边 + 8px 圆角（对齐系统窗口边框圆角），不加阴影。</summary>
    public static Element CardSurface(Element child, Palette p, string background) =>
        Border(child)
            .CornerRadius(Metrics.Radius)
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

    /// <summary>
    /// Fluent 交互反馈：悬停底色与按压轻微缩小 / 变淡（Composition 驱动，零重渲染）。
    /// 只用于底色恒定的控件；底色随选中状态或主题变化的控件请在组件内维护 hovered 状态，仅用本方法做按压反馈。
    /// 注意：Reactor 预览版的 InteractionStates 回到 Normal 状态时会无条件把 Visual.Offset 动画到 0，
    /// 覆盖 XAML 布局偏移（Grid 第 2 列起的元素会跑回父级原点），且松开后 PointerOver 不还原 Scale；
    /// 这里只驱动 Composition 的 Scale / Opacity，绝不触碰 Offset。悬停进入 / 离开走原生事件订阅，
    /// 不占用组件常用的 OnPointerEntered / OnPointerExited 槽位；同一元素上请勿再挂
    /// OnPointerMoved / OnPointerPressed / OnPointerReleased / OnPointerCaptureLost / OnPointerCanceled。
    /// </summary>
    public static T Interactive<T>(
        this T el,
        string? hoverFill = null,
        float hoverOpacity = 1f,
        float? pressedScale = 0.96f,
        float? pressedOpacity = 0.86f) where T : Element
    {
        if (!Motion.AnimationsEnabled)
        {
            return el;
        }

        var cfg = new FeedbackConfig(
            hoverFill is null ? null : BrushHelper.Parse(hoverFill),
            hoverOpacity < 1f ? hoverOpacity : 1f,
            pressedScale,
            pressedOpacity);

        return el
            .OnMount(fe => AttachFeedback(fe, cfg))
            .OnUnmount(DetachFeedback)
            .OnPointerMoved((sender, _) => { SyncFeedback(sender, cfg); })
            .OnPointerPressed((sender, _) => PressFeedback(sender, cfg))
            .OnPointerReleased((sender, _) => ReleaseFeedback(sender, cfg))
            .OnPointerCaptureLost((sender, _) => AbortFeedback(sender, cfg))
            .OnPointerCanceled((sender, _) => AbortFeedback(sender, cfg));
    }

    /// <summary>条件渲染浮层的入场 / 退场：淡入 + 沿指定边缘短距离滑入（标准 200ms 缓动）。</summary>
    public static T OverlayMotion<T>(this T el, Edge edge, int milliseconds = 200) where T : Element =>
        Motion.AnimationsEnabled
            ? el.Transition(
                Transition.Fade + Transition.Slide(edge),
                Curve.Ease(milliseconds, Easing.CubicBezier(0.4f, 0f, 0.2f, 1f)))
            : el;

    /// <summary>条件渲染的小浮层入场 / 退场：淡入 + 轻微放大到原尺寸。</summary>
    public static T PopMotion<T>(this T el, int milliseconds = 160) where T : Element =>
        Motion.AnimationsEnabled
            ? el.Transition(
                Transition.Fade + Transition.Scale(0.94f),
                Curve.Ease(milliseconds, Easing.CubicBezier(0.4f, 0f, 0.2f, 1f)))
            : el;

    /// <summary>条件渲染元素的纯淡入淡出（遮罩、提示条等）。</summary>
    public static T FadeMotion<T>(this T el, int milliseconds = 160) where T : Element =>
        Motion.AnimationsEnabled
            ? el.Transition(
                Transition.Fade,
                Curve.Ease(milliseconds, Easing.CubicBezier(0.4f, 0f, 0.2f, 1f)))
            : el;

    /// <summary>键控列表的布局过渡：项增删 / 重排时，保留项的位移在合成层平滑跟随。
    /// 只用于不在 ScrollView 内的列表：Reactor 预览版把 LayoutAnimation 放进 ScrollView 会在启动时触发原生崩溃。</summary>
    public static T ListMotion<T>(this T el, int milliseconds = 220) where T : Element =>
        Motion.AnimationsEnabled ? el.LayoutAnimation(TimeSpan.FromMilliseconds(milliseconds)) : el;

    // ---- Interactive 反馈实现：Composition 的 Scale / Opacity，绝不写 Offset ----

    private sealed record FeedbackConfig(
        XMedia.Brush? HoverBrush,
        float HoverOpacity,
        float? PressedScale,
        float? PressedOpacity);

    private sealed class FeedbackState
    {
        public FeedbackState(FeedbackConfig config) => Config = config;

        public FeedbackConfig Config { get; set; }

        public bool Hovered { get; set; }

        public bool Pressed { get; set; }

        public bool FillOverridden { get; set; }

        public XMedia.Brush? NormalFill { get; set; }

        public XMedia.Brush? AppliedFill { get; set; }

        public bool ApplyingFill { get; set; }

        public DependencyProperty? WatchedProperty { get; set; }

        public long WatchToken { get; set; }
    }

    // WinUI 3 的托管包装（RCW）会被 GC 回收并在下次回调时重建，按对象身份做 key 的 ConditionalWeakTable
    // 会在运行期失效；状态改挂在元素的附加属性上（原生属性存储），任意包装实例都能取到同一个 FeedbackState。
    private static readonly DependencyProperty FeedbackProperty =
        DependencyProperty.RegisterAttached("Feedback", typeof(FeedbackState), typeof(Prim), new PropertyMetadata(null));

    private static Compositor? _easingCompositor;
    private static CompositionEasingFunction? _fastEasing;

    private static void AttachFeedback(FrameworkElement fe, FeedbackConfig cfg)
    {
        var state = new FeedbackState(cfg);
        fe.SetValue(FeedbackProperty, state);
        if (BackgroundPropertyOf(fe) is { } dp)
        {
            state.WatchedProperty = dp;
            state.WatchToken = fe.RegisterPropertyChangedCallback(dp, OnFeedbackBackgroundChanged);
        }

        fe.PointerEntered -= OnFeedbackPointerEntered;
        fe.PointerEntered += OnFeedbackPointerEntered;
        fe.PointerExited -= OnFeedbackPointerExited;
        fe.PointerExited += OnFeedbackPointerExited;
    }

    private static void DetachFeedback(FrameworkElement fe)
    {
        fe.PointerEntered -= OnFeedbackPointerEntered;
        fe.PointerExited -= OnFeedbackPointerExited;
        if (fe.GetValue(FeedbackProperty) is FeedbackState state && state.WatchedProperty is { } dp)
        {
            fe.UnregisterPropertyChangedCallback(dp, state.WatchToken);
            state.WatchedProperty = null;
        }

        fe.ClearValue(FeedbackProperty);
    }

    private static DependencyProperty? BackgroundPropertyOf(FrameworkElement fe) => fe switch
    {
        XControls.Border => XControls.Border.BackgroundProperty,
        XControls.Panel => XControls.Panel.BackgroundProperty,
        XControls.Control => XControls.Control.BackgroundProperty,
        _ => null,
    };

    /// <summary>
    /// Reactor 每次重渲染都用新建的 Brush 重写 Background（实例必不相等），会把悬停底色覆盖掉。
    /// 监听底色属性：仍处于悬停时记住新的常规底色并立即叠回悬停底色。
    /// </summary>
    private static void OnFeedbackBackgroundChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (sender is not FrameworkElement fe
            || fe.GetValue(FeedbackProperty) is not FeedbackState state
            || state.ApplyingFill
            || !state.Hovered)
        {
            return;
        }

        if (!TryGetFill(fe, out var current, out var apply))
        {
            return;
        }

        state.NormalFill = current;
        if (state.Config.HoverBrush is not { } brush || SameBrush(current, brush))
        {
            return;
        }

        state.FillOverridden = true;
        state.AppliedFill = brush;
        ApplyFill(state, apply, brush);
    }

    private static void ApplyFill(FeedbackState state, Action<XMedia.Brush?>? apply, XMedia.Brush? brush)
    {
        state.ApplyingFill = true;
        try
        {
            apply!(brush);
        }
        finally
        {
            state.ApplyingFill = false;
        }
    }

    private static void OnFeedbackPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.GetValue(FeedbackProperty) is not FeedbackState state)
        {
            return;
        }

        state.Hovered = true;
        state.Pressed = false;
        ApplyHoverFill(fe, state);
        AnimateFeedback(fe, 1f, state.Config.HoverOpacity);
    }

    private static void OnFeedbackPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.GetValue(FeedbackProperty) is not FeedbackState state)
        {
            return;
        }

        state.Hovered = false;
        state.Pressed = false;
        RestoreFill(fe, state);
        AnimateFeedback(fe, 1f, 1f);
    }

    private static FeedbackState? SyncFeedback(object sender, FeedbackConfig cfg)
    {
        if (sender is not FrameworkElement fe || fe.GetValue(FeedbackProperty) is not FeedbackState state)
        {
            return null;
        }

        if (!SameConfig(state.Config, cfg))
        {
            state.Config = cfg;
            if (state.Hovered
                && cfg.HoverBrush is { } brush
                && TryGetFill(fe, out var current, out var apply)
                && !SameBrush(current, brush))
            {
                state.FillOverridden = true;
                state.AppliedFill = brush;
                ApplyFill(state, apply, brush);
            }
        }

        return state;
    }

    private static void PressFeedback(object sender, FeedbackConfig cfg)
    {
        if (sender is not FrameworkElement fe || SyncFeedback(sender, cfg) is not { } state)
        {
            return;
        }

        state.Pressed = true;
        AnimateFeedback(fe, cfg.PressedScale ?? 1f, cfg.PressedOpacity ?? cfg.HoverOpacity);
    }

    private static void ReleaseFeedback(object sender, FeedbackConfig cfg)
    {
        if (sender is not FrameworkElement fe || SyncFeedback(sender, cfg) is not { } state)
        {
            return;
        }

        state.Pressed = false;
        AnimateFeedback(fe, 1f, state.Hovered ? state.Config.HoverOpacity : 1f);
    }

    private static void AbortFeedback(object sender, FeedbackConfig cfg)
    {
        if (sender is not FrameworkElement fe || SyncFeedback(sender, cfg) is not { } state)
        {
            return;
        }

        state.Pressed = false;
        AnimateFeedback(fe, 1f, state.Hovered ? state.Config.HoverOpacity : 1f);
    }

    private static bool SameConfig(FeedbackConfig a, FeedbackConfig b) =>
        a.HoverOpacity == b.HoverOpacity
        && a.PressedScale == b.PressedScale
        && a.PressedOpacity == b.PressedOpacity
        && SameBrush(a.HoverBrush, b.HoverBrush);

    private static bool SameBrush(XMedia.Brush? a, XMedia.Brush? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        return a is XMedia.SolidColorBrush sa && b is XMedia.SolidColorBrush sb && sa.Color == sb.Color;
    }

    private static bool TryGetFill(FrameworkElement fe, out XMedia.Brush? current, out Action<XMedia.Brush?>? apply)
    {
        switch (fe)
        {
            case XControls.Border border:
                current = border.Background;
                apply = brush => border.Background = brush;
                return true;
            case XControls.Panel panel:
                current = panel.Background;
                apply = brush => panel.Background = brush;
                return true;
            case XControls.Control control:
                current = control.Background;
                apply = brush => control.Background = brush;
                return true;
            default:
                current = null;
                apply = null;
                return false;
        }
    }

    private static void ApplyHoverFill(FrameworkElement fe, FeedbackState state)
    {
        if (state.Config.HoverBrush is not { } brush || !TryGetFill(fe, out var current, out var apply))
        {
            return;
        }

        if (SameBrush(current, brush))
        {
            return;
        }

        state.FillOverridden = true;
        state.NormalFill = current;
        state.AppliedFill = brush;
        ApplyFill(state, apply, brush);
    }

    private static void RestoreFill(FrameworkElement fe, FeedbackState state)
    {
        if (!state.FillOverridden)
        {
            return;
        }

        state.FillOverridden = false;
        var applied = state.AppliedFill;
        var normal = state.NormalFill;
        state.AppliedFill = null;
        state.NormalFill = null;

        // 仅当背景仍是我们覆盖的那一层时才还原，避免覆盖主题切换等重渲染写入的新底色。
        if (TryGetFill(fe, out var current, out var apply) && SameBrush(current, applied))
        {
            ApplyFill(state, apply, normal);
        }
    }

    private static void AnimateFeedback(FrameworkElement fe, float scale, float opacity)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(fe);
            var compositor = visual.Compositor;

            if (fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                visual.CenterPoint = new Vector3((float)(fe.ActualWidth / 2), (float)(fe.ActualHeight / 2), 0f);
            }

            if (!ReferenceEquals(_easingCompositor, compositor) || _fastEasing is null)
            {
                _easingCompositor = compositor;
                _fastEasing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
            }

            var easing = _fastEasing;
            var duration = TimeSpan.FromMilliseconds(120);

            var scaleAnimation = compositor.CreateVector3KeyFrameAnimation();
            scaleAnimation.InsertKeyFrame(1f, new Vector3(scale, scale, 1f), easing);
            scaleAnimation.Duration = duration;
            visual.StartAnimation("Scale", scaleAnimation);

            var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
            opacityAnimation.InsertKeyFrame(1f, opacity, easing);
            opacityAnimation.Duration = duration;
            visual.StartAnimation("Opacity", opacityAnimation);
        }
        catch (Exception)
        {
            // 动效失败不影响交互与布局。
        }
    }
}
