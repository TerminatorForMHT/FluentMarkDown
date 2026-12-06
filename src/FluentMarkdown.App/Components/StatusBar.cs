using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record StatusBarProps(Palette P, bool Focus, Action ToggleFocus);

/// <summary>状态栏：真实字数、光标位置、保存时间与专注开关，挂在 Mica 上。</summary>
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
        var savedText = tab.SavedAt is { } saved ? $"已自动保存 {saved:HH:mm}" : "尚未保存";
        var minutes = Math.Max(1, (int)Math.Ceiling(status.Words / 300.0));
        var encoding = tab.HadBom ? "UTF-8 BOM · Markdown" : "UTF-8 · Markdown";

        return Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                HStack(7,
                        Border(Empty())
                            .Size(6, 6)
                            .CornerRadius(3)
                            .Background(tab.IsDirty ? p.TextTertiary : p.Success),
                        Meta(savedText, p))
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                Border(Empty()).Grid(column: 1),
                HStack(14,
                        Meta($"{status.Words:N0} 字 · {minutes} 分钟", p),
                        Meta($"Ln {status.Line}, Col {status.Column}", p),
                        Meta(encoding, p),
                        Border(TextBlock(Props.Focus ? "退出专注" : "专注")
                                .FontFamily(Fonts.Text)
                                .FontSize(10.5)
                                .Foreground(Props.Focus ? p.Accent : p.TextTertiary)
                                .VCenter())
                            .CornerRadius(4)
                            .Background(p.Clear)
                            .Padding(left: 6, top: 1, right: 6, bottom: 1)
                            .Clickable(Props.ToggleFocus))
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2))
            .Height(Metrics.StatusBarHeight)
            .Padding(left: 16, top: 0, right: 16, bottom: 0);
    }

    private static TextBlockElement Meta(string text, Palette p) =>
        TextBlock(text)
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .Foreground(p.TextTertiary)
            .VCenter();
}
