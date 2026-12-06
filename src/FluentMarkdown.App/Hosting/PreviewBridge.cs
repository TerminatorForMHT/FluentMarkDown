using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace FluentMarkdown.App.Hosting;

/// <summary>
/// 编辑器与预览之间的单向桥：编辑控件把文本推进来，预览在 140ms 静止后重绘。
/// 全程不经过 Reactor state，因此键入不会触发整棵元素树重渲染。
/// </summary>
internal static class PreviewBridge
{
    private static WebView2? _view;
    private static bool _ready;
    private static bool _dark;
    private static string _markdown = DocumentDefaults.Sample;
    private static DispatcherQueueTimer? _timer;

    public static void Attach(WebView2 view)
    {
        _view = view;
        _ready = false;
        view.DefaultBackgroundColor = Microsoft.UI.Colors.Transparent;

        view.Unloaded += (_, _) =>
        {
            if (!ReferenceEquals(_view, view))
            {
                return;
            }

            _view = null;
            _ready = false;
        };

        view.CoreWebView2Initialized += (_, _) => OnInitialized(view);
        _ = view.EnsureCoreWebView2Async();
    }

    public static void Update(string markdown)
    {
        _markdown = markdown;
        Schedule();
    }

    public static void SetTheme(bool dark)
    {
        if (_dark == dark)
        {
            return;
        }

        _dark = dark;
        Render();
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

        _ready = true;
        Render();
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
        timer.Interval = TimeSpan.FromMilliseconds(140);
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
            _view.NavigateToString(PreviewDocument.Build(_markdown, _dark));
        }
        catch
        {
            _ready = false;
        }
    }
}
