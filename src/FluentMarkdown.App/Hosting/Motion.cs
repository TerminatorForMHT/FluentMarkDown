using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace FluentMarkdown.App.Hosting;

/// <summary>
/// Fluent 动效工具：窗口入场、面板显隐、视图切换与布局变动过渡，全部走 Composition。
/// 曲线遵循 Fluent Design：标准 cubic-bezier(0.4, 0, 0.2, 1)、减速 cubic-bezier(0.1, 0.9, 0.2, 1)。
/// 尊重系统“减少动画”设置（由 Shell 通过 UseReducedMotion 同步）。
/// </summary>
internal static class Motion
{
    /// <summary>快反馈曲线：悬停 / 按压 120ms 标准缓动。</summary>
    public static readonly Curve FastCurve = Curve.Ease(120, Easing.CubicBezier(0.4f, 0f, 0.2f, 1f));

    /// <summary>标准曲线：浮层与小控件入场 200ms 标准缓动。</summary>
    public static readonly Curve StandardCurve = Curve.Ease(200, Easing.CubicBezier(0.4f, 0f, 0.2f, 1f));

    private static bool? _reducedMotion;

    /// <summary>Shell 渲染时把系统的“减少动画”状态同步进来，供无上下文的静态辅助处判断是否附加动效。</summary>
    public static void SyncReducedMotion(bool reduced) => _reducedMotion = reduced;

    /// <summary>当前是否允许播放动效：尊重系统“减少动画”设置。</summary>
    public static bool AnimationsEnabled
    {
        get
        {
            if (_reducedMotion is { } reduced)
            {
                return !reduced;
            }

            try
            {
                return new UISettings().AnimationsEnabled;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>视图模式切换：内容区 160ms 淡入（不位移）。</summary>
    public static void FadeIn(FrameworkElement element, int milliseconds = 160)
    {
        if (!AnimationsEnabled)
        {
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.4f, 0f),
                new Vector2(0.2f, 1f));

            visual.Opacity = 0f;

            var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.InsertKeyFrame(1f, 1f, easing);
            opacity.Duration = TimeSpan.FromMilliseconds(milliseconds);
            visual.StartAnimation("Opacity", opacity);
        }
        catch
        {
            // 动效失败不影响布局与输入。
        }
    }

    /// <summary>连续变化（面板增删后的幸存卡片、主题切换、文档切换）：从 0.55 淡入到 1，柔和掩盖布局跳变。</summary>
    public static void Soften(FrameworkElement element, int milliseconds = 180)
    {
        if (!AnimationsEnabled)
        {
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 1f));

            visual.Opacity = 0.55f;

            var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.InsertKeyFrame(1f, 1f, easing);
            opacity.Duration = TimeSpan.FromMilliseconds(milliseconds);
            visual.StartAnimation("Opacity", opacity);
        }
        catch
        {
            // 动效失败不影响布局与输入。
        }
    }

    /// <summary>
    /// 面板入场：从 (dx, dy) 偏移滑入并淡入到原位。平移用 visual.Properties 的 Translation，
    /// 不改动 XAML 布局偏移，因此不会挤动相邻卡片，也不参与 Grid 重排。
    /// </summary>
    public static void Reveal(
        FrameworkElement element,
        float dx,
        float dy,
        int milliseconds = 280,
        int delayMilliseconds = 0,
        float fromOpacity = 0f)
    {
        if (!AnimationsEnabled)
        {
            return;
        }

        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 1f));
            var duration = TimeSpan.FromMilliseconds(milliseconds);
            var delay = TimeSpan.FromMilliseconds(delayMilliseconds);

            visual.Properties.InsertVector3("Translation", new Vector3(dx, dy, 0f));
            var translation = compositor.CreateVector3KeyFrameAnimation();
            translation.InsertKeyFrame(1f, Vector3.Zero, easing);
            translation.Duration = duration;
            translation.DelayTime = delay;
            visual.Properties.StartAnimation("Translation", translation);

            if (fromOpacity < 1f)
            {
                visual.Opacity = fromOpacity;
                var opacity = compositor.CreateScalarKeyFrameAnimation();
                opacity.InsertKeyFrame(1f, 1f, easing);
                opacity.Duration = duration;
                opacity.DelayTime = delay;
                visual.StartAnimation("Opacity", opacity);
            }
        }
        catch
        {
            // 动效失败不影响布局与输入。
        }
    }

    /// <summary>
    /// 沿 X 轴平移（合成 Translation，不参与布局）：开关滑块等状态切换的位移过渡；
    /// animate=false 时立即到位（首次渲染初始化）。
    /// </summary>
    public static void TranslateX(FrameworkElement? element, float x, int milliseconds = 160, bool animate = true)
    {
        if (element is null)
        {
            return;
        }

        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var target = new Vector3(x, 0f, 0f);
            if (!animate || !AnimationsEnabled || milliseconds <= 0)
            {
                visual.Properties.StopAnimation("Translation");
                visual.Properties.InsertVector3("Translation", target);
                return;
            }

            var compositor = visual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.4f, 0f),
                new Vector2(0.2f, 1f));
            var translation = compositor.CreateVector3KeyFrameAnimation();
            translation.InsertKeyFrame(1f, target, easing);
            translation.Duration = TimeSpan.FromMilliseconds(milliseconds);
            visual.Properties.StartAnimation("Translation", translation);
        }
        catch
        {
            // 动效失败不影响交互。
        }
    }

    /// <summary>合成层不透明度过渡：开关开态填充层淡入淡出；animate=false 时立即到位。</summary>
    public static void FadeTo(FrameworkElement? element, float opacity, int milliseconds = 160, bool animate = true)
    {
        if (element is null)
        {
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            if (!animate || !AnimationsEnabled || milliseconds <= 0)
            {
                visual.Opacity = opacity;
                return;
            }

            var compositor = visual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.4f, 0f),
                new Vector2(0.2f, 1f));
            var animation = compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(1f, opacity, easing);
            animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
            visual.StartAnimation("Opacity", animation);
        }
        catch
        {
            // 动效失败不影响交互。
        }
    }

    public static void PlayEntrance(FrameworkElement element)
    {
        if (!AnimationsEnabled)
        {
            return;
        }

        if (element.IsLoaded)
        {
            Start(element);
            return;
        }

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            element.Loaded -= OnLoaded;
            Start(element);
        }

        element.Loaded += OnLoaded;
    }

    private static void Start(FrameworkElement element)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.4f, 0f),
                new Vector2(0.2f, 1f));
            var duration = TimeSpan.FromMilliseconds(550);

            visual.CenterPoint = new Vector3(
                (float)(element.ActualWidth / 2),
                (float)(element.ActualHeight / 2),
                0f);

            visual.Offset = new Vector3(0f, 14f, 0f);
            visual.Opacity = 0f;
            visual.Scale = new Vector3(0.988f, 0.988f, 1f);

            var offset = compositor.CreateVector3KeyFrameAnimation();
            offset.InsertKeyFrame(1f, Vector3.Zero, easing);
            offset.Duration = duration;
            visual.StartAnimation("Offset", offset);

            var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.InsertKeyFrame(1f, 1f, easing);
            opacity.Duration = duration;
            visual.StartAnimation("Opacity", opacity);

            var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(1f, Vector3.One, easing);
            scale.Duration = duration;
            visual.StartAnimation("Scale", scale);
        }
        catch
        {
            // 动效失败不影响布局与输入。
        }
    }
}
