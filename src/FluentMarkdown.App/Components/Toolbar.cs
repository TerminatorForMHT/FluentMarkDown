using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record ToolbarProps(
    Palette P,
    ViewMode Mode,
    Action<ViewMode> SetMode,
    bool AiVisible,
    bool AiOpen,
    Action ToggleAi,
    double TabsInset);

/// <summary>工具栏：左侧为打开文件 / 打开文件夹，中部为文档标签条，
/// 右侧为 AI 入口（仅设置中打开显示开关且配置就绪时出现）+ 视图三段控件，透明浮于 Mica。</summary>
internal sealed class Toolbar : Component<ToolbarProps>
{
    public override Element Render()
    {
        var p = Props.P;
        var (hoverKey, setHoverKey) = UseState<string?>(null);

        // 标签条左边界对齐编辑卡片左边界（TabsInset）。中间列起点 = 左侧内边距 12 + 两个 32 px 按钮 + 4 px 间距 = 80 px；
        // 侧栏收起时 TabsInset=12，标签条退到左侧按钮组右侧并保留 8 px 最小间距，其余情况保留 4 px 最小间距。
        // 直接由属性推导，避免依赖布局时序导致专注模式退出后偏移量停留在旧值。
        const double leftColumnStart = 12 + 32 + 4 + 32;
        var minGap = Props.TabsInset <= 12 ? 8 : 4;
        var tabsOffset = Math.Max(minGap, Props.TabsInset - leftColumnStart);

        var left = HStack(4,
            IconButton(
                Glyphs.OpenFile,
                p,
                "打开文件",
                () => _ = DocumentSession.OpenAsync(),
                tooltip: "打开文件 (Ctrl+O)"),
            IconButton(
                Glyphs.Folder,
                p,
                "打开文件夹",
                () => _ = DocumentSession.OpenFolderAsync(),
                tooltip: "打开文件夹"));

        var tabs = new List<Element>();

        foreach (var tab in DocumentSession.Tabs)
        {
            var active = ReferenceEquals(tab, DocumentSession.Active);
            var key = "tab:" + tab.Id;
            tabs.Add(Tab(tab, active, p, hoverKey == key, () => setHoverKey(key), () => setHoverKey(null)));
        }

        tabs.Add(AddTabButton(p));

        var tabsRow = HStack(4, tabs.ToArray())
            .ListMotion(200)
            .Margin(left: tabsOffset, top: 0, right: 0, bottom: 0)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Center);

        var rightItems = new List<Element>();
        if (Props.AiVisible)
        {
            rightItems.Add(AiEntry(p, Props.AiOpen, Props.ToggleAi, hoverKey == "ai", () => setHoverKey("ai"), () => setHoverKey(null)));
        }

        rightItems.Add(Component<Segmented, SegmentedProps>(new SegmentedProps(
                p,
                ["编辑", "分栏", "预览"],
                (int)Props.Mode,
                index => Props.SetMode((ViewMode)index),
                AutomationSuffix: "视图"))
            .WithKey("mode-switch"));
        var right = HStack(6, rightItems.ToArray());

        return Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                left.Grid(column: 0),
                tabsRow.Grid(column: 1),
                right.Grid(column: 2))
            .Height(Metrics.ToolbarHeight)
            .Padding(left: 12, top: 0, right: 12, bottom: 0);
    }

    private static Element Tab(DocumentTab tab, bool active, Palette p, bool hovered, Action onHoverIn, Action onHoverOut)
    {
        var label = TextBlock(tab.Title)
            .FontFamily(Fonts.Text)
            .FontSize(13)
            .Foreground(active ? p.TextPrimary : p.TextSecondary)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .MaxWidth(150)
            .VCenter();

        var row = HStack(6,
            tab.IsDirty ? DirtyDot(p) : null,
            label,
            active ? CloseButton(p, tab.Title, () => DocumentSession.CloseTab(tab.Id)) : null);

        var element = Border(row)
            .Height(34)
            .CornerRadius(Metrics.Radius)
            .Background(active ? p.Layer : hovered ? p.Hover : p.Clear)
            .WithBorder(active ? p.Hairline : p.Clear, 1)
            .Padding(left: 12, top: 0, right: 9, bottom: 0)
            .Interactive(pressedScale: 0.98f, pressedOpacity: 0.9f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Clickable(() => DocumentSession.Activate(tab.Id))
            .AutomationName($"切换到 {tab.Title}")
            .WithKey("tab:" + tab.Id)
            .OnMount(fe =>
            {
                if (fe is Microsoft.UI.Xaml.UIElement ui)
                {
                    // 中键关闭标签，与浏览器习惯一致。
                    ui.PointerPressed += (_, args) =>
                    {
                        if (args.GetCurrentPoint(null).Properties.IsMiddleButtonPressed)
                        {
                            args.Handled = true;
                            DocumentSession.CloseTab(tab.Id);
                        }
                    };
                }
            });

        var menuItems = new List<MenuFlyoutItemBase>
        {
            MenuItem("关闭", () => DocumentSession.CloseTab(tab.Id), Glyphs.Close),
            MenuItem("关闭其他标签", () => DocumentSession.CloseOtherTabs(tab.Id), Glyphs.Close),
            MenuItem("关闭右侧标签", () => DocumentSession.CloseTabsToRight(tab.Id), Glyphs.ChevronRight),
        };
        if (!string.IsNullOrEmpty(tab.Path))
        {
            menuItems.Add(MenuSeparator());
            menuItems.Add(MenuItem("复制文件路径", () => SystemActions.CopyText(tab.Path), Glyphs.Copy));
            menuItems.Add(MenuItem("在资源管理器中显示", () => SystemActions.RevealInExplorer(tab.Path), Glyphs.Folder));
        }

        // 右键标签：关闭系列操作与文件路径相关操作。
        element = element.WithContextFlyout(MenuItems(menuItems.ToArray()));

        // 新标签入场与关闭退场：淡入 + 轻微放大，配合标签条布局过渡。
        return element.PopMotion(160);
    }

    private static Element DirtyDot(Palette p) =>
        Border(Empty())
            .Size(5, 5)
            .CornerRadius(2.5)
            .Background(p.Accent);

    private static Element CloseButton(Palette p, string title, Action onClick) =>
        Border(Prim.GlyphIcon(Glyphs.Close, p, 10, p.TextTertiary))
            .Size(20, 20)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover, pressedScale: 0.9f)
            .Clickable(onClick)
            .AutomationName($"关闭 {title}");

    private static Element AddTabButton(Palette p) =>
        Border(Prim.GlyphIcon(Glyphs.Add, p, 13))
            .Size(30, 30)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover)
            .Clickable(DocumentSession.NewTab)
            .AutomationName("新建标签")
            .WithKey("add-tab");

    private static Element AiEntry(
        Palette p,
        bool active,
        Action onClick,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut) =>
        Border(HStack(6,
                Prim.GlyphIcon(Glyphs.Ai, p, 12, p.Accent),
                TextBlock("AI 助手")
                    .FontFamily(Fonts.Text)
                    .FontSize(12.5)
                    .Foreground(p.Accent)
                    .VCenter()))
            .Height(32)
            .CornerRadius(Metrics.Radius)
            .Background(active ? p.AccentSoft : hovered ? p.Hover : p.Clear)
            .Padding(left: 10, top: 0, right: 10, bottom: 0)
            .Interactive(pressedScale: 0.96f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Clickable(onClick)
            .AutomationName("切换 AI 助手面板");

    private static Element IconButton(
        string glyph,
        Palette p,
        string automationName,
        Action onClick,
        string? tooltip = null) =>
        Border(Prim.GlyphIcon(glyph, p, 14, p.TextSecondary))
            .Size(32, 32)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover)
            .ToolTip(tooltip ?? automationName)
            .Clickable(onClick)
            .AutomationName(automationName);
}
