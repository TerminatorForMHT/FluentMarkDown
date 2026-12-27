using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using static Microsoft.UI.Reactor.Factories;
using VirtualKey = Windows.System.VirtualKey;

namespace FluentMarkdown.App;

/// <summary>
/// 应用根组件。分区规则：标题栏 / 工具栏 / 侧栏 / 状态栏直接坐在 Mica 上；
/// 编辑区、预览区、AI 面板各是一块 8px 圆角卡片（对齐系统窗口边框圆角），卡片之间留 12px 间隙露出 Mica。
/// </summary>
internal sealed class Shell : Component
{
    // 分栏拖拽的瞬时上下文：Render 时同步最新比例，避免 OnMount 闭包捕获过期值。
    private double _splitRatio = 0.5;
    private ViewMode _mode = ViewMode.Split;
    private bool _dragging;
    private double _dragTotal;
    private double _dragStartRatio;
    private double _dragOriginX;

    // 面板宿主与状态快照：按钮触发窗口布局变化时用于播放 Fluent 入场 / 过渡动效。
    private FrameworkElement? _rootHost;
    private FrameworkElement? _bodyHost;
    private FrameworkElement? _sidebarHost;
    private FrameworkElement? _editorHost;
    private FrameworkElement? _previewHost;
    private FrameworkElement? _aiHost;
    private (bool Sidebar, bool Ai, bool Editor, bool Preview) _visibleSnapshot;
    private bool _hasVisibleSnapshot;
    private (string Theme, bool Dark, bool HighContrast) _themeSnapshot;
    private bool _hasThemeSnapshot;
    private string? _activeDocumentId;
    private bool _hasActiveSnapshot;

    public override Element Render()
    {
        DocumentSession.Initialize();
        Motion.SyncReducedMotion(UseReducedMotion());

        // 只有离散状态进 Reactor；正文缓冲区永远由原生编辑控件自己持有。
        var session = SessionStore.Load();
        var (themeId, setThemeId) = UseState(Themes.Resolve(session.Theme).Id);
        var (aiSettings, setAiSettings) = UseState(AiConfigStore.Load());
        var (settingsOpen, setSettingsOpen) = UseState(false);
        var (aboutOpen, setAboutOpen) = UseState(false);
        var (colorMode, setColorMode) = UseState(ParseColorMode(session.ColorMode));
        var (systemDark, setSystemDark) = UseState(SystemTheme.IsDark());
        var (highContrast, setHighContrast) = UseState(SystemTheme.HighContrastEnabled());
        var (_, bumpThemeVersion) = UseReducer(0);
        var (mode, setMode) = UseState(ParseMode(session.Mode));
        var (section, setSection) = UseState(SidebarSection.Files);
        var (aiOpen, setAiOpen) = UseState(session.AiOpen);
        var (focus, setFocus) = UseState(false);
        var (focusBar, setFocusBar) = UseState(false);
        var (typewriter, setTypewriter) = UseState(session.Typewriter);
        var (paletteMode, dispatchPalette) = UseReducer(PaletteMode.Closed);
        var (searchOpen, setSearchOpen) = UseState(false);
        var (splitRatio, setSplitRatio) = UseState(Math.Clamp(session.SplitRatio, 0.26, 0.74));
        var (statsOpen, setStatsOpen) = UseState(false);
        var (conflictOpen, setConflictOpen) = UseState(false);
        var (findMode, setFindMode) = UseState(FindBarMode.Closed);
        var (shortcutsOpen, setShortcutsOpen) = UseState(false);
        var (_, bumpSession) = UseReducer(0);
        var (windowWidth, _) = UseWindowSize();
        _splitRatio = splitRatio;
        _mode = mode;
        var activeTheme = Themes.Resolve(themeId);
        var dark = colorMode == "system" ? systemDark : colorMode == "dark";
        var p = highContrast ? Palette.HighContrast() : dark ? activeTheme.Dark : activeTheme.Light;

        void SaveAi(AiSettings settings)
        {
            setAiSettings(AiConfigStore.Save(settings));
        }

        void OpenSettings()
        {
            setAboutOpen(false);
            setSettingsOpen(true);
        }

        void OpenAbout()
        {
            setSettingsOpen(false);
            setAboutOpen(true);
        }

        void OpenFind(bool replace)
        {
            // 预览视图没有挂编辑区，先切到分栏再打开查找/替换。
            if (_mode == ViewMode.Preview)
            {
                setMode(ViewMode.Split);
            }

            setFindMode(replace ? FindBarMode.Replace : FindBarMode.Find);
        }

        // 工作区搜索命中跳转：切到分栏（必要时打开文件），等编辑区挂载后定位并选中命中文本。
        async void OpenHit(SearchHit hit)
        {
            try
            {
                var openFile = !string.IsNullOrEmpty(hit.Path) && File.Exists(hit.Path);
                if (openFile)
                {
                    if (_mode == ViewMode.Preview)
                    {
                        setMode(ViewMode.Split);
                    }

                    await DocumentSession.OpenPathAsync(hit.Path!);
                }
                else if (_mode == ViewMode.Preview)
                {
                    setMode(ViewMode.Split);
                }

                if (!EditorBridge.IsAttached)
                {
                    for (var attempt = 0; attempt < 40 && !EditorBridge.IsAttached; attempt++)
                    {
                        await Task.Delay(40);
                    }
                }

                if (EditorBridge.IsAttached)
                {
                    if (openFile)
                    {
                        // 等新标签的文本灌入与排版落定再定位选区。
                        await Task.Delay(60);
                    }

                    EditorBridge.RevealAt(hit.Line, hit.Column, hit.Length);
                    return;
                }

                if (!openFile && DocumentSession.Active is { } tab)
                {
                    DocumentSession.UpdateCaret(Math.Clamp(hit.Offset, 0, tab.Text.Length));
                }
            }
            catch
            {
                // 跳转失败不影响编辑。
            }
        }

        // AI 助手只在设置中打开显示开关且配置就绪时才会出现在界面中。
        var aiVisible = aiSettings.IsAssistantVisible;

        var window = UseWindow();
        if (window?.NativeWindow is { } native)
        {
            FilePickers.Host = native;
        }

        // 断点：≤1180 收起 AI 面板，≤900 收起侧栏；AI 还需显示开关打开且配置就绪。
        var showAi = aiVisible && aiOpen && !focus && windowWidth > 1180;
        var showSidebar = !focus && windowWidth > 900;
        var showEditor = mode != ViewMode.Preview;
        var showPreview = mode != ViewMode.Edit;
        var activeDocumentId = DocumentSession.Active?.Id;
        var activeTitle = DocumentSession.Active?.Title ?? "Fluent Markdown";
        var activeDirty = DocumentSession.Active?.IsDirty ?? false;

        // 窗口标题跟随当前标签名称与未保存标记。
        UseEffect(
            () =>
            {
                if (window?.NativeWindow is { } host)
                {
                    host.Title = activeDirty
                        ? $"● {activeTitle} — Fluent Markdown"
                        : $"{activeTitle} — Fluent Markdown";
                }
            },
            window,
            activeTitle,
            activeDirty);

        UseEffect(
            () => SessionStore.UpdateUi(mode.ToString(), splitRatio, aiOpen, typewriter, themeId, colorMode),
            mode,
            splitRatio,
            aiOpen,
            typewriter,
            themeId,
            colorMode);
        UseEffect(
            () =>
            {
                if (!focus)
                {
                    setFocusBar(false);
                }
            },
            focus);
        UseEffect(() => PreviewBridge.SetTheme(p, highContrast), themeId, dark, highContrast);

        // 专注模式自动进入打字机模式（光标保持视口 45% 高度），也可通过命令面板单独开关。
        UseEffect(() => EditorBridge.SetTypewriter(focus || typewriter), focus, typewriter);

        // 面板显隐动效：新出现的面板滑入淡入，布局变动后幸存的卡片柔和淡入掩盖重排。
        UseEffect(
            () =>
            {
                var current = (Sidebar: showSidebar, Ai: showAi, Editor: showEditor, Preview: showPreview);
                if (!_hasVisibleSnapshot)
                {
                    _hasVisibleSnapshot = true;
                    _visibleSnapshot = current;
                    return;
                }

                var previous = _visibleSnapshot;
                if (previous == current)
                {
                    return;
                }

                _visibleSnapshot = current;

                void Play()
                {
                    if (current.Sidebar && !previous.Sidebar)
                    {
                        RevealHost(_sidebarHost, -16f, 0f);
                    }

                    if (current.Ai && !previous.Ai)
                    {
                        RevealHost(_aiHost, 16f, 0f);
                    }

                    if (current.Editor && !previous.Editor)
                    {
                        RevealHost(_editorHost, -12f, 0f);
                    }

                    if (current.Preview && !previous.Preview)
                    {
                        RevealHost(_previewHost, 12f, 0f);
                    }

                    if (current.Editor && previous.Editor &&
                        (previous.Sidebar != current.Sidebar || previous.Ai != current.Ai || previous.Preview != current.Preview))
                    {
                        SoftenHost(_editorHost);
                    }

                    if (current.Preview && previous.Preview &&
                        (previous.Sidebar != current.Sidebar || previous.Ai != current.Ai || previous.Editor != current.Editor))
                    {
                        SoftenHost(_previewHost);
                    }
                }

                var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                if (queue is not null)
                {
                    queue.TryEnqueue(Play);
                }
                else
                {
                    Play();
                }
            },
            showSidebar,
            showAi,
            showEditor,
            showPreview);

        // 文档切换：编辑 / 预览内容柔和淡入，掩盖文本整体替换。
        UseEffect(
            () =>
            {
                if (!_hasActiveSnapshot)
                {
                    _hasActiveSnapshot = true;
                    _activeDocumentId = activeDocumentId;
                    return;
                }

                if (_activeDocumentId == activeDocumentId)
                {
                    return;
                }

                _activeDocumentId = activeDocumentId;
                var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                if (queue is not null)
                {
                    queue.TryEnqueue(() => SoftenHost(_bodyHost));
                }
                else
                {
                    SoftenHost(_bodyHost);
                }
            },
            activeDocumentId);

        // 主题 / 明暗切换：根容器柔和淡入，掩盖整窗配色跳变。
        UseEffect(
            () =>
            {
                var current = (Theme: themeId, Dark: dark, HighContrast: highContrast);
                if (!_hasThemeSnapshot)
                {
                    _hasThemeSnapshot = true;
                    _themeSnapshot = current;
                    return;
                }

                if (_themeSnapshot == current)
                {
                    return;
                }

                _themeSnapshot = current;
                var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                if (queue is not null)
                {
                    queue.TryEnqueue(() => SoftenHost(_rootHost));
                }
                else
                {
                    SoftenHost(_rootHost);
                }
            },
            themeId,
            dark,
            highContrast);

        UseEffect(
            () =>
            {
                Action palette = () => dispatchPalette(current =>
                    current == PaletteMode.Commands ? PaletteMode.Closed : PaletteMode.Commands);
                Action quickOpen = () => dispatchPalette(current =>
                    current == PaletteMode.Files ? PaletteMode.Closed : PaletteMode.Files);
                Action search = () =>
                {
                    dispatchPalette(_ => PaletteMode.Closed);
                    setSearchOpen(true);
                };
                Action escape = () => setFocus(false);
                Action changed = () => bumpSession(value => value + 1);
                Action<bool> find = replace => OpenFind(replace);
                EditorBridge.PaletteRequested += palette;
                EditorBridge.QuickOpenRequested += quickOpen;
                EditorBridge.WorkspaceSearchRequested += search;
                EditorBridge.Escape += escape;
                EditorBridge.FindRequested += find;
                DocumentSession.Changed += changed;
                return () =>
                {
                    EditorBridge.PaletteRequested -= palette;
                    EditorBridge.QuickOpenRequested -= quickOpen;
                    EditorBridge.WorkspaceSearchRequested -= search;
                    EditorBridge.Escape -= escape;
                    EditorBridge.FindRequested -= find;
                    DocumentSession.Changed -= changed;
                };
            },
            Array.Empty<object>());

        // 窗口回到前台时检测磁盘上的外部修改；关闭窗口前把未落盘内容同步写盘。
        UseEffect(
            () =>
            {
                if (window?.NativeWindow is not { } host)
                {
                    return () => { };
                }

                // 窗口与任务栏图标：显式指定多尺寸 ico，保证未打包运行与安装后一致。
                try
                {
                    if (File.Exists(AppInfo.IconIcoPath))
                    {
                        host.AppWindow.SetIcon(AppInfo.IconIcoPath);
                    }
                }
                catch
                {
                    // 设置图标失败不影响窗口功能（exe 已内嵌同款图标）。
                }

                TypedEventHandler<object, Microsoft.UI.Xaml.WindowActivatedEventArgs> activated =
                    (_, _) => DocumentSession.CheckExternalChanges();
                host.Activated += activated;

                TypedEventHandler<object, Microsoft.UI.Xaml.WindowEventArgs> closed =
                    (_, _) => DocumentSession.Flush();
                host.Closed += closed;
                return () =>
                {
                    try
                    {
                        host.Activated -= activated;
                    }
                    catch
                    {
                        // 窗口销毁时取消订阅失败可忽略。
                    }

                    try
                    {
                        host.Closed -= closed;
                    }
                    catch
                    {
                        // 窗口销毁时取消订阅失败可忽略。
                    }
                };
            },
            window);

        // 跟随系统深浅色与高对比度：systemDark / highContrast 持续记录系统当前值，
        // 明暗模式为“跟随系统”时由 systemDark 驱动实际明暗；手动固定浅色 / 深色时仍同步记录，切回“跟随系统”立即生效。
        // 不订阅 AccessibilitySettings.HighContrastChanged：未打包进程里该事件订阅会抛 COMException (0x80070490)；
        // 切换高对比度同样会改变系统颜色并触发 UISettings.ColorValuesChanged，由它统一刷新即可。
        UseEffect(
            () =>
            {
                var ui = new UISettings();
                var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                void ApplySystemTheme()
                {
                    setSystemDark(SystemTheme.IsDark());
                    setHighContrast(SystemTheme.HighContrastEnabled());
                    bumpThemeVersion(value => value + 1);
                }

                TypedEventHandler<UISettings, object> handler = (_, _) =>
                {
                    if (dispatcher is not null)
                        dispatcher.TryEnqueue(
                            Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                            ApplySystemTheme);
                    else
                        ApplySystemTheme();
                };
                ui.ColorValuesChanged += handler;
                return () => ui.ColorValuesChanged -= handler;
            },
            Array.Empty<object>());

        void OnRootKeyDown(object sender, KeyRoutedEventArgs args)
        {
            var control = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                & CoreVirtualKeyStates.Down) != 0;
            var shift = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                & CoreVirtualKeyStates.Down) != 0;

            if (control && args.Key == VirtualKey.K)
            {
                dispatchPalette(current => current == PaletteMode.Commands ? PaletteMode.Closed : PaletteMode.Commands);
                args.Handled = true;
                return;
            }

            if (control && args.Key == VirtualKey.P)
            {
                dispatchPalette(current => current == PaletteMode.Files ? PaletteMode.Closed : PaletteMode.Files);
                args.Handled = true;
                return;
            }

            if (control && shift && args.Key == VirtualKey.F)
            {
                dispatchPalette(_ => PaletteMode.Closed);
                setSearchOpen(true);
                args.Handled = true;
                return;
            }

            if (control && !shift && args.Key == VirtualKey.F)
            {
                OpenFind(false);
                args.Handled = true;
                return;
            }

            if (control && !shift && args.Key == VirtualKey.H)
            {
                OpenFind(true);
                args.Handled = true;
                return;
            }

            if (args.Key == VirtualKey.F1)
            {
                setShortcutsOpen(!shortcutsOpen);
                args.Handled = true;
                return;
            }

            if (control)
            {
                var overlayOpen = paletteMode != PaletteMode.Closed || searchOpen || settingsOpen || aboutOpen || shortcutsOpen;

                switch (args.Key)
                {
                    case VirtualKey.Number1:
                        setMode(ViewMode.Edit);
                        args.Handled = true;
                        return;
                    case VirtualKey.Number2:
                        setMode(ViewMode.Split);
                        args.Handled = true;
                        return;
                    case VirtualKey.Number3:
                        setMode(ViewMode.Preview);
                        args.Handled = true;
                        return;
                    case VirtualKey.W when !overlayOpen:
                        DocumentSession.CloseTab(DocumentSession.Active.Id);
                        args.Handled = true;
                        return;
                    case VirtualKey.Tab when !overlayOpen:
                        DocumentSession.CycleTab(shift ? -1 : 1);
                        args.Handled = true;
                        return;
                    case VirtualKey.Add:
                    case (VirtualKey)187:
                        PreviewBridge.ZoomIn();
                        args.Handled = true;
                        return;
                    case VirtualKey.Subtract:
                    case (VirtualKey)189:
                        PreviewBridge.ZoomOut();
                        args.Handled = true;
                        return;
                    case VirtualKey.Number0:
                    case VirtualKey.NumberPad0:
                        PreviewBridge.ResetZoom();
                        args.Handled = true;
                        return;
                }
            }

            if (args.Key == VirtualKey.Escape)
            {
                if (settingsOpen)
                {
                    setSettingsOpen(false);
                    args.Handled = true;
                }
                else if (aboutOpen)
                {
                    setAboutOpen(false);
                    args.Handled = true;
                }
                else if (shortcutsOpen)
                {
                    setShortcutsOpen(false);
                    args.Handled = true;
                }
                else if (searchOpen)
                {
                    setSearchOpen(false);
                    EditorBridge.Focus();
                    args.Handled = true;
                }
                else if (findMode != FindBarMode.Closed)
                {
                    setFindMode(FindBarMode.Closed);
                    EditorBridge.Focus();
                    args.Handled = true;
                }
                else if (focus)
                {
                    setFocus(false);
                    args.Handled = true;
                }
            }
        }

        // 固定 7 列结构：面板列与 12px 间隙列交替。列的数量与顺序永不变，
        // 只通过"隐藏列宽 = Px(0) + IsVisible(false)"切换显隐，规避 FlexRow 在子项动态增删时
        // grow 分配错乱（AI 面板隐藏后右侧残留 Mica 空白、末位非 grow 子项塌缩为 0 等问题）。
        // 编辑 / 预览两列用带权 Star 表达 1:1 可拖拽分隔（权重范围 26%–74%）。
        var gap = GridSize.Px(Metrics.CardGap);
        var zero = GridSize.Px(0);
        GridSize PaneColumn(bool visible, GridSize size) => visible ? size : zero;
        GridSize GapColumn(bool between) => between ? gap : zero;

        var columns = new[]
        {
            PaneColumn(showSidebar, GridSize.Px(Metrics.SidebarWidth)),
            GapColumn(showSidebar && showEditor),
            PaneColumn(showEditor, GridSize.Star(splitRatio)),
            GapColumn(showEditor && showPreview),
            PaneColumn(showPreview, GridSize.Star(1 - splitRatio)),
            GapColumn(showPreview && showAi),
            PaneColumn(showAi, GridSize.Px(Metrics.AiPanelWidth)),
        };

        var bodyItems = new List<Element>
        {
            Component<Sidebar, SidebarProps>(new SidebarProps(
                    p,
                    section,
                    setSection,
                    OpenSettings,
                    OpenAbout,
                    host => _sidebarHost = host))
                .IsVisible(showSidebar)
                .Grid(column: 0),
            EditorCard.Render(p, () => setAiOpen(true), aiVisible, findMode, setFindMode, host => _editorHost = host)
                .IsVisible(showEditor)
                .Grid(column: 2),
            PreviewCard.Render(p, host => _previewHost = host)
                .IsVisible(showPreview)
                .Grid(column: 4),
            Component<AiPanel, AiPanelProps>(new AiPanelProps(
                    p,
                    aiSettings,
                    SaveAi,
                    () => setSettingsOpen(true),
                    () => setAiOpen(false),
                    host => _aiHost = host))
                .IsVisible(showAi)
                .Grid(column: 6),
        };

        if (showEditor && showPreview)
        {
            bodyItems.Add(SplitHandle(p, setSplitRatio).Grid(row: 0, column: 3));
        }

        var body = Grid(
                columns: columns,
                rows: new[] { GridSize.Star() },
                bodyItems.ToArray())
            .Margin(left: 12, top: 0, right: 12, bottom: Metrics.CardGapBottom)
            .Flex(grow: 1, basis: 0, minWidth: 0, minHeight: 0)
            .OnMount(fe =>
            {
                if (fe is FrameworkElement host)
                {
                    _bodyHost = host;
                }
            });

        // 标签条左边界对齐首张可见卡片左边界：外边距 + 侧栏 + 侧栏与首卡之间的间隙。
        // 预览模式下编辑器列收起（间隙列为 0），首卡是预览卡片，不再叠加 CardGap。
        var firstCardLeft = 12 + (showSidebar
            ? Metrics.SidebarWidth + (showEditor ? Metrics.CardGap : 0)
            : 0);
        var titleBarProps = new TitleBarProps(
            p,
            dark,
            windowWidth,
            () => dispatchPalette(_ => PaletteMode.Commands),
            () => setColorMode(dark ? "light" : "dark"));
        var titleBar = Component<TitleBarArea, TitleBarProps>(titleBarProps);

        var toolbarProps = new ToolbarProps(
            p,
            mode,
            setMode,
            aiVisible,
            aiOpen,
            () => setAiOpen(!aiOpen),
            firstCardLeft);

        var toolbar = Component<Toolbar, ToolbarProps>(toolbarProps)
            .IsVisible(!focus);

        var statusBar = Component<StatusBar, StatusBarProps>(
            new StatusBarProps(
                p,
                focus,
                mode,
                setMode,
                () => setFocus(!focus),
                () => setStatsOpen(true),
                () => setConflictOpen(true)));

        var main = FlexColumn(
            titleBar,
            toolbar,
            body,
            statusBar.Flex(shrink: 0));

        var overlays = new List<Element>();
        if (settingsOpen)
        {
            overlays.Add(Component<SettingsPanel, SettingsPanelProps>(
                    new SettingsPanelProps(
                        p,
                        themeId,
                        colorMode,
                        aiSettings,
                        typewriter,
                        id => setThemeId(Themes.Resolve(id).Id),
                        setColorMode,
                        SaveAi,
                        () => setTypewriter(!typewriter),
                        () => setSettingsOpen(false)))
                .Grid(row: 0, column: 0));
        }

        if (aboutOpen)
        {
            overlays.Add(Component<AboutPanel, AboutPanelProps>(
                    new AboutPanelProps(p, () => setAboutOpen(false)))
                .Grid(row: 0, column: 0));
        }

        if (shortcutsOpen)
        {
            overlays.Add(ShortcutsOverlay(p, () => setShortcutsOpen(false)).Grid(row: 0, column: 0));
        }

        if (paletteMode != PaletteMode.Closed)
        {
            var paletteCommands = paletteMode == PaletteMode.Files
                ? BuildFileCommands()
                : BuildCommands(
                    p,
                    mode,
                    setMode,
                    aiVisible,
                    () => setAiOpen(!aiOpen),
                    () => setColorMode(dark ? "light" : "dark"),
                    () => setFocus(!focus),
                    typewriter,
                    () => setTypewriter(!typewriter),
                    themeId,
                    id => setThemeId(Themes.Resolve(id).Id),
                    OpenSettings,
                    OpenAbout,
                    OpenFind,
                    () => setShortcutsOpen(true),
                    () => dispatchPalette(_ => PaletteMode.Files),
                    () =>
                    {
                        dispatchPalette(_ => PaletteMode.Closed);
                        setSearchOpen(true);
                    });
            overlays.Add(Component<CommandPalette, CommandPaletteProps>(
                    new CommandPaletteProps(
                        p,
                        paletteMode,
                        paletteCommands,
                        () => dispatchPalette(_ => PaletteMode.Closed)))
                .Grid(row: 0, column: 0));
        }

        if (searchOpen)
        {
            overlays.Add(Component<SearchOverlay, SearchOverlayProps>(
                    new SearchOverlayProps(
                        p,
                        DocumentSession.WorkspacePath ?? string.Empty,
                        DocumentSession.Active?.Title ?? "当前文档",
                        DocumentSession.ActiveText,
                        () =>
                        {
                            setSearchOpen(false);
                            EditorBridge.Focus();
                        },
                        OpenHit))
                .Grid(row: 0, column: 0));
        }

        if (statsOpen)
        {
            overlays.Add(StatsOverlay(p, () => setStatsOpen(false)).Grid(row: 0, column: 0));
        }

        if (conflictOpen && DocumentSession.Active is { ExternalChanged: true } conflicted)
        {
            overlays.Add(ConflictOverlay(p, conflicted, () => setConflictOpen(false)).Grid(row: 0, column: 0));
        }

        var rootChildren = new List<Element> { main.Grid(row: 0, column: 0) };

        // 专注模式：悬停顶部 12 px 唤出工具栏浮层，离开即收回；浮层覆盖在内容之上，不挤压正文。
        rootChildren.Add(Border(Empty())
            .Height(12)
            .Background(p.Clear)
            .VAlign(VerticalAlignment.Top)
            .HAlign(HorizontalAlignment.Stretch)
            .IsVisible(focus)
            .OnMount(fe =>
            {
                if (fe is UIElement sensor)
                {
                    sensor.PointerEntered += (_, _) => setFocusBar(true);
                }
            })
            .Grid(row: 0, column: 0));

        if (focus && focusBar)
        {
            rootChildren.Add(Border(Component<Toolbar, ToolbarProps>(toolbarProps))
                .Height(Metrics.ToolbarHeight)
                .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
                .WithBorder(p.Hairline, 1)
                .VAlign(VerticalAlignment.Top)
                .Margin(top: 48)
                .OverlayMotion(Edge.Top, 200)
                .OnMount(fe =>
                {
                    if (fe is FrameworkElement overlay)
                    {
                        // 指针离开浮层后延迟收起，期间若重新移入浮层或其子控件（会再次触发 PointerEntered）则取消，
                        // 避免在子元素间移动或快速掠过边缘时误收起。
                        var version = 0;

                        async void CollapseLater()
                        {
                            var current = ++version;
                            await Task.Delay(120);
                            if (current == version && overlay.IsLoaded)
                            {
                                setFocusBar(false);
                            }
                        }

                        overlay.PointerEntered += (_, _) =>
                        {
                            version++;
                            setFocusBar(true);
                        };
                        overlay.PointerExited += (_, _) => CollapseLater();
                    }
                })
                .Grid(row: 0, column: 0));
        }

        rootChildren.AddRange(overlays);

        return Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                rootChildren.ToArray())
            .OnKeyDown(OnRootKeyDown)
            .RequestedTheme(p.IsDark ? ElementTheme.Dark : ElementTheme.Light)
            .Background(highContrast ? p.Base : p.Clear)
            .OnMount(OnRootMount);
    }

    private static ViewMode ParseMode(string? value) =>
        Enum.TryParse<ViewMode>(value, ignoreCase: true, out var mode) ? mode : ViewMode.Split;

    private static string ParseColorMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "light" => "light",
        "dark" => "dark",
        _ => "system",
    };

    private void OnRootMount(object fe)
    {
        if (fe is not FrameworkElement root)
        {
            return;
        }

        _rootHost = root;
        Motion.PlayEntrance(root);

        // 拖入文件到窗口任意位置即可打开。
        root.AllowDrop = true;
        root.DragOver += OnDragOver;
        root.Drop += OnDrop;
    }

    private static void RevealHost(FrameworkElement? host, float dx, float dy)
    {
        if (host is not null)
        {
            Motion.Reveal(host, dx, dy, 280);
        }
    }

    private static void SoftenHost(FrameworkElement? host)
    {
        if (host is not null)
        {
            Motion.Soften(host, 220);
        }
    }

    private static void OnDragOver(object sender, DragEventArgs args)
    {
        if (args.DataView.Contains(StandardDataFormats.StorageItems))
        {
            args.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private static async void OnDrop(object sender, DragEventArgs args)
    {
        if (!args.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        try
        {
            var items = await args.DataView.GetStorageItemsAsync();
            foreach (var item in items)
            {
                if (item is StorageFile file && IsMarkdownPath(file.Path))
                {
                    await DocumentSession.OpenPathAsync(file.Path);
                }
                else if (item is StorageFolder folder)
                {
                    // 拖入文件夹：设为工作区并在侧栏文件树展示其中的 Markdown 文件。
                    DocumentSession.SetWorkspace(folder.Path);
                    break;
                }
                else if (item is StorageFile image && DocumentSession.IsImagePath(image.Path))
                {
                    // 拖入图片：复制到文档旁 assets 目录并插入引用。
                    await DocumentSession.InsertImageAsync(image.Path);
                }
            }
        }
        catch
        {
            // 拖放解析失败不影响编辑。
        }
    }

    private static bool IsMarkdownPath(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".md", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>卡片间隙里的拖拽热区：按住左右拖动调整编辑/预览比例（26%–74%）。</summary>
    private Element SplitHandle(Palette p, Action<double> setRatio) =>
        Border(Border(Empty())
                .Width(2)
                .Height(36)
                .CornerRadius(1)
                .Background(p.Divider)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center))
            .Background(p.Clear)
            .AutomationName("调整编辑与预览分栏比例")
            .OnMount(fe =>
            {
                if (fe is not UIElement handle)
                {
                    return;
                }

                handle.PointerPressed += (_, args) =>
                {
                    _dragTotal = CardSpan(handle);
                    _dragStartRatio = _splitRatio;
                    _dragOriginX = args.GetCurrentPoint(null).Position.X;
                    _dragging = true;
                    handle.CapturePointer(args.Pointer);
                    args.Handled = true;
                };

                handle.PointerMoved += (_, args) =>
                {
                    if (!_dragging || _dragTotal <= 0)
                    {
                        return;
                    }

                    var x = args.GetCurrentPoint(null).Position.X;
                    var ratio = _dragStartRatio + ((x - _dragOriginX) / _dragTotal);
                    setRatio(Math.Clamp(ratio, 0.26, 0.74));
                };

                handle.PointerReleased += (_, args) =>
                {
                    _dragging = false;
                    handle.ReleasePointerCapture(args.Pointer);
                };

                handle.PointerCaptureLost += (_, _) => _dragging = false;
            });

    private static double CardSpan(DependencyObject handle)
    {
        var current = VisualTreeHelper.GetParent(handle);
        while (current is not null)
        {
            if (current is Grid grid && grid.ColumnDefinitions.Count >= 5)
            {
                return grid.ColumnDefinitions[2].ActualWidth + grid.ColumnDefinitions[4].ActualWidth;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return 0;
    }

    private static Element StatsOverlay(Palette p, Action onClose)
    {
        var text = DocumentSession.ActiveText;
        var words = TextStats.CountWords(text);
        var characters = TextStats.CountCharacters(text);
        var charactersNoSpace = TextStats.CountCharacters(text, includeSpaces: false);
        var paragraphs = TextStats.CountParagraphs(text);
        var lines = text.Length == 0 ? 1 : text.Count(ch => ch == '\n') + 1;
        var minutes = Math.Max(1, (int)Math.Ceiling(words / 300.0));

        Element Row(string label, string value) =>
            Grid(
                    columns: [GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    TextBlock(label)
                        .FontFamily(Fonts.Text)
                        .FontSize(11.5)
                        .Foreground(p.TextSecondary)
                        .VCenter()
                        .Grid(column: 0),
                    TextBlock(value)
                        .FontFamily(Fonts.Text)
                        .FontSize(11.5)
                        .SemiBold()
                        .Foreground(p.TextPrimary)
                        .VCenter()
                        .Grid(column: 1))
                .Padding(left: 2, top: 5, right: 2, bottom: 5);

        var card = Border(VStack(2,
                    TextBlock("文档统计")
                        .FontFamily(Fonts.Text)
                        .FontSize(12)
                        .SemiBold()
                        .Foreground(p.TextPrimary)
                        .Margin(left: 2, top: 0, right: 0, bottom: 4),
                    Row("字数", $"{words:N0}"),
                    Row("字符数（含空格）", $"{characters:N0}"),
                    Row("字符数（不含空格）", $"{charactersNoSpace:N0}"),
                    Row("段落", $"{paragraphs:N0}"),
                    Row("行", $"{lines:N0}"),
                    Row("预计阅读", $"{minutes} 分钟")))
            .Width(248)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 14, top: 12, right: 14, bottom: 10);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            Border(Empty())
                .Background(p.Clear)
                .Clickable(onClose)
                .Grid(row: 0, column: 0),
            card.HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Bottom)
                .Margin(left: 0, top: 0, right: 14, bottom: 36)
                .OverlayMotion(Edge.Bottom, 180)
                .Grid(row: 0, column: 0));
    }

    private static Element ConflictOverlay(Palette p, DocumentTab tab, Action onClose)
    {
        Element ActionChip(string label, bool primary, Action onClick) =>
            Border(TextBlock(label)
                    .FontFamily(Fonts.Text)
                    .FontSize(11)
                    .Foreground(primary ? p.Accent : p.TextSecondary)
                    .Center())
                .CornerRadius(Metrics.Radius)
                .Background(primary ? p.AccentSoft : p.Hover)
                .Interactive(hoverFill: primary ? p.Selection : (p.IsDark ? p.PanelStrong : p.Divider), pressedScale: 0.95f)
                .Padding(left: 10, top: 6, right: 10, bottom: 6)
                .Clickable(onClick)
                .AutomationName(label);

        var card = Border(VStack(10,
                    HStack(7,
                            Prim.GlyphIcon(Glyphs.Warning, p, 12, p.Warning),
                            TextBlock("文件已被外部修改")
                                .FontFamily(Fonts.Text)
                                .FontSize(12)
                                .SemiBold()
                                .Foreground(p.TextPrimary)
                                .VCenter()),
                    TextBlock("磁盘上的内容被其他程序改过了。重新加载会丢弃编辑器里未保存的改动；保留我的版本会覆盖磁盘文件。")
                        .FontFamily(Fonts.Text)
                        .FontSize(11)
                        .LineHeight(18)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                        .Foreground(p.TextSecondary),
                    HStack(6,
                        ActionChip("重新加载", true, () =>
                        {
                            DocumentSession.ReloadTab(tab);
                            onClose();
                        }),
                        ActionChip("保留我的版本", false, () =>
                        {
                            DocumentSession.KeepMine(tab);
                            onClose();
                        }),
                        ActionChip("稍后", false, onClose))))
            .Width(312)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 14, top: 12, right: 14, bottom: 12);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            Border(Empty())
                .Background(p.Clear)
                .Clickable(onClose)
                .Grid(row: 0, column: 0),
            card.HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Bottom)
                .Margin(left: 0, top: 0, right: 14, bottom: 36)
                .OverlayMotion(Edge.Bottom, 180)
                .Grid(row: 0, column: 0));
    }

    private static Element ShortcutsOverlay(Palette p, Action onClose)
    {
        var groups = new (string Title, (string Label, string Keys)[] Items)[]
        {
            ("文件", [
                ("新建文档", "Ctrl N"),
                ("打开文件", "Ctrl O"),
                ("保存 / 另存为", "Ctrl S / Ctrl Shift S"),
                ("快速打开文件", "Ctrl P"),
                ("关闭当前标签", "Ctrl W"),
                ("切换标签", "Ctrl Tab / Ctrl Shift Tab"),
            ]),
            ("编辑", [
                ("命令面板", "Ctrl K"),
                ("查找 / 替换", "Ctrl F / Ctrl H"),
                ("搜索工作区", "Ctrl Shift F"),
                ("撤销 / 重做", "Ctrl Z / Ctrl Y"),
                ("加粗 / 斜体", "Ctrl B / Ctrl I"),
                ("列表 / 任务 / 引用续写", "Enter"),
                ("缩进 / 反缩进", "Tab / Shift Tab"),
                ("上下移动行", "Alt ↑ / Alt ↓"),
                ("复制当前行", "Ctrl Shift D"),
                ("删除当前行", "Ctrl Shift K"),
            ]),
            ("视图", [
                ("编辑 / 分栏 / 预览", "Ctrl 1 / 2 / 3"),
                ("预览缩放", "Ctrl + / - / 0"),
                ("快捷键速查", "F1"),
                ("关闭浮层 / 退出专注", "Esc"),
            ]),
        };

        Element Row(string label, string keys) =>
            Grid(
                    columns: [GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    TextBlock(label)
                        .FontFamily(Fonts.Text)
                        .FontSize(11.5)
                        .Foreground(p.TextSecondary)
                        .VCenter()
                        .Grid(column: 0),
                    Border(TextBlock(keys)
                            .FontFamily(Fonts.Code)
                            .FontSize(10)
                            .Foreground(p.TextPrimary)
                            .VCenter())
                        .CornerRadius(Metrics.Radius)
                        .Background(p.Hover)
                        .Padding(left: 7, top: 2, right: 7, bottom: 2)
                        .Grid(column: 1))
                .Padding(left: 2, top: 4, right: 2, bottom: 4);

        var sections = new List<Element>();
        foreach (var (title, items) in groups)
        {
            sections.Add(TextBlock(title)
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(p.TextTertiary)
                .Margin(left: 2, top: 8, right: 2, bottom: 2));
            foreach (var (label, keys) in items)
            {
                sections.Add(Row(label, keys));
            }
        }

        var header = Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Star()],
            TextBlock("快捷键速查")
                .FontFamily(Fonts.Display)
                .FontSize(15)
                .SemiBold()
                .Foreground(p.TextPrimary)
                .VCenter()
                .Grid(column: 0),
            Border(Prim.GlyphIcon(Glyphs.Close, p, 9, p.TextTertiary))
                .Size(24, 24)
                .CornerRadius(Metrics.Radius)
                .Background(p.Clear)
                .Interactive(hoverFill: p.Hover, pressedScale: 0.92f)
                .Clickable(onClose)
                .AutomationName("关闭快捷键速查")
                .Grid(column: 1));

        var card = Border(VStack(6,
                header,
                Prim.Divider(p, 0),
                ScrollView(VStack(2, sections.ToArray())).MaxHeight(420)))
            .Width(440)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 18, top: 14, right: 18, bottom: 14);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            Border(Empty())
                .Background(p.Scrim)
                .Clickable(onClose)
                .FadeMotion(180)
                .Grid(row: 0, column: 0),
            card
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
                .PopMotion(180)
                .Grid(row: 0, column: 0));
    }

    private static List<PaletteCommand> BuildCommands(
        Palette p,
        ViewMode mode,
        Action<ViewMode> setMode,
        bool aiVisible,
        Action toggleAi,
        Action toggleTheme,
        Action toggleFocus,
        bool typewriter,
        Action toggleTypewriter,
        string themeId,
        Action<string> setTheme,
        Action openSettings,
        Action openAbout,
        Action<bool> openFind,
        Action openShortcuts,
        Action openQuickOpen,
        Action openSearch)
    {
        string ActiveSourceText()
        {
            var selected = EditorBridge.SelectedText;
            return selected.Length > 0 ? selected : DocumentSession.ActiveText;
        }

        var commands = new List<PaletteCommand>
        {
            new("文件", "新建文档", "Ctrl N", Glyphs.Add, DocumentSession.NewTab),
            new("文件", "打开文件…", "Ctrl O", Glyphs.OpenFile, () => _ = DocumentSession.OpenAsync()),
            new("文件", "打开文件夹…", string.Empty, Glyphs.Folder, () => _ = DocumentSession.OpenFolderAsync()),
            new("文件", "快速打开文件…", "Ctrl P", Glyphs.Search, openQuickOpen),
            new("文件", "保存", "Ctrl S", Glyphs.Document, () => _ = DocumentSession.SaveActiveAsync()),
            new("文件", "另存为…", "Ctrl Shift S", Glyphs.Document, () => _ = DocumentSession.SaveActiveAsync(forceDialog: true)),
            new("文件", "关闭当前标签", "Ctrl W", Glyphs.Close, () => DocumentSession.CloseTab(DocumentSession.Active.Id)),
            new("文件", "导出 PDF…", string.Empty, Glyphs.Export, () =>
            {
                // 编辑视图没有挂载预览，先切到分栏再导出。
                if (mode == ViewMode.Edit)
                {
                    setMode(ViewMode.Split);
                }

                _ = Exporter.ExportPdfAsync();
            }),
            new("文件", "导出 HTML…", string.Empty, Glyphs.Export, () =>
                _ = Exporter.ExportHtmlAsync(DocumentSession.ActiveText, p)),
            new("编辑", "撤销", "Ctrl Z", Glyphs.Undo, DocumentSession.Undo),
            new("编辑", "重做", "Ctrl Y", Glyphs.Redo, DocumentSession.Redo),
            new("编辑", "查找…", "Ctrl F", Glyphs.Search, () => openFind(false)),
            new("编辑", "替换…", "Ctrl H", Glyphs.Search, () => openFind(true)),
            new("编辑", "搜索工作区…", "Ctrl Shift F", Glyphs.Search, openSearch),
            new("编辑", "删除当前行", "Ctrl Shift K", Glyphs.Close, EditorBridge.DeleteLines),
            new("编辑", "转换为大写", string.Empty, Glyphs.Document, () => EditorBridge.TransformCase(TextCaseMode.Upper)),
            new("编辑", "转换为小写", string.Empty, Glyphs.Document, () => EditorBridge.TransformCase(TextCaseMode.Lower)),
            new("编辑", "转换为标题大小写", string.Empty, Glyphs.Document, () => EditorBridge.TransformCase(TextCaseMode.Title)),
            new("编辑", "加粗", "Ctrl B", Glyphs.Document, () => EditorBridge.ToggleWrap("**", "**")),
            new("编辑", "斜体", "Ctrl I", Glyphs.Document, () => EditorBridge.ToggleWrap("_", "_")),
            new("编辑", "行内代码", string.Empty, Glyphs.Document, () => EditorBridge.ToggleWrap("`", "`")),
            new("编辑", "插入链接", string.Empty, Glyphs.Document, EditorBridge.InsertLink),
            new("编辑", "引用块", string.Empty, Glyphs.Document, EditorBridge.ToggleQuote),
            new("编辑", "设为一级标题", string.Empty, Glyphs.Document, () => EditorBridge.ToggleHeading(1)),
            new("编辑", "设为二级标题", string.Empty, Glyphs.Document, () => EditorBridge.ToggleHeading(2)),
            new("编辑", "设为三级标题", string.Empty, Glyphs.Document, () => EditorBridge.ToggleHeading(3)),
            new("编辑", "插入代码块", string.Empty, Glyphs.Document, () => DocumentSession.InsertSnippet("```\n$0\n```")),
            new("编辑", "插入表格", string.Empty, Glyphs.Document, () => DocumentSession.InsertSnippet("| 列 1 | 列 2 |\n| --- | --- |\n| 内容 | 内容 |$0")),
            new("编辑", "插入任务列表", string.Empty, Glyphs.Document, () => DocumentSession.InsertSnippet("- [ ] $0")),
            new("编辑", "插入图片…", string.Empty, Glyphs.Document, () => _ = DocumentSession.InsertImageFromPickerAsync()),
            new("编辑", "插入注释", string.Empty, Glyphs.Document, () => DocumentSession.InsertSnippet("<!-- $0 -->")),
            new("编辑", "插入目录", string.Empty, Glyphs.Document, () =>
            {
                var toc = MarkdownToc.Build(DocumentSession.ActiveText);
                DocumentSession.InsertSnippet(toc.Length > 0 ? toc + "$0" : "<!-- 没有可生成的标题 -->$0");
            }),
            new("编辑", "格式化表格", string.Empty, Glyphs.Document, EditorBridge.FormatTable),
            new("编辑", "复制为 HTML", string.Empty, Glyphs.Copy, () => Exporter.CopyAsHtml(ActiveSourceText())),
            new("编辑", "复制为纯文本", string.Empty, Glyphs.Copy, () => Exporter.CopyAsPlainText(ActiveSourceText())),
            new("视图", "切换到编辑视图", "Ctrl 1", Glyphs.Document, () => setMode(ViewMode.Edit)),
            new("视图", "切换到分栏视图", "Ctrl 2", Glyphs.Document, () => setMode(ViewMode.Split)),
            new("视图", "切换到预览视图", "Ctrl 3", Glyphs.Document, () => setMode(ViewMode.Preview)),
            new("视图", "下一个标签", "Ctrl Tab", Glyphs.ChevronRight, () => DocumentSession.CycleTab(1)),
            new("视图", "上一个标签", "Ctrl Shift Tab", Glyphs.ChevronLeft, () => DocumentSession.CycleTab(-1)),
        };

        // AI 相关命令仅在显示开关打开且配置就绪时出现。
        if (aiVisible)
        {
            commands.Add(new PaletteCommand("视图", "切换 AI 面板", string.Empty, Glyphs.Ai, toggleAi));
        }

        commands.Add(new PaletteCommand("视图", "切换专注模式", string.Empty, Glyphs.Settings, toggleFocus));
        commands.Add(new PaletteCommand(
            "视图",
            typewriter ? "关闭打字机模式" : "开启打字机模式",
            string.Empty,
            Glyphs.Document,
            toggleTypewriter));
        commands.Add(new PaletteCommand("视图", "预览回到顶部", string.Empty, Glyphs.Document, () => PreviewBridge.ScrollToRatio(0, animate: true)));
        commands.Add(new PaletteCommand("视图", "放大预览", "Ctrl +", Glyphs.ZoomIn, PreviewBridge.ZoomIn));
        commands.Add(new PaletteCommand("视图", "缩小预览", "Ctrl -", Glyphs.ZoomOut, PreviewBridge.ZoomOut));
        commands.Add(new PaletteCommand("视图", "重置预览缩放", "Ctrl 0", Glyphs.Refresh, PreviewBridge.ResetZoom));
        commands.Add(new PaletteCommand("设置", "打开设置", string.Empty, Glyphs.Settings, openSettings));
        commands.Add(new PaletteCommand("设置", "打开关于", string.Empty, Glyphs.Info, openAbout));
        commands.Add(new PaletteCommand("设置", "快捷键速查", "F1", Glyphs.Info, openShortcuts));
        commands.Add(new PaletteCommand("设置", "切换明暗主题", string.Empty, Glyphs.Sun, toggleTheme));

        if (DocumentSession.WorkspacePath is not null)
        {
            // 插在「编辑」组之前，保证「文件」组在命令面板里保持连续。
            var insertAt = commands.FindIndex(command => command.Group == "编辑");
            commands.Insert(
                insertAt < 0 ? commands.Count : insertAt,
                new PaletteCommand("文件", "关闭工作区", string.Empty, Glyphs.Close, DocumentSession.CloseWorkspace));
        }

        foreach (var theme in Themes.All)
        {
            var id = theme.Id;
            var selected = string.Equals(theme.Id, themeId, StringComparison.OrdinalIgnoreCase);
            commands.Add(new PaletteCommand(
                "主题",
                $"切换到「{theme.Name}」主题",
                selected ? "当前" : string.Empty,
                Glyphs.Theme,
                () => setTheme(id)));
        }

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

        // 追加最近打开过、当前未打开的磁盘文件，点击即重新打开。
        var knownLabels = new HashSet<string>(
            DocumentSession.Tabs.Select(tab => tab.Title),
            StringComparer.OrdinalIgnoreCase);
        var openPaths = new HashSet<string>(
            DocumentSession.Tabs
                .Where(tab => !string.IsNullOrEmpty(tab.Path))
                .Select(tab => tab.Path!),
            StringComparer.OrdinalIgnoreCase);

        foreach (var path in DocumentSession.RecentFiles)
        {
            if (string.IsNullOrWhiteSpace(path) || openPaths.Contains(path) || !File.Exists(path))
            {
                continue;
            }

            var label = Path.GetFileName(path);
            if (!knownLabels.Add(label))
            {
                // 不同目录的同名文件用上级目录名区分，同时避免命令面板行 key 冲突。
                var parent = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
                label = string.IsNullOrEmpty(parent) ? $"{label} · {path}" : $"{label} · {parent}";
                if (!knownLabels.Add(label))
                {
                    continue;
                }
            }

            commands.Add(new PaletteCommand(
                "最近文件",
                label,
                "最近打开",
                Glyphs.Document,
                () => _ = DocumentSession.OpenPathAsync(path)));
        }

        return commands;
    }

    /// <summary>快速打开（Ctrl+P）的文件列表：已打开标签、工作区文件、最近文件，按输入模糊匹配。</summary>
    private static List<PaletteCommand> BuildFileCommands()
    {
        var commands = new List<PaletteCommand>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = DocumentSession.Active;

        static string ParentName(string? path) =>
            Path.GetFileName(Path.GetDirectoryName(path ?? string.Empty) ?? string.Empty);

        string UniqueLabel(string label, string path)
        {
            if (usedLabels.Add(label))
            {
                return label;
            }

            var parent = ParentName(path);
            var qualified = string.IsNullOrEmpty(parent) ? $"{label} · {path}" : $"{label} · {parent}";
            if (usedLabels.Add(qualified))
            {
                return qualified;
            }

            var suffix = 2;
            string candidate;
            do
            {
                candidate = $"{qualified} ({suffix++})";
            }
            while (!usedLabels.Add(candidate));

            return candidate;
        }

        foreach (var tab in DocumentSession.Tabs)
        {
            string hint;
            if (ReferenceEquals(tab, active))
            {
                hint = "当前";
            }
            else if (string.IsNullOrEmpty(tab.Path))
            {
                hint = "未保存";
            }
            else
            {
                var parent = ParentName(tab.Path);
                hint = string.IsNullOrEmpty(parent) ? "已保存" : parent;
            }

            if (!string.IsNullOrEmpty(tab.Path))
            {
                seenPaths.Add(tab.Path!);
            }

            var id = tab.Id;
            var label = UniqueLabel(tab.Title, tab.Path ?? tab.Title);
            commands.Add(new PaletteCommand(
                "已打开",
                label,
                hint,
                Glyphs.Document,
                () => DocumentSession.Activate(id)));
        }

        var workspace = DocumentSession.WorkspacePath;
        if (!string.IsNullOrEmpty(workspace))
        {
            foreach (var entry in DocumentSession.WorkspaceEntries)
            {
                if (entry.IsDirectory)
                {
                    continue;
                }

                var full = Path.Combine(workspace, entry.RelativePath);
                if (!seenPaths.Add(full))
                {
                    continue;
                }

                var relative = entry.RelativePath.Replace('\\', '/');
                var parent = Path.GetDirectoryName(entry.RelativePath);
                var hint = string.IsNullOrEmpty(parent) ? "工作区" : parent.Replace('\\', '/');
                var label = UniqueLabel(relative, full);
                commands.Add(new PaletteCommand(
                    "工作区",
                    label,
                    hint,
                    Glyphs.Folder,
                    () => _ = DocumentSession.OpenPathAsync(full)));
            }
        }

        foreach (var path in DocumentSession.RecentFiles)
        {
            if (string.IsNullOrWhiteSpace(path) || !seenPaths.Add(path) || !File.Exists(path))
            {
                continue;
            }

            var target = path;
            var label = UniqueLabel(Path.GetFileName(path), path);
            commands.Add(new PaletteCommand(
                "最近文件",
                label,
                "最近",
                Glyphs.Document,
                () => _ = DocumentSession.OpenPathAsync(target)));
        }

        return commands;
    }
}
