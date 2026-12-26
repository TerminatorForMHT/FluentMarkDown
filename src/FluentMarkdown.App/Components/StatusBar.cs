using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record StatusBarProps(
    Palette P,
    bool Focus,
    ViewMode Mode,
    Action<ViewMode> SetMode,
    Action ToggleFocus,
    Action OnShowStats,
    Action OnShowConflict);

/// <summary>状态栏：真实字数、光标位置、保存时间与专注开关；专注模式下中部常驻视图切换，挂在 Mica 上。</summary>
internal sealed class StatusBar : Component<StatusBarProps>
{
    public override Element Render()
    {
        var p = Props.P;
        var (status, setStatus) = UseState(EditorBridge.Status);
        var (tick, bump) = UseReducer(0);
        _ = tick;

        UseEffect(
            () =>
            {
                Action onStatus = () => setStatus(EditorBridge.Status);
                Action onSession = () => bump(value => value + 1);

                EditorBridge.StatusChanged += onStatus;
                DocumentSession.Changed += onSession;

                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                {
                    onStatus();
                    onSession();
                });

                return () =>
                {
                    EditorBridge.StatusChanged -= onStatus;
                    DocumentSession.Changed -= onSession;
                };
            },
            Array.Empty<object>());

        var tab = DocumentSession.Active;
        var external = tab.ExternalChanged;
        var savedText = external
            ? "文件已被外部修改"
            : tab.SavedAt is { } saved ? $"已自动保存 {saved:HH:mm}" : "尚未保存";
        var dotColor = external ? p.Warning : tab.IsDirty ? p.TextTertiary : p.Success;
        var minutes = Math.Max(1, (int)Math.Ceiling(status.Words / 300.0));
        var usage = status.HasSelection
            ? $"{status.Words:N0} 字 · 已选 {status.SelectedCharacters:N0}"
            : $"{status.Words:N0} 字 · {minutes} 分钟";
        var encoding = tab.HadBom ? "UTF-8 BOM · Markdown" : "UTF-8 · Markdown";

        // 专注模式下顶部工具栏隐藏，视图切换（编辑 / 分栏 / 预览）常驻状态栏中部，不再依赖顶部悬停浮层。
        var focusSwitcher = Component<Segmented, SegmentedProps>(new SegmentedProps(
                p,
                ["编辑", "分栏", "预览"],
                (int)Props.Mode,
                index => Props.SetMode((ViewMode)index),
                AutomationSuffix: "视图",
                FontSize: 11.5,
                Height: 22,
                HorizontalPadding: 9))
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .IsVisible(Props.Focus)
            .WithKey("focus-mode-switch");

        return Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                Border(HStack(7,
                            Border(Empty())
                                .Size(6, 6)
                                .CornerRadius(3)
                                .Background(dotColor),
                            Meta(savedText, p, external ? p.Warning : null))
                        .VAlign(VerticalAlignment.Center))
                    .CornerRadius(Metrics.Radius)
                    .Background(p.Clear)
                    .Interactive(hoverFill: p.Hover, pressedScale: 0.97f)
                    .Padding(left: 4, top: 2, right: 6, bottom: 2)
                    .Margin(left: -4, top: 0, right: 0, bottom: 0)
                    .Clickable(() =>
                    {
                        if (external)
                        {
                            Props.OnShowConflict();
                        }
                    })
                    .AutomationName(external ? "文件已被外部修改，查看处理选项" : savedText)
                    .Grid(column: 0),
                focusSwitcher.Grid(column: 1),
                HStack(14,
                        Border(TextBlock(usage)
                                .FontFamily(Fonts.Text)
                                .FontSize(10.5)
                                .Foreground(p.TextTertiary)
                                .VCenter())
                            .CornerRadius(Metrics.Radius)
                            .Background(p.Clear)
                            .Interactive(hoverFill: p.Hover, pressedScale: 0.97f)
                            .Padding(left: 5, top: 2, right: 5, bottom: 2)
                            .ToolTip("查看文档统计")
                            .Clickable(Props.OnShowStats)
                            .AutomationName("查看文档统计"),
                        Meta($"Ln {status.Line}, Col {status.Column}", p),
                        Meta(encoding, p),
                        Border(TextBlock(Props.Focus ? "退出专注" : "专注")
                                .FontFamily(Fonts.Text)
                                .FontSize(10.5)
                                .Foreground(Props.Focus ? p.Accent : p.TextTertiary)
                                .VCenter())
                            .CornerRadius(Metrics.Radius)
                            .Background(p.Clear)
                            .Interactive(hoverFill: p.Hover, pressedScale: 0.97f)
                            .Padding(left: 6, top: 1, right: 6, bottom: 1)
                            .Clickable(Props.ToggleFocus)
                            .AutomationName(Props.Focus ? "退出专注模式" : "进入专注模式"))
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2))
            .Height(Metrics.StatusBarHeight)
            .Padding(left: 16, top: 0, right: 16, bottom: 0);
    }

    private static TextBlockElement Meta(string text, Palette p, string? color = null) =>
        TextBlock(text)
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .Foreground(color ?? p.TextTertiary)
            .VCenter();
}
