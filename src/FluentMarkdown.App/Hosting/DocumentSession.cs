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
    private static readonly List<DocumentTab> TabsInternal = [];
    private static DispatcherQueueTimer? _autoSaveTimer;
    private static int _untitled;
    private static bool _saving;
    private static bool _initialized;
    private static bool _forceBoundary;

    public static event Action? Changed;

    public static IReadOnlyList<DocumentTab> Tabs => TabsInternal;

    public static DocumentTab Active { get; private set; } = null!;

    public static string ActiveText => Active.Text;

    /// <summary>当前工作区根目录；为空表示未打开工作区。</summary>
    public static string? WorkspacePath { get; private set; }

    /// <summary>工作区扫描结果（目录与 Markdown 文件，按树顺序展开）。</summary>
    public static IReadOnlyList<WorkspaceEntry> WorkspaceEntries { get; private set; } = [];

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

        if (RestoreSession())
        {
            return;
        }

        var tab = new DocumentTab
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = "设计规范.md",
        };

        tab.Text = tab.SavedText = DocumentDefaults.Sample;
        TabsInternal.Add(tab);
        Active = tab;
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

        // 关闭前把未落盘的内容写掉，避免丢稿。
        if (TabsInternal[index].IsDirty)
        {
            _ = SaveTabAsync(TabsInternal[index]);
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
        if (_saving)
        {
            ScheduleAutoSave();
            return;
        }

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
            Changed?.Invoke();
        }
        else if (string.IsNullOrEmpty(tab.Path))
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FluentMarkdown");
            tab.Path = Path.Combine(directory, MakeFileName(tab.Title));
        }

        var snapshot = tab.Text;
        _saving = true;

        try
        {
            var target = tab.Path!;
            var bom = tab.HadBom;
            await Task.Run(() => MarkdownFile.Write(target, snapshot, bom));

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
        catch
        {
            // 磁盘写入失败时保持 dirty，下一次键入会再次尝试。
        }
        finally
        {
            _saving = false;
        }

        if (tab.IsDirty)
        {
            ScheduleAutoSave();
        }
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

    private static string MakeFileName(string title)
    {
        var name = string.Join(
            "_",
            title.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));

        if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            name += ".md";
        }

        return name;
    }
}
