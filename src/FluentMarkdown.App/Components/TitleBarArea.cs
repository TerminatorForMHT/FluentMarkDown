using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record TitleBarProps(Palette P, Action OnOpenPalette, Action OnOpenSettings);

/// <summary>标题栏：品牌名 + 真实文档标签 + 右侧命令入口，全部坐在 Mica 上。</summary>
internal sealed class TitleBarArea : Component<TitleBarProps>
{
    // 持有已挂载的原生 TitleBar：Reactor 不暴露 LeftHeader，Content 槽默认居中；
    // 重渲染还会把对齐重置回默认值，因此每次渲染后用这个实例再强制一次靠左。
    private Microsoft.UI.Xaml.Controls.TitleBar? _titleBar;

    public override Element Render()
    {
        var p = Props.P;
        var (tick, bump) = UseReducer(0);
        _ = tick;

        UseEffect(
            () =>
            {
                Action handler = () => bump(value => value + 1);
                DocumentSession.Changed += handler;
                return () => DocumentSession.Changed -= handler;
            },
            Array.Empty<object>());

        // 文档开关 / 标签增减会触发重渲染，Reactor 可能把 Content 的对齐重置回居中；
        // 延迟到渲染完成再把标签按回左侧，避免宽屏下标签居中、右侧留下大片空白。
        UseEffect(
            () =>
            {
                void Apply()
                {
                    if (_titleBar is not null)
                    {
                        _titleBar.HorizontalContentAlignment = HorizontalAlignment.Left;
                    }
                }

                var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                if (queue is not null)
                {
                    queue.TryEnqueue(Apply);
                }
                else
                {
                    Apply();
                }
            },
            tick);

        var tabs = new List<Element>();

        foreach (var tab in DocumentSession.Tabs)
        {
            var active = ReferenceEquals(tab, DocumentSession.Active);
            tabs.Add(Tab(tab, active, p));
        }

        tabs.Add(AddTabButton(p));

        var right = HStack(8, SearchEntry(p, Props.OnOpenPalette), IconButton(Glyphs.Settings, p, Props.OnOpenSettings));

        return TitleBar("Fluent Markdown")
            .NoIcon()
            .Content(HStack(4, tabs.ToArray()).HAlign(HorizontalAlignment.Left))
            .RightHeader(right)
            .HorizontalContentAlignment(HorizontalAlignment.Left)
            .OnMount(fe =>
            {
                if (fe is Microsoft.UI.Xaml.Controls.TitleBar tb)
                {
                    _titleBar = tb;
                    tb.HorizontalContentAlignment = HorizontalAlignment.Left;
                }
            })
            .AutoRefreshDragRegions(true)
            .HeightOption(WindowTitleBarHeight.Tall);
    }

    private static Element Tab(DocumentTab tab, bool active, Palette p)
    {
        var label = TextBlock(tab.Title)
            .FontFamily(Fonts.Text)
            .FontSize(12.5)
            .Foreground(active ? p.TextPrimary : p.TextSecondary)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .MaxWidth(138)
            .VCenter();

        var row = HStack(6,
            tab.IsDirty ? DirtyDot(p) : null,
            label,
            active ? CloseButton(p, () => DocumentSession.CloseTab(tab.Id)) : null);

        return Border(row)
            .Height(32)
            .CornerRadius(6)
            .Background(active ? p.Layer : p.Clear)
            .WithBorder(active ? p.Hairline : p.Clear, 1)
            .Padding(left: 12, top: 0, right: 9, bottom: 0)
            .IsDragRegion(false)
            .Clickable(() => DocumentSession.Activate(tab.Id));
    }

    private static Element DirtyDot(Palette p) =>
        Border(Empty())
            .Size(5, 5)
            .CornerRadius(2.5)
            .Background(p.Accent);

    private static Element CloseButton(Palette p, Action onClick) =>
        Border(Prim.GlyphIcon(Glyphs.Close, p, 9, p.TextTertiary))
            .Size(18, 18)
            .CornerRadius(4)
            .Background(p.Clear)
            .IsDragRegion(false)
            .Clickable(onClick);

    private static Element AddTabButton(Palette p) =>
        Border(Prim.GlyphIcon(Glyphs.Add, p, 11))
            .Size(26, 26)
            .CornerRadius(6)
            .Background(p.Clear)
            .IsDragRegion(false)
            .Clickable(DocumentSession.NewTab);

    private static Element SearchEntry(Palette p, Action onSearch) =>
        Border(HStack(7,
                Prim.GlyphIcon(Glyphs.Search, p, 11, p.TextTertiary),
                TextBlock("搜索或运行命令")
                    .FontFamily(Fonts.Text)
                    .FontSize(11.5)
                    .Foreground(p.TextTertiary)
                    .VCenter(),
                TextBlock("Ctrl K")
                    .FontFamily(Fonts.Code)
                    .FontSize(10)
                    .Foreground(p.TextTertiary)
                    .VCenter()))
            .Height(26)
            .CornerRadius(6)
            .Background(p.Hover)
            .Padding(left: 10, top: 0, right: 8, bottom: 0)
            .Clickable(onSearch);

    private static Element IconButton(string glyph, Palette p, Action onClick) =>
        Border(Prim.GlyphIcon(glyph, p, 13))
            .Size(26, 26)
            .CornerRadius(6)
            .Background(p.Clear)
            .Clickable(onClick);
}
