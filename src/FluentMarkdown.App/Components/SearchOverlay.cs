using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

internal sealed record SearchOverlayProps(
    Palette P,
    string Root,
    string DocumentTitle,
    string DocumentText,
    Action Close,
    Action<SearchHit> OpenHit);

/// <summary>
/// 工作区搜索浮层（Ctrl+Shift+F）：搜索工作区内的全部 Markdown 文件，未打开工作区时搜索当前文档。
/// 输入 140ms 防抖后在后台线程搜索，结果按文件分组显示行号与摘录，↑↓/Enter/Esc 操作。
/// </summary>
internal sealed class SearchOverlay : Component<SearchOverlayProps>
{
    private int _version;
    private DispatcherQueueTimer? _timer;
    private Action? _pendingStart;

    public override Element Render()
    {
        var p = Props.P;
        var (query, setQuery) = UseState(string.Empty);
        var (matchCase, setMatchCase) = UseState(false);
        var (hits, setHits) = UseState<IReadOnlyList<SearchHit>>(Array.Empty<SearchHit>());
        var (summary, setSummary) = UseState(string.Empty);
        var (hasResult, setHasResult) = UseState(false);
        var (searching, setSearching) = UseState(false);
        var (index, setIndex) = UseState(0);
        var (hoverKey, setHoverKey) = UseState<string?>(null);
        var hasWorkspace = !string.IsNullOrEmpty(Props.Root);

        void Apply(int version, Task<WorkspaceSearchOutcome> task)
        {
            if (version != _version || task.IsFaulted || task.IsCanceled)
            {
                return;
            }

            var outcome = task.Result;
            setHits(outcome.Hits);
            setHasResult(true);
            setSearching(false);
            setIndex(0);
            setHoverKey(null);
            if (outcome.Hits.Count == 0)
            {
                setSummary("无结果");
            }
            else
            {
                setSummary($"{outcome.Hits.Count} 处匹配 · {outcome.FilesMatched} 个文件" + (outcome.Truncated ? "（已截断）" : string.Empty));
            }
        }

        UseEffect(
            () =>
            {
                var version = ++_version;
                if (string.IsNullOrWhiteSpace(query))
                {
                    setHits(Array.Empty<SearchHit>());
                    setSummary(string.Empty);
                    setHasResult(false);
                    setSearching(false);
                    return () => { _version++; };
                }

                setSearching(true);
                var needle = query.Trim();
                var caseSensitive = matchCase;
                var root = Props.Root;
                var title = Props.DocumentTitle;
                var text = Props.DocumentText;

                void Start()
                {
                    if (version != _version)
                    {
                        return;
                    }

                    var queue = DispatcherQueue.GetForCurrentThread();
                    var work = Task.Run(() =>
                        string.IsNullOrEmpty(root)
                            ? WorkspaceSearch.SearchText(text, needle, string.Empty, title, caseSensitive)
                            : WorkspaceSearch.Search(root, needle, caseSensitive));

                    work.ContinueWith(
                        task =>
                        {
                            if (queue is not null)
                            {
                                queue.TryEnqueue(() => Apply(version, task));
                            }
                        },
                        TaskScheduler.Default);
                }

                var dispatcher = DispatcherQueue.GetForCurrentThread();
                if (dispatcher is null)
                {
                    Start();
                }
                else
                {
                    if (_timer is null)
                    {
                        _timer = dispatcher.CreateTimer();
                        _timer.IsRepeating = false;
                        _timer.Tick += (_, _) => _pendingStart?.Invoke();
                    }

                    _pendingStart = Start;
                    _timer.Stop();
                    _timer.Interval = TimeSpan.FromMilliseconds(140);
                    _timer.Start();
                }

                return () => { _version++; };
            },
            query,
            matchCase);

        void OnKeyDown(object sender, KeyRoutedEventArgs args)
        {
            switch (args.Key)
            {
                case VirtualKey.Down:
                    setIndex(Math.Clamp(index + 1, 0, Math.Max(0, hits.Count - 1)));
                    args.Handled = true;
                    break;
                case VirtualKey.Up:
                    setIndex(Math.Clamp(index - 1, 0, Math.Max(0, hits.Count - 1)));
                    args.Handled = true;
                    break;
                case VirtualKey.Enter:
                    if (hits.Count > 0)
                    {
                        var hit = hits[Math.Clamp(index, 0, hits.Count - 1)];
                        Props.Close();
                        Props.OpenHit(hit);
                    }

                    args.Handled = true;
                    break;
                case VirtualKey.Escape:
                    Props.Close();
                    args.Handled = true;
                    break;
            }
        }

        var summaryText = searching ? "搜索中…" : summary;

        var inputRow = Grid(
            columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto, GridSize.Auto, GridSize.Auto],
            rows: [GridSize.Auto],
            Prim.GlyphIcon(Glyphs.Search, p, 12, p.TextTertiary)
                .Margin(left: 12, top: 0, right: 0, bottom: 0)
                .Grid(column: 0),
            TextBox(query, value =>
                {
                    setQuery(value);
                    setIndex(0);
                })
                .PlaceholderText(hasWorkspace ? "搜索工作区" : "在当前文档中搜索")
                .AutomationName(hasWorkspace ? "搜索工作区" : "在当前文档中搜索")
                .FontSize(14)
                .OnKeyDown(OnKeyDown)
                .OnMount(box =>
                {
                    box.UseSystemFocusVisuals = false;
                    box.DispatcherQueue.TryEnqueue(() => box.Focus(FocusState.Programmatic));
                })
                .Foreground(p.TextPrimary)
                .BorderThickness(0)
                .Background(Theme.Ref("SubtleFillColorTransparentBrush"))
                .Padding(left: 10, top: 13, right: 10, bottom: 13)
                .Grid(column: 1),
            TextButton("Aa", "区分大小写", () => setMatchCase(!matchCase), p, active: matchCase)
                .Margin(left: 0, top: 0, right: 2, bottom: 0)
                .Grid(column: 2),
            TextBlock(summaryText)
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(p.TextTertiary)
                .VCenter()
                .Margin(left: 0, top: 0, right: 6, bottom: 0)
                .Grid(column: 3),
            IconButton(Glyphs.Close, "关闭搜索 (Esc)", Props.Close, p)
                .Margin(left: 0, top: 0, right: 6, bottom: 0)
                .Grid(column: 4));

        Element results;
        if (string.IsNullOrWhiteSpace(query))
        {
            results = EmptyHint(hasWorkspace ? "输入关键词搜索工作区中的 Markdown 文件" : "输入关键词搜索当前文档", p);
        }
        else if (hasResult && hits.Count == 0)
        {
            results = EmptyHint("未找到匹配内容", p);
        }
        else
        {
            var rows = new List<Element>();
            string? lastFile = null;
            for (var i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                var fileKey = string.IsNullOrEmpty(hit.Path) ? hit.RelativePath : hit.Path;
                if (!string.Equals(fileKey, lastFile, StringComparison.OrdinalIgnoreCase))
                {
                    lastFile = fileKey;
                    var label = string.IsNullOrEmpty(hit.RelativePath) ? Path.GetFileName(hit.Path) : hit.RelativePath;
                    rows.Add(FileHeader(label, p).WithKey("file:" + i + ":" + label));
                }

                var rowKey = "hit:" + i;
                var selected = i == index;
                var target = hit;
                rows.Add(HitRow(
                        target,
                        selected,
                        p,
                        hoverKey == rowKey,
                        () => setHoverKey(rowKey),
                        () => setHoverKey(null),
                        () =>
                        {
                            Props.Close();
                            Props.OpenHit(target);
                        })
                    .WithKey(rowKey));
            }

            results = ScrollView(VStack(2, rows.ToArray()))
                .MaxHeight(400)
                .Padding(left: 6, top: 6, right: 6, bottom: 6);
        }

        var card = Border(VStack(0,
                inputRow,
                Prim.Divider(p, 12),
                results,
                Prim.Divider(p, 12),
                HStack(8,
                        HintText("↑↓", "选择", p),
                        HintText("Enter", "跳转", p),
                        HintText("Esc", "关闭", p))
                    .Padding(left: 14, top: 8, right: 14, bottom: 9)))
            .Width(680)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            Border(Empty())
                .Background(p.Scrim)
                .Clickable(Props.Close)
                .FadeMotion(180)
                .Grid(row: 0, column: 0),
            card
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Top)
                .Margin(top: 88)
                .PopMotion(180)
                .Grid(row: 0, column: 0));
    }

    private static Element EmptyHint(string text, Palette p) =>
        TextBlock(text)
            .FontFamily(Fonts.Text)
            .FontSize(12)
            .Foreground(p.TextTertiary)
            .Margin(left: 14, top: 14, right: 14, bottom: 14);

    private static Element FileHeader(string label, Palette p) =>
        TextBlock(label)
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .SemiBold()
            .Foreground(p.TextSecondary)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .Margin(left: 10, top: 8, right: 10, bottom: 4);

    private static Element HitRow(
        SearchHit hit,
        bool selected,
        Palette p,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut,
        Action onClick) =>
        Border(Grid(
                columns: [GridSize.Px(52), GridSize.Star()],
                rows: [GridSize.Star()],
                TextBlock(hit.Line.ToString())
                    .FontFamily(Fonts.Code)
                    .FontSize(10.5)
                    .Foreground(selected ? p.Accent : p.TextTertiary)
                    .HAlign(HorizontalAlignment.Right)
                    .VCenter()
                    .Margin(left: 0, top: 0, right: 10, bottom: 0)
                    .Grid(column: 0),
                TextBlock(hit.Snippet)
                    .FontFamily(Fonts.Text)
                    .FontSize(12)
                    .Foreground(p.TextPrimary)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .VCenter()
                    .Grid(column: 1)))
            .Height(32)
            .CornerRadius(Metrics.Radius)
            .Background(selected ? p.AccentSoft : hovered ? p.Hover : p.Clear)
            .Interactive(pressedScale: null, pressedOpacity: 0.86f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Padding(left: 6, top: 0, right: 10, bottom: 0)
            .Clickable(onClick)
            .AutomationName($"第 {hit.Line} 行 {hit.Snippet}");

    private static Element TextButton(string label, string tip, Action onClick, Palette p, bool active = false) =>
        Border(TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(11.5)
                .Foreground(active ? p.Accent : p.TextSecondary)
                .Center())
            .Height(28)
            .MinWidth(28)
            .CornerRadius(Metrics.Radius)
            .Background(active ? p.AccentSoft : p.Clear)
            .Interactive(hoverFill: p.Hover, pressedScale: 0.94f)
            .Padding(left: 8, top: 0, right: 8, bottom: 0)
            .ToolTip(tip)
            .Clickable(onClick)
            .AutomationName(tip);

    private static Element IconButton(string glyph, string tip, Action onClick, Palette p) =>
        Border(Prim.GlyphIcon(glyph, p, 11, p.TextSecondary))
            .Size(28, 28)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover, pressedScale: 0.92f)
            .ToolTip(tip)
            .Clickable(onClick)
            .AutomationName(tip);

    private static Element HintText(string key, string label, Palette p) =>
        HStack(4,
            Border(TextBlock(key)
                    .FontFamily(Fonts.Code)
                    .FontSize(9.5)
                    .Foreground(p.TextTertiary)
                    .Center())
                .CornerRadius(Metrics.Radius)
                .Background(p.Hover)
                .Padding(left: 5, top: 1, right: 5, bottom: 1),
            TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(10)
                .Foreground(p.TextTertiary)
                .VCenter());
}
