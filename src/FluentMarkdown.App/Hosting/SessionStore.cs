using System.Text.Json;

namespace FluentMarkdown.App.Hosting;

internal sealed record SessionTabState
{
    public string? Path { get; init; }

    public string Title { get; init; } = string.Empty;

    public int Caret { get; init; }

    /// <summary>编辑区纵向滚动比例（0=顶部，1=底部）。</summary>
    public double Scroll { get; init; }
}

/// <summary>上次会话快照：打开的标签、活动标签、光标、滚动位置、视图模式与面板开关。</summary>
internal sealed class SessionState
{
    public List<SessionTabState> Tabs { get; set; } = [];

    public int ActiveIndex { get; set; }

    public string Mode { get; set; } = "Split";

    public double SplitRatio { get; set; } = 0.5;

    public bool SidebarOpen { get; set; } = true;

    public bool AiOpen { get; set; } = true;

    public bool Typewriter { get; set; }

    /// <summary>界面主题 id（如 fluent / warm / forest / ocean / sakura），缺失时回退默认主题。</summary>
    public string Theme { get; set; } = "fluent";

    /// <summary>明暗模式：system / light / dark，默认跟随系统。</summary>
    public string ColorMode { get; set; } = "system";

    /// <summary>工作区根目录；为空表示未打开工作区。</summary>
    public string? WorkspacePath { get; set; }

    /// <summary>最近打开过的文件路径（最新在前，最多 12 条）。</summary>
    public List<string> RecentFiles { get; set; } = [];
}

/// <summary>把会话快照读写到本地应用数据目录，启动时恢复上次的写作现场。</summary>
internal static class SessionStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    private static SessionState? _state;
    private static DateTime _lastWrite = DateTime.MinValue;
    private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _flushTimer;

    private static string FilePath
    {
        get
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FluentMarkdown");
            return Path.Combine(directory, "session.json");
        }
    }

    /// <summary>读取缓存中的会话状态；首次调用时从磁盘加载。</summary>
    public static SessionState Load()
    {
        if (_state is not null)
        {
            return _state;
        }

        try
        {
            if (File.Exists(FilePath))
            {
                _state = JsonSerializer.Deserialize<SessionState>(File.ReadAllText(FilePath), Options);
            }
        }
        catch
        {
            // 快照损坏时回退到默认会话。
        }

        return _state ??= new SessionState();
    }

    public static void UpdateTabs(IReadOnlyList<SessionTabState> tabs, int activeIndex)
    {
        var state = Load();
        state.Tabs = [.. tabs];
        state.ActiveIndex = activeIndex;
        Save();
    }

    public static void UpdateUi(string mode, double splitRatio, bool aiOpen, bool typewriter, string theme, string colorMode)
    {
        var state = Load();
        state.Mode = mode;
        state.SplitRatio = splitRatio;
        state.SidebarOpen = true;
        state.AiOpen = aiOpen;
        state.Typewriter = typewriter;
        state.Theme = theme;
        state.ColorMode = colorMode;
        Save();
    }

    public static void UpdateWorkspace(string? workspacePath)
    {
        var state = Load();
        state.WorkspacePath = workspacePath;
        Save();
    }

    public static void UpdateRecentFiles(IReadOnlyList<string> recentFiles)
    {
        var state = Load();
        state.RecentFiles = [.. recentFiles];
        Save();
    }

    /// <summary>立即把当前快照写盘（退出前调用，跳过写盘节流）。</summary>
    public static void Flush()
    {
        if (_state is null)
        {
            return;
        }

        _flushTimer?.Stop();
        Write();
    }

    private static void Save()
    {
        if (_state is null)
        {
            return;
        }

        // 连续变更（如滚动、拖拽分栏）时合并为最多每 400ms 一次写盘。
        var now = DateTime.UtcNow;
        if ((now - _lastWrite).TotalMilliseconds < 400)
        {
            ScheduleFlush();
            return;
        }

        Write();
    }

    private static void ScheduleFlush()
    {
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            return;
        }

        if (_flushTimer is null)
        {
            _flushTimer = queue.CreateTimer();
            _flushTimer.Interval = TimeSpan.FromMilliseconds(400);
            _flushTimer.IsRepeating = false;
            _flushTimer.Tick += (_, _) =>
            {
                _flushTimer?.Stop();
                Write();
            };
        }

        if (!_flushTimer.IsRunning)
        {
            _flushTimer.Start();
        }
    }

    private static void Write()
    {
        if (_state is null)
        {
            return;
        }

        try
        {
            var path = FilePath;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            _lastWrite = DateTime.UtcNow;
            File.WriteAllText(path, JsonSerializer.Serialize(_state, Options));
        }
        catch
        {
            // 写快照失败不影响编辑本身。
        }
    }
}
