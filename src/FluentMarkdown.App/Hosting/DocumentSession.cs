using System.Text;
using FluentMarkdown.Core;
using Microsoft.UI.Dispatching;

namespace FluentMarkdown.App.Hosting;

internal sealed class DocumentTab
{
    public required string Id { get; init; }

    public required string Title { get; set; }

    public string? Path { get; set; }

    public string Text { get; set; } = string.Empty;

    public string SavedText { get; set; } = string.Empty;

    public bool HadBom { get; set; }

    public DateTime? SavedAt { get; set; }

    /// <summary>上次与磁盘同步时文件的最后写入时间（UTC），用于检测外部修改。</summary>
    public DateTime? DiskStamp { get; set; }

    /// <summary>文件在外部被修改过；暂停自动保存，等待用户选择重新加载或保留自己的版本。</summary>
    public bool ExternalChanged { get; set; }

    /// <summary>光标在文档中的字符偏移，用于会话恢复。</summary>
    public int Caret { get; set; }

    /// <summary>编辑区纵向滚动比例（0=顶部，1=底部），用于会话恢复。</summary>
    public double Scroll { get; set; }

    public List<string> UndoStack { get; } = [];

    public List<string> RedoStack { get; } = [];

    public DateTime LastHistoryPush { get; set; }

    public bool IsDirty => !string.Equals(Text, SavedText, StringComparison.Ordinal);
}

/// <summary>
/// 多标签文档会话。正文由这里持有，编辑控件只是一个可随时重挂载的视图。
/// 自动保存 800ms 防抖；未命名文档落到本地应用数据目录。
/// </summary>
internal static class DocumentSession
{
    private const int MaxRecentFiles = 12;
    private static readonly List<DocumentTab> TabsInternal = [];
    private static readonly SemaphoreSlim SaveGate = new(1, 1);
    private static readonly object WriteGate = new();
    private static DispatcherQueueTimer? _autoSaveTimer;
    private static int _untitled;
    private static bool _initialized;
    private static bool _forceBoundary;

    public static event Action? Changed;

    public static IReadOnlyList<DocumentTab> Tabs => TabsInternal;

    public static DocumentTab Active { get; private set; } = null!;

    public static string ActiveText => Active.Text;

    /// <summary>当前工作区根目录；为空表示未打开工作区。</summary>
    public static string? WorkspacePath { get; private set; }

    /// <summary>最近打开过的外部文件（最新在前，最多 12 条）。</summary>
    public static IReadOnlyList<string> RecentFiles => SessionStore.Load().RecentFiles;

    /// <summary>工作区扫描结果（目录与 Markdown 文件，按树顺序展开）。</summary>
    public static IReadOnlyList<WorkspaceEntry> WorkspaceEntries { get; private set; } = [];

    private static string LocalDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FluentMarkdown");

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        var workspace = SessionStore.Load().WorkspacePath;
        if (!string.IsNullOrEmpty(workspace) && Directory.Exists(workspace))
        {
            ApplyWorkspace(workspace, persist: false);
        }

        if (!RestoreSession())
        {
            var tab = new DocumentTab
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = "设计规范.md",
            };

            tab.Text = tab.SavedText = DocumentDefaults.Sample;
            TabsInternal.Add(tab);
            Active = tab;
        }

        // 未命名编号接着已恢复的标签继续递增，避免重启后新建同名未命名文档覆盖旧文件。
        _untitled = TabsInternal
            .Select(tab => ParseUntitledIndex(tab.Title))
            .DefaultIfEmpty(0)
            .Max();
        TrackRestoredRecent();
    }

    /// <summary>把本次恢复的标签写回最近文件历史（活动标签排最前，随后按标签顺序）。</summary>
    private static void TrackRestoredRecent()
    {
        for (var i = TabsInternal.Count - 1; i >= 0; i--)
        {
            TrackRecent(TabsInternal[i].Path);
        }

        TrackRecent(Active.Path);
    }

    /// <summary>从上次会话快照恢复标签；没有任何可用文件时返回 false。</summary>
    private static bool RestoreSession()
    {
        var state = SessionStore.Load();
        foreach (var saved in state.Tabs)
        {
            if (string.IsNullOrEmpty(saved.Path) || !File.Exists(saved.Path))
            {
                continue;
            }

            try
            {
                var (text, bom) = MarkdownFile.Read(saved.Path);
                var tab = new DocumentTab
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = saved.Title,
                    Path = saved.Path,
                    HadBom = bom,
                    Caret = saved.Caret,
                    Scroll = Math.Clamp(saved.Scroll, 0.0, 1.0),
                    DiskStamp = File.GetLastWriteTimeUtc(saved.Path),
                };

                tab.Text = tab.SavedText = text;
                TabsInternal.Add(tab);
            }
            catch
            {
                // 单个文件读不出来就跳过，不影响其它标签恢复。
            }
        }

        if (TabsInternal.Count == 0)
        {
            return false;
        }

        Active = TabsInternal[Math.Clamp(state.ActiveIndex, 0, TabsInternal.Count - 1)];
        return true;
    }

    /// <summary>把当前标签与光标写回会话快照。</summary>
    private static void Persist()
    {
        var tabs = new List<SessionTabState>();
        var activeIndex = 0;

        foreach (var tab in TabsInternal)
        {
            if (string.IsNullOrEmpty(tab.Path))
            {
                continue;
            }

            if (ReferenceEquals(tab, Active))
            {
                activeIndex = tabs.Count;
            }

            tabs.Add(new SessionTabState
            {
                Path = tab.Path,
                Title = tab.Title,
                Caret = tab.Caret,
                Scroll = tab.Scroll,
            });
        }

        SessionStore.UpdateTabs(tabs, activeIndex);
    }

    /// <summary>记录光标位置（只改内存，由会话持久化带上）。</summary>
    public static void UpdateCaret(int caret)
    {
        if (Active is not null)
        {
            Active.Caret = Math.Max(0, caret);
        }
    }

    /// <summary>记录编辑区滚动比例（只改内存，由会话持久化带上）。</summary>
    public static void UpdateScroll(double ratio)
    {
        if (Active is null)
        {
            return;
        }

        ratio = Math.Clamp(ratio, 0.0, 1.0);
        if (Math.Abs(Active.Scroll - ratio) < 0.0005)
        {
            return;
        }

        Active.Scroll = ratio;
        Persist();
    }

    /// <summary>窗口回到前台时检测磁盘上的外部修改：发现则暂停自动保存并提示用户选择。</summary>
    public static void CheckExternalChanges()
    {
        var changed = false;
        foreach (var tab in TabsInternal)
        {
            if (string.IsNullOrEmpty(tab.Path) || tab.ExternalChanged)
            {
                continue;
            }

            try
            {
                if (!File.Exists(tab.Path))
                {
                    continue;
                }

                var stamp = File.GetLastWriteTimeUtc(tab.Path);
                if (tab.DiskStamp is { } known && stamp != known)
                {
                    tab.ExternalChanged = true;
                    changed = true;
                }
            }
            catch
            {
                // 探测失败就当没有变化。
            }
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>放弃本地改动，重新从磁盘加载。</summary>
    public static void ReloadTab(DocumentTab tab)
    {
        if (string.IsNullOrEmpty(tab.Path) || !File.Exists(tab.Path))
        {
            return;
        }

        try
        {
            var (text, bom) = MarkdownFile.Read(tab.Path);
            tab.Text = tab.SavedText = text;
            tab.HadBom = bom;
            tab.ExternalChanged = false;
            tab.DiskStamp = File.GetLastWriteTimeUtc(tab.Path);
            tab.UndoStack.Clear();
            tab.RedoStack.Clear();

            if (ReferenceEquals(tab, Active))
            {
                EditorBridge.Load(text);
                PreviewBridge.Update(text);
            }

            Changed?.Invoke();
        }
        catch
        {
            // 读盘失败保持现状。
        }
    }

    /// <summary>保留自己的版本：清除冲突标记，下一次保存直接覆盖磁盘。</summary>
    public static void KeepMine(DocumentTab tab)
    {
        tab.ExternalChanged = false;
        try
        {
            tab.DiskStamp = !string.IsNullOrEmpty(tab.Path) && File.Exists(tab.Path)
                ? File.GetLastWriteTimeUtc(tab.Path)
                : null;
        }
        catch
        {
            tab.DiskStamp = null;
        }

        Changed?.Invoke();
        ScheduleAutoSave();
    }

    /// <summary>编辑控件推入新正文；只在 dirty 状态翻转时通知界面。</summary>
    public static void UpdateActiveText(string text)
    {
        var tab = Active;
        var previous = tab.Text;
        var wasDirty = tab.IsDirty;

        if (!string.Equals(previous, text, StringComparison.Ordinal))
        {
            PushHistory(tab, previous);
            tab.RedoStack.Clear();
        }

        tab.Text = text;

        if (wasDirty != tab.IsDirty)
        {
            Changed?.Invoke();
        }

        ScheduleAutoSave();
    }

    /// <summary>让下一次文本变更单独成为一步撤销（用于 AI 改写与格式包裹）。</summary>
    public static void BeginUndoBoundary() => _forceBoundary = true;

    public static void Undo()
    {
        var tab = Active;
        if (tab.UndoStack.Count == 0)
        {
            return;
        }

        var previous = tab.UndoStack[^1];
        tab.UndoStack.RemoveAt(tab.UndoStack.Count - 1);
        tab.RedoStack.Add(tab.Text);
        ApplyHistory(tab, previous);
    }

    public static void Redo()
    {
        var tab = Active;
        if (tab.RedoStack.Count == 0)
        {
            return;
        }

        var next = tab.RedoStack[^1];
        tab.RedoStack.RemoveAt(tab.RedoStack.Count - 1);
        tab.UndoStack.Add(tab.Text);
        ApplyHistory(tab, next);
    }

    private static void ApplyHistory(DocumentTab tab, string text)
    {
        var wasDirty = tab.IsDirty;
        tab.Text = text;
        tab.LastHistoryPush = DateTime.MinValue;
        _forceBoundary = false;

        EditorBridge.ApplyHistory(text);
        PreviewBridge.Update(text);

        if (wasDirty != tab.IsDirty)
        {
            Changed?.Invoke();
        }

        ScheduleAutoSave();
    }

    private static void PushHistory(DocumentTab tab, string previous)
    {
        var now = DateTime.UtcNow;

        if (!_forceBoundary && (now - tab.LastHistoryPush).TotalMilliseconds < 700)
        {
            return;
        }

        _forceBoundary = false;
        tab.LastHistoryPush = now;

        if (tab.UndoStack.Count > 0 && tab.UndoStack[^1] == previous)
        {
            return;
        }

        tab.UndoStack.Add(previous);
        if (tab.UndoStack.Count > 100)
        {
            tab.UndoStack.RemoveAt(0);
        }
    }

    public static void Activate(string id)
    {
        var tab = TabsInternal.FirstOrDefault(item => item.Id == id);
        if (tab is null || ReferenceEquals(tab, Active))
        {
            return;
        }

        // 切换标签会取消这一刻的自动保存计时，先把离开的标签落盘。
        if (Active.IsDirty)
        {
            _ = SaveTabAsync(Active);
        }

        Active = tab;
        EditorBridge.Load(tab.Text);
        PreviewBridge.Update(tab.Text);
        Changed?.Invoke();
        Persist();
    }

    /// <summary>按标签栏顺序循环切换（delta = +1 下一个，-1 上一个）。</summary>
    public static void CycleTab(int delta)
    {
        if (TabsInternal.Count <= 1)
        {
            return;
        }

        var index = TabsInternal.IndexOf(Active);
        if (index < 0)
        {
            return;
        }

        var next = ((index + delta) % TabsInternal.Count + TabsInternal.Count) % TabsInternal.Count;
        Activate(TabsInternal[next].Id);
    }

    public static void NewTab()
    {
        _untitled++;

        var tab = new DocumentTab
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = $"未命名 {_untitled}",
        };

        TabsInternal.Add(tab);
        Active = tab;

        EditorBridge.Load(string.Empty);
        PreviewBridge.Update(string.Empty);
        Changed?.Invoke();
        Persist();
    }

    public static void CloseTab(string id)
    {
        var index = TabsInternal.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return;
        }

        var wasActive = ReferenceEquals(TabsInternal[index], Active);
        var tab = TabsInternal[index];

        // 关闭前同步写入未落盘内容，避免异步保存排队时关闭标签丢稿。
        if (tab.IsDirty && !tab.ExternalChanged)
        {
            try
            {
                WriteTabNow(tab);
            }
            catch
            {
                // 写盘失败不阻塞关闭流程。
            }
        }

        TabsInternal.RemoveAt(index);

        if (TabsInternal.Count == 0)
        {
            Active = null!;
            NewTab();
            return;
        }

        if (wasActive)
        {
            Active = TabsInternal[Math.Min(index, TabsInternal.Count - 1)];
            EditorBridge.Load(Active.Text);
            PreviewBridge.Update(Active.Text);
        }

        Changed?.Invoke();
        Persist();
    }

    /// <summary>关闭除指定标签外的所有标签。</summary>
    public static void CloseOtherTabs(string keepId)
    {
        if (!TabsInternal.Any(item => item.Id == keepId))
        {
            return;
        }

        Activate(keepId);
        foreach (var other in TabsInternal.Where(item => item.Id != keepId).ToList())
        {
            CloseTab(other.Id);
        }
    }

    /// <summary>关闭指定标签右侧的所有标签。</summary>
    public static void CloseTabsToRight(string id)
    {
        var index = TabsInternal.FindIndex(item => item.Id == id);
        if (index < 0 || index >= TabsInternal.Count - 1)
        {
            return;
        }

        foreach (var other in TabsInternal.Skip(index + 1).ToList())
        {
            CloseTab(other.Id);
        }
    }

    public static async Task OpenAsync()
    {
        var path = await FilePickers.PickOpenAsync();
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        await OpenPathAsync(path);
    }

    public static async Task OpenFolderAsync()
    {
        var path = await FilePickers.PickFolderAsync();
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        SetWorkspace(path);
    }

    /// <summary>把文件夹设为工作区并立即扫描其中的 Markdown 文件；拖入文件夹也走这里。</summary>
    public static void SetWorkspace(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        ApplyWorkspace(path, persist: true);
        Changed?.Invoke();
    }

    /// <summary>重新扫描当前工作区（外部增删文件后使用）。</summary>
    public static void RefreshWorkspace()
    {
        if (string.IsNullOrEmpty(WorkspacePath) || !Directory.Exists(WorkspacePath))
        {
            return;
        }

        WorkspaceEntries = WorkspaceScanner.Scan(WorkspacePath);
        Changed?.Invoke();
    }

    public static void CloseWorkspace()
    {
        if (WorkspacePath is null)
        {
            return;
        }

        WorkspacePath = null;
        WorkspaceEntries = [];
        SessionStore.UpdateWorkspace(null);
        Changed?.Invoke();
    }

    private static void ApplyWorkspace(string path, bool persist)
    {
        try
        {
            WorkspacePath = Path.GetFullPath(path);
        }
        catch
        {
            return;
        }

        WorkspaceEntries = WorkspaceScanner.Scan(WorkspacePath);
        if (persist)
        {
            SessionStore.UpdateWorkspace(WorkspacePath);
        }
    }

    /// <summary>按路径打开文件：已打开则激活，否则读入新标签。拖拽打开也走这里。</summary>
    public static async Task OpenPathAsync(string path)
    {
        var existing = TabsInternal.FirstOrDefault(
            item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            Activate(existing.Id);
            return;
        }

        try
        {
            var (text, bom) = await Task.Run(() => MarkdownFile.Read(path));

            var tab = new DocumentTab
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = Path.GetFileName(path),
                Path = path,
                HadBom = bom,
                DiskStamp = File.GetLastWriteTimeUtc(path),
            };

            tab.Text = tab.SavedText = text;
            TabsInternal.Add(tab);
            Active = tab;
            TrackRecent(path);

            EditorBridge.Load(text);
            PreviewBridge.Update(text);
            Changed?.Invoke();
            Persist();
        }
        catch
        {
            // 读取失败时保持当前文档不变。
        }
    }

    public static Task SaveActiveAsync(bool forceDialog = false) =>
        SaveTabAsync(Active, forceDialog);

    private static async Task SaveTabAsync(DocumentTab tab, bool forceDialog = false)
    {
        // 文件在外部被改过时暂停自动落盘，等待用户决定重新加载还是保留自己的版本。
        if (!forceDialog && tab.ExternalChanged)
        {
            return;
        }

        if (forceDialog)
        {
            var picked = await FilePickers.PickSaveAsync(tab.Title);
            if (string.IsNullOrEmpty(picked))
            {
                return;
            }

            tab.Path = picked;
            tab.Title = Path.GetFileName(picked);
            tab.HadBom = false;
            TrackRecent(picked);
            Changed?.Invoke();
        }

        await SaveGate.WaitAsync();
        var retry = false;

        try
        {
            if (forceDialog || !tab.ExternalChanged)
            {
                if (string.IsNullOrEmpty(tab.Path))
                {
                    var (path, title) = AllocateUntitledFile(tab);
                    tab.Path = path;
                    tab.Title = title;
                    tab.HadBom = false;
                    Changed?.Invoke();
                    Persist();
                }

                var target = tab.Path!;
                var snapshot = tab.Text;
                var bom = tab.HadBom;
                var wrote = false;
                await Task.Run(() =>
                {
                    lock (WriteGate)
                    {
                        // 排队期间正文又有更新时放弃旧快照，稍后由自动保存写入最新内容。
                        if (!string.Equals(tab.Text, snapshot, StringComparison.Ordinal))
                        {
                            return;
                        }

                        MarkdownFile.Write(target, snapshot, bom);
                        wrote = true;
                    }
                });

                if (wrote)
                {
                    tab.SavedText = snapshot;
                    tab.SavedAt = DateTime.Now;
                    try
                    {
                        tab.DiskStamp = File.Exists(target) ? File.GetLastWriteTimeUtc(target) : null;
                    }
                    catch
                    {
                        tab.DiskStamp = null;
                    }

                    tab.ExternalChanged = false;
                    Changed?.Invoke();
                    Persist();
                }

                retry = tab.IsDirty;
            }
        }
        catch
        {
            // 磁盘写入失败时保持 dirty，下一次键入会再次尝试（不自动重试，避免只读文件死循环）。
        }
        finally
        {
            SaveGate.Release();
        }

        if (retry)
        {
            ScheduleAutoSave();
        }
    }

    /// <summary>退出前把未落盘的标签同步写盘并立即刷新会话快照。</summary>
    public static void Flush()
    {
        _autoSaveTimer?.Stop();

        if (!_initialized)
        {
            SessionStore.Flush();
            return;
        }

        foreach (var tab in TabsInternal)
        {
            if (!tab.IsDirty || tab.ExternalChanged)
            {
                continue;
            }

            try
            {
                WriteTabNow(tab);
            }
            catch
            {
                // 退出路径上单个文件写入失败不阻塞其它标签。
            }
        }

        Persist();
        SessionStore.Flush();
    }

    /// <summary>同步写入标签当前正文（关闭标签 / 退出时使用，不与异步保存争抢写锁）。</summary>
    private static void WriteTabNow(DocumentTab tab)
    {
        if (string.IsNullOrEmpty(tab.Path))
        {
            var (path, title) = AllocateUntitledFile(tab);
            tab.Path = path;
            tab.Title = title;
            tab.HadBom = false;
        }

        var target = tab.Path!;
        string snapshot;
        lock (WriteGate)
        {
            snapshot = tab.Text;
            MarkdownFile.Write(target, snapshot, tab.HadBom);
        }

        tab.SavedText = snapshot;
        tab.SavedAt = DateTime.Now;
        try
        {
            tab.DiskStamp = File.Exists(target) ? File.GetLastWriteTimeUtc(target) : null;
        }
        catch
        {
            tab.DiskStamp = null;
        }

        tab.ExternalChanged = false;
    }

    /// <summary>把外部文件记入最近打开历史（最新在前，去重并截断）；本地未命名文件不记录。</summary>
    private static void TrackRecent(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || IsAppDataPath(path))
        {
            return;
        }

        var recent = new List<string> { path };
        foreach (var item in RecentFiles)
        {
            if (recent.Count >= MaxRecentFiles)
            {
                break;
            }

            if (!string.Equals(item, path, StringComparison.OrdinalIgnoreCase))
            {
                recent.Add(item);
            }
        }

        SessionStore.UpdateRecentFiles(recent);
    }

    private static bool IsAppDataPath(string path)
    {
        try
        {
            var root = LocalDataDirectory;
            var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
                ? root
                : root + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从「未命名 N」标题解析编号；不是未命名标题时返回 0。</summary>
    private static int ParseUntitledIndex(string? title)
    {
        const string prefix = "未命名 ";
        if (string.IsNullOrEmpty(title) || !title.StartsWith(prefix, StringComparison.Ordinal))
        {
            return 0;
        }

        return int.TryParse(title.AsSpan(prefix.Length), out var index) && index > 0 ? index : 0;
    }

    /// <summary>为未命名标签分配一个不与磁盘遗留文件或其它标签冲突的本地文件路径。</summary>
    private static (string Path, string Title) AllocateUntitledFile(DocumentTab tab)
    {
        var index = ParseUntitledIndex(tab.Title);
        if (index <= 0)
        {
            index = Math.Max(1, _untitled);
        }

        while (true)
        {
            var title = $"未命名 {index}";
            var path = Path.Combine(LocalDataDirectory, title + ".md");
            var usedByTab = TabsInternal.Any(other =>
                !ReferenceEquals(other, tab) &&
                string.Equals(other.Path, path, StringComparison.OrdinalIgnoreCase));
            if (!usedByTab && !File.Exists(path))
            {
                _untitled = Math.Max(_untitled, index);
                return (path, title);
            }

            index++;
        }
    }

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg",
    };

    /// <summary>翻转第 index 个任务项的勾选状态，支持编辑器未挂载（仅预览）的视图。</summary>
    public static void ToggleTask(int index)
    {
        var tab = Active;
        if (tab is null)
        {
            return;
        }

        var toggle = MarkdownTasks.Toggle(tab.Text, index);
        if (toggle is null)
        {
            return;
        }

        var state = toggle.Value;
        BeginUndoBoundary();
        if (EditorBridge.IsAttached)
        {
            EditorBridge.ReplaceAt(state.StateIndex, state.StateIndex + 1, state.NewState.ToString());
            return;
        }

        var previous = tab.Text;
        PushHistory(tab, previous);
        tab.RedoStack.Clear();
        tab.Text = previous[..state.StateIndex] + state.NewState + previous[(state.StateIndex + 1)..];
        PreviewBridge.Update(tab.Text);
        Changed?.Invoke();
        ScheduleAutoSave();
    }

    /// <summary>在光标处插入片段（$0 表示插入后的光标落点）；编辑器未挂载时直接改正文。</summary>
    public static void InsertSnippet(string snippet)
    {
        if (string.IsNullOrEmpty(snippet))
        {
            return;
        }

        var tab = Active;
        if (tab is null)
        {
            return;
        }

        if (EditorBridge.IsAttached)
        {
            EditorBridge.InsertSnippet(snippet);
            return;
        }

        var marker = snippet.IndexOf("$0", StringComparison.Ordinal);
        var clean = marker >= 0 ? snippet[..marker] + snippet[(marker + 2)..] : snippet;
        var caret = Math.Clamp(tab.Caret, 0, tab.Text.Length);
        BeginUndoBoundary();
        var previous = tab.Text;
        PushHistory(tab, previous);
        tab.RedoStack.Clear();
        tab.Text = previous[..caret] + clean + previous[caret..];
        tab.Caret = caret + (marker >= 0 ? marker : clean.Length);
        PreviewBridge.Update(tab.Text);
        Changed?.Invoke();
        ScheduleAutoSave();
    }

    /// <summary>按扩展名判断是否为可导入的图片文件。</summary>
    public static bool IsImagePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return ImageExtensions.Contains(Path.GetExtension(path));
    }

    /// <summary>通过系统选择器选取图片并导入到文档旁的 assets 目录。</summary>
    public static async Task InsertImageFromPickerAsync()
    {
        var path = await FilePickers.PickImageAsync();
        if (!string.IsNullOrEmpty(path))
        {
            await InsertImageAsync(path);
        }
    }

    /// <summary>把外部图片复制到文档同级的 assets 目录并插入相对路径引用。</summary>
    public static async Task InsertImageAsync(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            return;
        }

        try
        {
            var bytes = await Task.Run(() => File.ReadAllBytes(sourcePath));
            var extension = Path.GetExtension(sourcePath);
            var baseName = Path.GetFileNameWithoutExtension(sourcePath);
            await InsertImageBytesAsync(bytes, baseName, extension);
        }
        catch
        {
            // 源文件读取失败时不插入引用。
        }
    }

    /// <summary>把图片字节写入文档旁的 assets 目录（重名自动编号）并插入 Markdown 图片引用。</summary>
    public static async Task InsertImageBytesAsync(byte[] bytes, string baseName, string extension)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return;
        }

        var tab = Active;
        if (tab is null)
        {
            return;
        }

        try
        {
            var directory = EnsureDocumentDirectory(tab);
            var assetsDirectory = Path.Combine(directory, "assets");
            Directory.CreateDirectory(assetsDirectory);
            var fileName = MakeUniqueAssetName(assetsDirectory, baseName, extension);
            var target = Path.Combine(assetsDirectory, fileName);
            await Task.Run(() => File.WriteAllBytes(target, bytes));

            var alt = CleanAltText(baseName);
            InsertSnippet($"![{alt}](assets/{fileName})");
        }
        catch
        {
            // 图片写入失败时不插入无效链接。
        }
    }

    /// <summary>确保标签已有磁盘路径（未命名文档落到本地应用数据目录），返回所在目录。</summary>
    private static string EnsureDocumentDirectory(DocumentTab tab)
    {
        if (string.IsNullOrEmpty(tab.Path))
        {
            var (path, title) = AllocateUntitledFile(tab);
            tab.Path = path;
            tab.Title = title;
            tab.HadBom = false;
            Persist();
            Changed?.Invoke();
        }

        return Path.GetDirectoryName(tab.Path!) ?? LocalDataDirectory;
    }

    private static string MakeUniqueAssetName(string directory, string baseName, string extension)
    {
        extension = string.IsNullOrWhiteSpace(extension) ? ".png" : extension.ToLowerInvariant();
        if (!extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        var builder = new StringBuilder();
        foreach (var ch in baseName ?? string.Empty)
        {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')
            {
                builder.Append(ch);
            }
            else if (ch == ' ')
            {
                builder.Append('-');
            }
        }

        var name = builder.ToString().Trim('-', '_');
        if (name.Length == 0)
        {
            name = "image";
        }

        if (name.Length > 48)
        {
            name = name[..48];
        }

        var candidate = name + extension;
        var index = 2;
        while (File.Exists(Path.Combine(directory, candidate)))
        {
            candidate = $"{name}-{index}{extension}";
            index++;
        }

        return candidate;
    }

    private static string CleanAltText(string? baseName)
    {
        var builder = new StringBuilder();
        foreach (var ch in baseName ?? string.Empty)
        {
            if (ch is '[' or ']' or '\\' or '\n' or '\r')
            {
                continue;
            }

            builder.Append(ch);
        }

        var text = builder.ToString().Trim();
        return text.Length == 0 ? "image" : text;
    }

    private static void ScheduleAutoSave()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            _ = SaveActiveAsync();
            return;
        }

        if (_autoSaveTimer is null)
        {
            _autoSaveTimer = queue.CreateTimer();
            _autoSaveTimer.IsRepeating = false;
            _autoSaveTimer.Tick += (_, _) => _ = SaveActiveAsync();
        }

        _autoSaveTimer.Interval = TimeSpan.FromMilliseconds(800);
        _autoSaveTimer.Stop();
        _autoSaveTimer.Start();
    }
}
