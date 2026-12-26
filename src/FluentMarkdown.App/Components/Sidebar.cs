using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;

internal sealed record SidebarProps(
    Palette P,
    SidebarSection Section,
    Action<SidebarSection> SetSection,
    Action OnOpenSettings,
    Action OnOpenAbout,
    Action<FrameworkElement>? OnHostMount = null);

/// <summary>侧栏：不做卡片，直接坐在 Mica 上，与标题栏 / 状态栏连续；底部固定“设置 / 关于”入口。</summary>
internal sealed class Sidebar : Component<SidebarProps>
{
    private FrameworkElement? _contentHost;
    private SidebarSection _lastSection = SidebarSection.Files;

    public override Element Render()
    {
        var p = Props.P;
        var (tick, bump) = UseReducer(0);
        _ = tick;
        var (hoverKey, setHoverKey) = UseState<string?>(null);
        var (collapsed, setCollapsed) = UseReducer<HashSet<string>>(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var workspaceKey = DocumentSession.WorkspacePath ?? string.Empty;

        void ToggleFolder(string relativePath) =>
            setCollapsed(previous =>
            {
                var next = new HashSet<string>(previous, StringComparer.OrdinalIgnoreCase);
                if (!next.Add(relativePath))
                {
                    next.Remove(relativePath);
                }

                return next;
            });

        UseEffect(
            () =>
            {
                Action handler = () => bump(value => value + 1);
                DocumentSession.Changed += handler;
                EditorBridge.StatusChanged += handler;

                return () =>
                {
                    DocumentSession.Changed -= handler;
                    EditorBridge.StatusChanged -= handler;
                };
            },
            Array.Empty<object>());

        // 切换工作区时重置折叠状态，避免不同工作区的相对路径互相影响。
        UseEffect(
            () => setCollapsed(_ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)),
            workspaceKey);

        // 文件 / 大纲切换：内容区 160ms 淡入，避免硬切。
        UseEffect(
            () =>
            {
                if (_lastSection != Props.Section && _contentHost is { } host)
                {
                    Motion.FadeIn(host, 160);
                }

                _lastSection = Props.Section;
            },
            Props.Section);

        Element body = Props.Section == SidebarSection.Files
            ? FileList(p, hoverKey, setHoverKey, collapsed, ToggleFolder)
            : OutlineList(p, hoverKey, setHoverKey);

        return Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                Component<Segmented, SegmentedProps>(new SegmentedProps(
                        p,
                        ["文件", "大纲"],
                        Props.Section == SidebarSection.Files ? 0 : 1,
                        index => Props.SetSection(index == 0 ? SidebarSection.Files : SidebarSection.Outline),
                        AutomationSuffix: "视图",
                        FontSize: 13,
                        HorizontalPadding: 0))
                    .Margin(left: 8, top: 10, right: 8, bottom: 8)
                    .Grid(row: 0),
                ScrollView(body)
                    .Grid(row: 1)
                    .OnMount(fe =>
                    {
                        if (fe is FrameworkElement host)
                        {
                            _contentHost = host;
                        }
                    }),
                Footer(
                        p,
                        hoverKey,
                        setHoverKey,
                        Props.OnOpenSettings,
                        Props.OnOpenAbout)
                    .Grid(row: 2))
            .OnMount(fe =>
            {
                if (fe is FrameworkElement host)
                {
                    Props.OnHostMount?.Invoke(host);
                }
            });
    }

    /// <summary>侧栏底部固定区：细分隔线 + 设置 / 关于两行入口，不随文件树与大纲滚动。</summary>
    private static Element Footer(
        Palette p,
        string? hoverKey,
        Action<string?> setHoverKey,
        Action openSettings,
        Action openAbout) =>
        VStack(2,
                Border(Empty())
                    .Height(1)
                    .Background(p.Divider)
                    .Margin(left: 8, top: 0, right: 8, bottom: 4),
                FooterItem(
                    Glyphs.Settings,
                    "设置",
                    p,
                    hoverKey == "foot:settings",
                    () => setHoverKey("foot:settings"),
                    () => setHoverKey(null),
                    openSettings),
                FooterItem(
                    Glyphs.Info,
                    "关于",
                    p,
                    hoverKey == "foot:about",
                    () => setHoverKey("foot:about"),
                    () => setHoverKey(null),
                    openAbout))
            .Padding(left: 6, top: 0, right: 6, bottom: 8);

    private static Element FooterItem(
        string glyph,
        string label,
        Palette p,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut,
        Action onClick) =>
        Border(HStack(8,
                Prim.GlyphIcon(glyph, p, 13, hovered ? p.TextPrimary : p.TextSecondary),
                TextBlock(label)
                    .FontFamily(Fonts.Text)
                    .FontSize(12.5)
                    .Foreground(hovered ? p.TextPrimary : p.TextSecondary)
                    .VCenter()))
            .Height(32)
            .CornerRadius(Metrics.Radius)
            .Background(hovered ? p.Hover : p.Clear)
            .Interactive(pressedScale: null, pressedOpacity: 0.85f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Padding(left: 11, top: 0, right: 8, bottom: 0)
            .Clickable(onClick)
            .AutomationName(label);

    private static Element FileList(
        Palette p,
        string? hoverKey,
        Action<string?> setHoverKey,
        HashSet<string> collapsed,
        Action<string> toggleFolder)
    {
        var items = new List<Element>();
        var workspace = DocumentSession.WorkspacePath;

        if (!string.IsNullOrEmpty(workspace))
        {
            items.Add(WorkspaceHeader(workspace, p).WithKey("workspace-header"));

            if (DocumentSession.WorkspaceEntries.Count == 0)
            {
                items.Add(TextBlock("文件夹里没有 Markdown 文件")
                    .FontFamily(Fonts.Text)
                    .FontSize(11.5)
                    .Foreground(p.TextTertiary)
                    .Margin(left: 12, top: 4, right: 12, bottom: 8)
                    .WithKey("workspace-empty"));
            }
            else
            {
                // 扫描结果是深度优先的扁平列表：折叠的目录隐藏其后所有 Depth 更大的子项。
                var hiddenBelowDepth = -1;
                foreach (var entry in DocumentSession.WorkspaceEntries)
                {
                    if (hiddenBelowDepth >= 0)
                    {
                        if (entry.Depth > hiddenBelowDepth)
                        {
                            continue;
                        }

                        hiddenBelowDepth = -1;
                    }

                    if (entry.IsDirectory)
                    {
                        var isCollapsed = collapsed.Contains(entry.RelativePath);
                        var key = "dir:" + entry.RelativePath;
                        items.Add(WorkspaceFolderRow(
                                entry,
                                isCollapsed,
                                p,
                                hoverKey == key,
                                () => setHoverKey(key),
                                () => setHoverKey(null),
                                () => toggleFolder(entry.RelativePath))
                            .WithKey(key));
                        if (isCollapsed)
                        {
                            hiddenBelowDepth = entry.Depth;
                        }
                    }
                    else
                    {
                        var fullPath = Path.Combine(workspace, entry.RelativePath);
                        var active = DocumentSession.Active is { Path: { } activePath } &&
                                     string.Equals(activePath, fullPath, StringComparison.OrdinalIgnoreCase);
                        var key = "ws:" + entry.RelativePath;
                        items.Add(WorkspaceFileRow(
                                entry,
                                fullPath,
                                active,
                                p,
                                hoverKey == key,
                                () => setHoverKey(key),
                                () => setHoverKey(null))
                            .WithKey(key));
                    }
                }
            }
        }

        items.Add(SectionLabel(p, "已打开").WithKey("section-label"));

        foreach (var tab in DocumentSession.Tabs)
        {
            var active = ReferenceEquals(tab, DocumentSession.Active);
            var key = "tab:" + tab.Id;
            items.Add(FileItem(
                    tab,
                    active,
                    p,
                    hoverKey == key,
                    () => setHoverKey(key),
                    () => setHoverKey(null))
                .WithKey(key));
        }

        if (string.IsNullOrEmpty(workspace))
        {
            items.Add(TextBlock("未打开文件夹 · 在工具栏点击“打开文件夹”可浏览工作区")
                .FontFamily(Fonts.Text)
                .FontSize(11.5)
                .LineHeight(18)
                .TextWrapping(TextWrapping.WrapWholeWords)
                .Foreground(p.TextTertiary)
                .Margin(left: 12, top: 8, right: 12, bottom: 8)
                .WithKey("workspace-hint"));
        }

        // ScrollView 内的列表不使用 Reactor LayoutAnimation（该组合在当前 Reactor 预览版会触发原生崩溃），
        // 列表增删通过行本身的悬停 / 按压反馈与标签条弹入动效承担。
        return VStack(0, items.ToArray())
            .Padding(left: 6, top: 0, right: 6, bottom: 8);
    }

    private static Element SectionLabel(Palette p, string text) =>
        TextBlock(text)
            .FontFamily(Fonts.Text)
            .FontSize(11)
            .Foreground(p.TextTertiary)
            .Margin(left: 12, top: 10, right: 12, bottom: 6);

    private static Element WorkspaceHeader(string workspace, Palette p)
    {
        var trimmed = workspace.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name))
        {
            name = workspace;
        }

        return Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto, GridSize.Auto],
                rows: [GridSize.Star()],
                Prim.GlyphIcon(Glyphs.Folder, p, 12, p.Accent)
                    .Grid(column: 0),
                TextBlock(name)
                    .FontFamily(Fonts.Text)
                    .FontSize(12)
                    .SemiBold()
                    .Foreground(p.TextSecondary)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .VAlign(VerticalAlignment.Center)
                    .ToolTip(workspace)
                    .Margin(left: 6, top: 0, right: 4, bottom: 0)
                    .Grid(column: 1),
                WorkspaceActionButton(Glyphs.Refresh, "刷新工作区", p, DocumentSession.RefreshWorkspace)
                    .Grid(column: 2),
                WorkspaceActionButton(Glyphs.Close, "关闭工作区", p, DocumentSession.CloseWorkspace)
                    .Grid(column: 3))
            .Margin(left: 8, top: 6, right: 2, bottom: 4);
    }

    private static Element WorkspaceActionButton(string glyph, string name, Palette p, Action onClick) =>
        Border(Prim.GlyphIcon(glyph, p, 11, p.TextTertiary))
            .Size(24, 24)
            .CornerRadius(Metrics.Radius)
            .Background(p.Clear)
            .Interactive(hoverFill: p.Hover, pressedScale: 0.9f)
            .ToolTip(name)
            .Clickable(onClick)
            .AutomationName(name);

    private static Element WorkspaceFolderRow(
        WorkspaceEntry entry,
        bool collapsed,
        Palette p,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut,
        Action onToggle) =>
        Border(Grid(
                columns: [GridSize.Px(12), GridSize.Auto, GridSize.Star()],
                rows: [GridSize.Star()],
                Prim.GlyphIcon(collapsed ? Glyphs.ChevronRight : Glyphs.ChevronDown, p, 10, p.TextTertiary)
                    .Grid(column: 0),
                Prim.GlyphIcon(Glyphs.Folder, p, 12, p.TextTertiary)
                    .Margin(left: 0, top: 0, right: 6, bottom: 0)
                    .Grid(column: 1),
                TextBlock(entry.Name)
                    .FontFamily(Fonts.Text)
                    .FontSize(12.5)
                    .SemiBold()
                    .Foreground(hovered ? p.TextPrimary : p.TextSecondary)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2)))
            .Height(30)
            .CornerRadius(Metrics.Radius)
            .Background(hovered ? p.Hover : p.Clear)
            .Padding(left: Math.Min(entry.Depth, 4) * 12, top: 0, right: 8, bottom: 0)
            .Interactive(pressedScale: null, pressedOpacity: 0.85f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Clickable(onToggle)
            .AutomationName((collapsed ? "展开文件夹 " : "折叠文件夹 ") + entry.Name);

    private static Element WorkspaceFileRow(
        WorkspaceEntry entry,
        string fullPath,
        bool active,
        Palette p,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut) =>
        Border(Grid(
                columns: [GridSize.Px(4), GridSize.Auto, GridSize.Star()],
                rows: [GridSize.Star()],
                Border(Empty())
                    .Width(3)
                    .Height(16)
                    .CornerRadius(1.5)
                    .Background(active ? p.Accent : p.Clear)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                Prim.GlyphIcon(Glyphs.Document, p, 13, active ? p.Accent : p.TextTertiary)
                    .Margin(left: 4, top: 0, right: 8, bottom: 0)
                    .Grid(column: 1),
                TextBlock(entry.Name)
                    .FontFamily(Fonts.Text)
                    .FontSize(13)
                    .FontWeight(active ? Microsoft.UI.Text.FontWeights.Medium : Microsoft.UI.Text.FontWeights.Normal)
                    .Foreground(active ? p.TextPrimary : p.TextSecondary)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2)))
            .Height(32)
            .CornerRadius(Metrics.Radius)
            .Background(active || hovered ? p.Hover : p.Clear)
            .Padding(left: 4 + Math.Min(entry.Depth, 5) * 12, top: 0, right: 8, bottom: 0)
            .Interactive(pressedScale: null, pressedOpacity: 0.85f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Clickable(() => _ = DocumentSession.OpenPathAsync(fullPath))
            .AutomationName($"打开 {entry.Name}")
            .WithContextFlyout(MenuItems(
                MenuItem("打开", () => _ = DocumentSession.OpenPathAsync(fullPath), Glyphs.Document),
                MenuSeparator(),
                MenuItem("复制路径", () => SystemActions.CopyText(fullPath), Glyphs.Copy),
                MenuItem("在资源管理器中显示", () => SystemActions.RevealInExplorer(fullPath), Glyphs.Folder)));

    private static Element FileItem(
        DocumentTab tab,
        bool active,
        Palette p,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut)
    {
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

        return Border(Grid(
                columns: [GridSize.Px(4), GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                Border(Empty())
                    .Width(3)
                    .Height(16)
                    .CornerRadius(1.5)
                    .Background(active ? p.Accent : p.Clear)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                Prim.GlyphIcon(Glyphs.Document, p, 13, active ? p.Accent : p.TextTertiary)
                    .Margin(left: 4, top: 0, right: 8, bottom: 0)
                    .Grid(column: 1),
                TextBlock(tab.Title)
                    .FontFamily(Fonts.Text)
                    .FontSize(13)
                    .FontWeight(active ? Microsoft.UI.Text.FontWeights.Medium : Microsoft.UI.Text.FontWeights.Normal)
                    .Foreground(active ? p.TextPrimary : p.TextSecondary)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2),
                tab.IsDirty ? DirtyDot(p).Grid(column: 3) : null))
            .Height(32)
            .CornerRadius(Metrics.Radius)
            .Background(active || hovered ? p.Hover : p.Clear)
            .Padding(left: 4, top: 0, right: 8, bottom: 0)
            .Interactive(pressedScale: null, pressedOpacity: 0.85f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Clickable(() => DocumentSession.Activate(tab.Id))
            .AutomationName($"打开 {tab.Title}")
            .WithContextFlyout(MenuItems(menuItems.ToArray()));
    }

    private static Element DirtyDot(Palette p) =>
        Border(Empty())
            .Size(5, 5)
            .CornerRadius(2.5)
            .Background(p.Accent)
            .VAlign(VerticalAlignment.Center);

    private static Element OutlineList(Palette p, string? hoverKey, Action<string?> setHoverKey)
    {
        // 大纲复用 Core 的 TOC 解析：跳过围栏代码块并清洗行内标记，与预览标题保持一致。
        var headings = MarkdownToc.Parse(DocumentSession.ActiveText).Take(80).ToList();
        var caretLine = EditorBridge.Status.Line - 1;

        var items = new List<Element>();

        if (headings.Count == 0)
        {
            items.Add(TextBlock("当前文档没有标题")
                .FontFamily(Fonts.Text)
                .FontSize(11.5)
                .Foreground(p.TextTertiary)
                .Margin(left: 12, top: 8, right: 12, bottom: 8)
                .WithKey("outline-empty"));
        }
        else
        {
            var activeIndex = -1;
            for (var i = 0; i < headings.Count; i++)
            {
                if (headings[i].Line <= caretLine)
                {
                    activeIndex = i;
                }
            }

            var minLevel = headings.Min(item => item.Level);
            for (var i = 0; i < headings.Count; i++)
            {
                var item = headings[i];
                var depth = Math.Clamp(item.Level - minLevel, 0, 5);
                var active = i == activeIndex;
                var key = "h-" + i;
                items.Add(Border(TextBlock(item.Title)
                        .FontFamily(Fonts.Text)
                        .FontSize(depth == 0 ? 13 : 12.5)
                        .SemiBold()
                        .Foreground(active ? p.Accent : depth == 0 ? p.TextPrimary : p.TextSecondary)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .VCenter())
                    .Height(32)
                    .CornerRadius(Metrics.Radius)
                    .Background(active || hoverKey == key ? p.Hover : p.Clear)
                    .Padding(left: 10 + depth * 12, top: 0, right: 8, bottom: 0)
                    .Interactive(pressedScale: null, pressedOpacity: 0.85f)
                    .OnPointerEntered((_, _) => setHoverKey(key))
                    .OnPointerExited((_, _) => setHoverKey(null))
                    .Clickable(() => EditorBridge.GoToLine(item.Line))
                    .AutomationName($"跳转到 {item.Title}")
                    .WithKey(key));
            }
        }

        return VStack(0, items.ToArray())
            .Padding(left: 6, top: 0, right: 6, bottom: 8);
    }
}
