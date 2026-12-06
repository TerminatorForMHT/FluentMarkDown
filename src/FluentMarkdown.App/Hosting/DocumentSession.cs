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

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        var tab = new DocumentTab
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = "设计规范.md",
        };

        tab.Text = tab.SavedText = DocumentDefaults.Sample;
        TabsInternal.Add(tab);
        Active = tab;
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
    }

    public static async Task OpenAsync()
    {
        var path = await FilePickers.PickOpenAsync();
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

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
            };

            tab.Text = tab.SavedText = text;
            TabsInternal.Add(tab);
            Active = tab;

            EditorBridge.Load(text);
            PreviewBridge.Update(text);
            Changed?.Invoke();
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
            Changed?.Invoke();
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
