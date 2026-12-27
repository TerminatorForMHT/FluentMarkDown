using System.Globalization;
using System.Numerics;
using System.Text.Json;
using FluentMarkdown.App.Theming;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Launcher = Windows.System.Launcher;

namespace FluentMarkdown.App.Hosting;

/// <summary>
/// 编辑器与预览之间的桥：编辑控件把文本推进来，预览在 120ms 静止后重绘；
/// 同时负责编辑→预览的滚动同步（预览侧滚动时暂停 1.5s）、本地图片虚拟主机映射、
/// 代码块复制回传与 PDF 导出。全程不经过 Reactor state，因此键入不会触发整棵元素树重渲染。
/// </summary>
internal static class PreviewBridge
{
    private const double PreviewScrollPauseMilliseconds = 1500;
    /// <summary>编辑→预览滚动同步的最小下发间隔；预览侧用 rAF 在两次下发之间补间，避免逐帧跨进程刷脚本。</summary>
    private const double PreviewScrollSyncIntervalMilliseconds = 24;
    private const double MinZoom = 0.5;
    private const double MaxZoom = 2.0;
    private const double ZoomStep = 0.1;

    /// <summary>预览裁切圆角：卡片圆角 8 减去 1px 发丝边框，让 WebView2 内容贴合卡片内缘。</summary>
    private const float PreviewClipRadius = 7f;

    private static WebView2? _view;
    private static CompositionRoundedRectangleGeometry? _clipGeometry;
    private static bool _ready;
    private static Palette _palette = Palette.Light;
    private static bool _highContrast;
    private static string _markdown = DocumentDefaults.Sample;
    private static DispatcherQueueTimer? _timer;
    private static DateTime _lastScrollSync = DateTime.MinValue;
    private static DateTime _previewScrolledAt = DateTime.MinValue;
    private static DispatcherQueueTimer? _scrollSyncTimer;
    private static double _lastRatio;
    private static string? _mappedFolder;
    private static double _zoom = 1.0;

    public static bool IsDark => _palette.IsDark;

    public static bool IsReady => _ready && _view is not null;

    /// <summary>当前预览缩放比例（1.0 为 100%）。</summary>
    public static double Zoom => _zoom;

    public static void ZoomIn() => SetZoom(_zoom + ZoomStep);

    public static void ZoomOut() => SetZoom(_zoom - ZoomStep);

    public static void ResetZoom() => SetZoom(1.0);

    /// <summary>设置预览缩放比例（0.5–2.0），同步到预览页面的 CSS 缩放。</summary>
    public static void SetZoom(double zoom)
    {
        var next = Math.Clamp(Math.Round(zoom, 2), MinZoom, MaxZoom);
        if (Math.Abs(next - _zoom) < 0.001)
        {
            return;
        }

        _zoom = next;
        ApplyZoom();
    }

    private static void ApplyZoom()
    {
        if (!_ready || _view is null)
        {
            return;
        }

        // WinUI 的 WebView2 不暴露 ZoomFactor，用标准 CSS zoom 缩放根元素；
        // 每次 NavigateToString 后都要重新应用（见 NavigationCompleted）。
        var value = _zoom.ToString("0.###", CultureInfo.InvariantCulture);
        _ = SafeExecuteAsync($"document.documentElement.style.zoom = '{value}'");
    }

    public static void Attach(WebView2 view)
    {
        _view = view;
        _ready = false;
        _mappedFolder = null;
        _clipGeometry = null;
        view.DefaultBackgroundColor = Microsoft.UI.Colors.Transparent;
        view.SizeChanged += (_, _) => UpdateRoundedClip(view);
        UpdateRoundedClip(view);

        view.Unloaded += (_, _) =>
        {
            if (!ReferenceEquals(_view, view))
            {
                return;
            }

            _view = null;
            _ready = false;
            _mappedFolder = null;
            _clipGeometry = null;
            _scrollSyncTimer?.Stop();
        };

        view.CoreWebView2Initialized += (_, _) => OnInitialized(view);
        _ = view.EnsureCoreWebView2Async();
    }

    public static void Update(string markdown)
    {
        _markdown = markdown;
        Schedule();
    }

    public static void SetTheme(Palette palette, bool highContrast = false)
    {
        if (_palette == palette && _highContrast == highContrast)
        {
            return;
        }

        _palette = palette;
        _highContrast = highContrast;
        Render();
    }

    /// <summary>编辑侧滚动时记录最新比例并同步给预览（预览侧缓动跟随）；预览侧刚滚动过 1.5s 内暂停同步。</summary>
    public static void SyncScroll(double ratio)
    {
        _lastRatio = Math.Clamp(ratio, 0.0, 1.0);
        if (!_ready || _view is null || IsPreviewScrollPaused())
        {
            return;
        }

        var elapsed = (DateTime.UtcNow - _lastScrollSync).TotalMilliseconds;
        if (elapsed >= PreviewScrollSyncIntervalMilliseconds)
        {
            _lastScrollSync = DateTime.UtcNow;
            ScrollToRatio(_lastRatio, animate: true);
            return;
        }

        // 节流窗口内跳过的滚动不丢弃：补发一次最新比例，保证停下来时预览停在准确位置。
        ScheduleTrailingScrollSync((int)Math.Ceiling(PreviewScrollSyncIntervalMilliseconds - elapsed));
    }

    private static bool IsPreviewScrollPaused() =>
        (DateTime.UtcNow - _previewScrolledAt).TotalMilliseconds < PreviewScrollPauseMilliseconds;

    private static void ScheduleTrailingScrollSync(int delayMilliseconds)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            return;
        }

        if (_scrollSyncTimer is null)
        {
            _scrollSyncTimer = queue.CreateTimer();
            _scrollSyncTimer.IsRepeating = false;
            _scrollSyncTimer.Tick += (_, _) =>
            {
                if (!_ready || _view is null || IsPreviewScrollPaused())
                {
                    return;
                }

                _lastScrollSync = DateTime.UtcNow;
                ScrollToRatio(_lastRatio, animate: true);
            };
        }

        _scrollSyncTimer.Stop();
        _scrollSyncTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, delayMilliseconds));
        _scrollSyncTimer.Start();
    }

    /// <summary>切换文档 / 恢复会话时记录编辑区滚动比例；预览导航完成或切换文档后直接定位，不播放滚动动画。</summary>
    public static void RestoreScroll(double ratio)
    {
        _lastRatio = Math.Clamp(ratio, 0.0, 1.0);
        _previewScrolledAt = DateTime.MinValue;
        _lastScrollSync = DateTime.MinValue;
        _scrollSyncTimer?.Stop();
        if (_ready && _view is not null)
        {
            ScrollToRatio(_lastRatio);
        }
    }

    /// <summary>把预览滚动到指定纵向比例（0=顶部，1=底部）；animate 为 true 时由预览侧缓动跟随。</summary>
    public static void ScrollToRatio(double ratio, bool animate = false)
    {
        if (!_ready || _view is null)
        {
            return;
        }

        var value = Math.Clamp(ratio, 0.0, 1.0).ToString("0.###", CultureInfo.InvariantCulture);
        var smooth = animate ? "true" : "false";
        _ = SafeExecuteAsync($"window.__syncScroll && window.__syncScroll({value}, {smooth})");
    }

    /// <summary>把当前预览内容打印为 PDF；预览尚未就绪时返回 false。</summary>
    public static async Task<bool> PrintToPdfAsync(string path)
    {
        if (!_ready || _view?.CoreWebView2 is null)
        {
            return false;
        }

        try
        {
            return await _view.CoreWebView2.PrintToPdfAsync(path, null);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>等待预览就绪（导出 PDF 前在模式切换后的短暂等待）。</summary>
    public static async Task<bool> WaitUntilReadyAsync(int timeoutMilliseconds = 1500)
    {
        var waited = 0;
        while (!IsReady && waited < timeoutMilliseconds)
        {
            await Task.Delay(50);
            waited += 50;
        }

        return IsReady;
    }

    /// <summary>
    /// 预览圆角裁切：WebView2 由独立合成层承载，父级 Border.CornerRadius 裁不到它。
    /// 这里给 WebView2 的视觉层挂一个圆角矩形几何裁切，随控件尺寸同步更新，消除四角直角。
    /// </summary>
    private static void UpdateRoundedClip(WebView2 view)
    {
        try
        {
            if (view.ActualWidth <= 0 || view.ActualHeight <= 0)
            {
                return;
            }

            var visual = ElementCompositionPreview.GetElementVisual(view);
            var compositor = visual.Compositor;
            if (_clipGeometry is null || _clipGeometry.Compositor != compositor)
            {
                _clipGeometry = compositor.CreateRoundedRectangleGeometry();
                _clipGeometry.CornerRadius = new Vector2(PreviewClipRadius, PreviewClipRadius);
                visual.Clip = compositor.CreateGeometricClip(_clipGeometry);
            }

            _clipGeometry.Size = new Vector2((float)view.ActualWidth, (float)view.ActualHeight);
        }
        catch
        {
            // 裁切失败时保持直角显示，不影响预览内容。
        }
    }

    private static void OnInitialized(WebView2 view)
    {
        var core = view.CoreWebView2;
        if (core is null)
        {
            return;
        }

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.WebMessageReceived += (_, args) => HandleWebMessage(args);
        core.NavigationCompleted += (_, _) =>
        {
            ApplyZoom();
            RestoreScrollAfterNavigation();
        };

        _ready = true;
        Render();
    }

    /// <summary>每次重渲染导航完成后把预览滚回编辑侧当前比例，避免跳到顶部。</summary>
    private static void RestoreScrollAfterNavigation()
    {
        if (_lastRatio <= 0.0001)
        {
            return;
        }

        ScrollToRatio(_lastRatio);
    }

    private static void HandleWebMessage(CoreWebView2WebMessageReceivedEventArgs payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload.WebMessageAsJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var typeElement) || typeElement.GetString() is not { } type)
            {
                return;
            }

            switch (type)
            {
                case "userScroll":
                    _previewScrolledAt = DateTime.UtcNow;
                    return;
                case "copy":
                    CopyToClipboard(root);
                    return;
                case "toggleTask":
                    if (root.TryGetProperty("index", out var indexElement) && indexElement.TryGetInt32(out var index))
                    {
                        DocumentSession.ToggleTask(index);
                    }

                    return;
                case "openLink":
                    var href = root.TryGetProperty("href", out var hrefElement) ? hrefElement.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(href))
                    {
                        _ = OpenLinkAsync(href!);
                    }

                    return;
            }
        }
        catch
        {
            // 消息解析失败不影响预览。
        }
    }

    private static void CopyToClipboard(JsonElement root)
    {
        var text = root.TryGetProperty("text", out var content) ? content.GetString() : null;
        if (text is null)
        {
            return;
        }

        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }

    /// <summary>预览内链接：外部地址交给系统浏览器，本地 Markdown 在应用内打开，其它本地文件交给默认程序。</summary>
    private static async Task OpenLinkAsync(string href)
    {
        try
        {
            var value = href.Trim();
            if (value.Length == 0)
            {
                return;
            }

            if (value.StartsWith("//", StringComparison.Ordinal))
            {
                value = "https:" + value;
            }

            if (Path.IsPathRooted(value))
            {
                await OpenLocalPathAsync(Path.GetFullPath(value));
                return;
            }

            if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                if (uri.Scheme is "http" or "https" or "mailto")
                {
                    await Launcher.LaunchUriAsync(uri);
                    return;
                }

                if (uri.IsFile)
                {
                    await OpenLocalPathAsync(uri.LocalPath);
                }

                return;
            }

            // 相对路径：按当前文档所在目录解析（去掉 #片段 与 ?查询）。
            var documentPath = DocumentSession.Active?.Path;
            var directory = string.IsNullOrEmpty(documentPath) ? null : Path.GetDirectoryName(documentPath);
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            var relative = value;
            var cut = relative.IndexOfAny(['#', '?']);
            if (cut >= 0)
            {
                relative = relative[..cut];
            }

            if (relative.Length == 0)
            {
                return;
            }

            relative = Uri.UnescapeDataString(relative).Replace('/', Path.DirectorySeparatorChar);
            var full = Path.GetFullPath(Path.Combine(directory, relative));
            await OpenLocalPathAsync(full);
        }
        catch
        {
            // 链接无法解析或目标不存在时静默忽略。
        }
    }

    private static async Task OpenLocalPathAsync(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var extension = Path.GetExtension(path);
        if (extension.Equals(".md", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))
        {
            await DocumentSession.OpenPathAsync(path);
            return;
        }

        var file = await StorageFile.GetFileFromPathAsync(path);
        await Launcher.LaunchFileAsync(file);
    }

    private static void Schedule()
    {
        if (_view is null)
        {
            return;
        }

        _timer ??= CreateTimer();
        if (_timer is null)
        {
            Render();
            return;
        }

        _timer.Stop();
        _timer.Start();
    }

    private static DispatcherQueueTimer? CreateTimer()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            return null;
        }

        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(120);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => Render();
        return timer;
    }

    private static void Render()
    {
        if (!_ready || _view is null)
        {
            return;
        }

        try
        {
            SyncVirtualHost(ResolveDocumentFolder());
            _view.NavigateToString(PreviewDocument.Build(_markdown, _palette, _mappedFolder, _highContrast));
        }
        catch
        {
            _ready = false;
        }
    }

    private static string? ResolveDocumentFolder()
    {
        try
        {
            var path = DocumentSession.Active?.Path;
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(path);
            return !string.IsNullOrEmpty(directory) && Directory.Exists(directory) ? directory : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>把当前文档所在目录映射到预览虚拟主机（fmd.local），供相对路径图片加载。</summary>
    private static void SyncVirtualHost(string? folder)
    {
        var core = _view?.CoreWebView2;
        if (core is null)
        {
            return;
        }

        if (string.Equals(_mappedFolder, folder, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            if (_mappedFolder is not null)
            {
                core.ClearVirtualHostNameToFolderMapping(PreviewDocument.VirtualHostName);
                _mappedFolder = null;
            }

            if (folder is not null)
            {
                core.SetVirtualHostNameToFolderMapping(
                    PreviewDocument.VirtualHostName,
                    folder,
                    CoreWebView2HostResourceAccessKind.Allow);
                _mappedFolder = folder;
            }
        }
        catch
        {
            // 映射失败时不改写图片地址，保持原样。
            _mappedFolder = null;
        }
    }

    private static async Task SafeExecuteAsync(string script)
    {
        var view = _view;
        if (view is null)
        {
            return;
        }

        try
        {
            await view.ExecuteScriptAsync(script);
        }
        catch
        {
            // 脚本执行失败忽略。
        }
    }
}
