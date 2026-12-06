using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using static Microsoft.UI.Reactor.Factories;
using VirtualKey = Windows.System.VirtualKey;

namespace FluentMarkdown.App;

/// <summary>
/// 应用根组件。分区规则：标题栏 / 工具栏 / 侧栏 / 状态栏直接坐在 Mica 上；
/// 编辑区、预览区、AI 面板各是一块 10px 圆角卡片，卡片之间留 12px 间隙露出 Mica。
/// </summary>
internal sealed class Shell : Component
{
    public override Element Render()
    {
        DocumentSession.Initialize();

        // 只有离散状态进 Reactor；正文缓冲区永远由原生编辑控件自己持有。
        var (dark, setDark) = UseState(SystemTheme.IsDark());
        var (mode, setMode) = UseState(ViewMode.Split);
        var (section, setSection) = UseState(SidebarSection.Files);
        var (aiOpen, setAiOpen) = UseState(true);
        var (sidebarOpen, setSidebarOpen) = UseState(true);
        var (focus, setFocus) = UseState(false);
        var (paletteOpen, dispatchPalette) = UseReducer(false);
        var (windowWidth, _) = UseWindowSize();

        var window = UseWindow();
        if (window?.NativeWindow is { } native)
        {
            FilePickers.Host = native;
        }

        UseEffect(() => PreviewBridge.SetTheme(dark), dark);

        UseEffect(
            () =>
            {
                Action handler = () => dispatchPalette(value => !value);
                EditorBridge.PaletteRequested += handler;
                return () => EditorBridge.PaletteRequested -= handler;
            },
            Array.Empty<object>());

        // 跟随系统深浅色：启动时取系统主题（已在 useState 初值），
        // 系统主题切换时通过 ColorValuesChanged 实时同步。手动切换仍可用，
        // 仅在系统主题下次变化时被系统值覆盖。
        UseEffect(
            () =>
            {
                var ui = new UISettings();
                var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                TypedEventHandler<UISettings, object> handler = (_, _) =>
                {
                    var value = SystemTheme.IsDark();
                    if (dispatcher is not null)
                        dispatcher.TryEnqueue(
                            Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                            () => setDark(value));
                    else
                        setDark(value);
                };
                ui.ColorValuesChanged += handler;
                return () => ui.ColorValuesChanged -= handler;
            },
            Array.Empty<object>());

        var p = dark ? Palette.Dark : Palette.Light;

        void OnRootKeyDown(object sender, KeyRoutedEventArgs args)
        {
            var control = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                & CoreVirtualKeyStates.Down) != 0;

            if (control && args.Key == VirtualKey.K)
            {
                dispatchPalette(value => !value);
                args.Handled = true;
            }
        }

        // 断点：≤1180 收起 AI 面板，≤900 收起侧栏。
        var showAi = aiOpen && !focus && windowWidth > 1180;
        var showSidebar = sidebarOpen && !focus && windowWidth > 900;
        var showEditor = mode != ViewMode.Preview;
        var showPreview = mode != ViewMode.Edit;

        // 固定 7 列结构：面板列与 12px 间隙列交替。列的数量与顺序永不变，
        // 只通过"隐藏列宽 = Px(0) + IsVisible(false)"切换显隐，规避 FlexRow 在子项动态增删时
        // grow 分配错乱（AI 面板隐藏后右侧残留 Mica 空白、末位非 grow 子项塌缩为 0 等问题）。
        var gap = GridSize.Px(Metrics.CardGap);
        var zero = GridSize.Px(0);
        GridSize PaneColumn(bool visible, GridSize size) => visible ? size : zero;
        GridSize GapColumn(bool between) => between ? gap : zero;

        var columns = new[]
        {
            PaneColumn(showSidebar, GridSize.Px(Metrics.SidebarWidth)),
            GapColumn(showSidebar && showEditor),
            PaneColumn(showEditor, GridSize.Star()),
            GapColumn(showEditor && showPreview),
            PaneColumn(showPreview, GridSize.Star()),
            GapColumn(showPreview && showAi),
            PaneColumn(showAi, GridSize.Px(Metrics.AiPanelWidth)),
        };

        var body = Grid(
                columns: columns,
                rows: new[] { GridSize.Star() },
                Component<Sidebar, SidebarProps>(
                        new SidebarProps(p, section, setSection, dark, () => setDark(!dark)))
                    .IsVisible(showSidebar)
                    .Grid(column: 0),
                EditorCard.Render(p, () => setAiOpen(true))
                    .IsVisible(showEditor)
                    .Grid(column: 2),
                PreviewCard.Render(p)
                    .IsVisible(showPreview)
                    .Grid(column: 4),
                Component<AiPanel, AiPanelProps>(new AiPanelProps(p, () => setAiOpen(false)))
                    .IsVisible(showAi)
                    .Grid(column: 6))
            .Margin(left: 12, top: 0, right: 12, bottom: Metrics.CardGapBottom)
            .Flex(grow: 1, basis: 0, minWidth: 0, minHeight: 0);

        var titleBar = Component<TitleBarArea, TitleBarProps>(
            new TitleBarProps(p, () => dispatchPalette(_ => true), () => { }));

        var toolbar = Toolbar.Render(
                p,
                mode,
                setMode,
                aiOpen,
                () => setAiOpen(!aiOpen),
                () => setSidebarOpen(!sidebarOpen),
                () => setFocus(!focus))
            .IsVisible(!focus);

        var statusBar = Component<StatusBar, StatusBarProps>(
            new StatusBarProps(p, focus, () => setFocus(!focus)));

        var main = FlexColumn(
            titleBar,
            toolbar,
            body,
            statusBar.Flex(shrink: 0));

        return Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                main.Grid(row: 0, column: 0),
                paletteOpen
                    ? Component<CommandPalette, CommandPaletteProps>(
                            new CommandPaletteProps(p, BuildCommands(
                                setMode,
                                () => setAiOpen(!aiOpen),
                                () => setSidebarOpen(!sidebarOpen),
                                () => setDark(!dark),
                                () => setFocus(!focus)), () => dispatchPalette(_ => false)))
                        .Grid(row: 0, column: 0)
                    : null)
            .OnKeyDown(OnRootKeyDown)
            .RequestedTheme(dark ? ElementTheme.Dark : ElementTheme.Light);
    }

    private static List<PaletteCommand> BuildCommands(
        Action<ViewMode> setMode,
        Action toggleAi,
        Action toggleSidebar,
        Action toggleTheme,
        Action toggleFocus)
    {
        var commands = new List<PaletteCommand>
        {
            new("文件", "新建文档", "Ctrl N", Glyphs.Add, DocumentSession.NewTab),
            new("文件", "打开文件…", "Ctrl O", Glyphs.OpenFile, () => _ = DocumentSession.OpenAsync()),
            new("文件", "保存", "Ctrl S", Glyphs.Document, () => _ = DocumentSession.SaveActiveAsync()),
            new("文件", "另存为…", "Ctrl Shift S", Glyphs.Document, () => _ = DocumentSession.SaveActiveAsync(forceDialog: true)),
            new("视图", "切换到编辑视图", string.Empty, Glyphs.Document, () => setMode(ViewMode.Edit)),
            new("视图", "切换到分栏视图", string.Empty, Glyphs.Document, () => setMode(ViewMode.Split)),
            new("视图", "切换到预览视图", string.Empty, Glyphs.Document, () => setMode(ViewMode.Preview)),
            new("视图", "切换侧栏", string.Empty, Glyphs.Menu, toggleSidebar),
            new("视图", "切换 AI 面板", string.Empty, Glyphs.Search, toggleAi),
            new("视图", "切换主题", string.Empty, Glyphs.Sun, toggleTheme),
            new("视图", "切换专注模式", string.Empty, Glyphs.Settings, toggleFocus),
        };

        foreach (var tab in DocumentSession.Tabs)
        {
            var active = ReferenceEquals(tab, DocumentSession.Active);
            commands.Add(new PaletteCommand(
                "最近文件",
                tab.Title,
                active ? "当前" : "切换",
                Glyphs.Document,
                () => DocumentSession.Activate(tab.Id)));
        }

        return commands;
    }
}
