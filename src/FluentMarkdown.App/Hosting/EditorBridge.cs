using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.UI.Core;
using VirtualKey = Windows.System.VirtualKey;

namespace FluentMarkdown.App.Hosting;

internal readonly record struct EditorStatus(int Words, int Line, int Column, bool HasSelection);

internal readonly record struct SelectionInfo(
    bool HasSelection,
    double CenterX,
    double Top,
    double EditorWidth,
    double EditorHeight);

/// <summary>光标所在行在编辑器客户区内的纵向位置，用于绘制行左侧强调竖条。</summary>
internal readonly record struct CaretLineInfo(bool Visible, double Top, double Height);

/// <summary>
/// 编辑控件的宿主桥：文本、选区、语法着色、自动保存、状态栏都从这里汇合。
/// Reactor 只负责挂载控件，键入路径完全不经过元素树重渲染。
/// </summary>
internal static class EditorBridge
{
    private static RichEditBox? _box;
    private static Palette? _palette;
    private static bool _loading;
    private static bool _composing;
    private static bool _typewriter;
    private static bool _restoringScroll;
    private static double _pendingScroll = -1;
    private static int _scrollRestoreAttempts;

    private static DispatcherQueueTimer? _styleTimer;
    private static DispatcherQueueTimer? _statusTimer;
    private static DispatcherQueueTimer? _selectionTimer;
    private static DispatcherQueueTimer? _scrollRestoreTimer;
    private static DispatcherQueueTimer? _scrollReleaseTimer;

    public static EditorStatus Status { get; private set; }

    public static SelectionInfo Selection { get; private set; }

    public static CaretLineInfo CaretLine { get; private set; }

    public static event Action? StatusChanged;

    public static event Action? SelectionSettled;

    public static event Action? Escape;

    public static event Action? PaletteRequested;

    public static string CurrentText => DocumentSession.Active.Text;

    public static void Attach(RichEditBox box)
    {
        if (ReferenceEquals(_box, box))
        {
            return;
        }

        Detach();

        _box = box;
        box.TextChanged += OnTextChanged;
        box.SelectionChanged += OnSelectionChanged;
        box.TextCompositionStarted += OnCompositionStarted;
        box.TextCompositionEnded += OnCompositionEnded;
        box.Unloaded += OnUnloaded;
        box.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown), true);
        box.DisabledFormattingAccelerators =
            DisabledFormattingAccelerators.Bold |
            DisabledFormattingAccelerators.Italic |
            DisabledFormattingAccelerators.Underline;

        DocumentSession.Initialize();
        Load(DocumentSession.Active.Text);
    }

    private static void Detach()
    {
        if (_box is null)
        {
            return;
        }

        _box.TextChanged -= OnTextChanged;
        _box.SelectionChanged -= OnSelectionChanged;
        _box.TextCompositionStarted -= OnCompositionStarted;
        _box.TextCompositionEnded -= OnCompositionEnded;
        _box.Unloaded -= OnUnloaded;
        _box.RemoveHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown));

        _box = null;
        _composing = false;
        _scrollHooked = null;
        _restoringScroll = false;
        _pendingScroll = -1;
        _scrollRestoreAttempts = 0;

        StopTimer(ref _styleTimer);
        StopTimer(ref _selectionTimer);
        StopTimer(ref _scrollRestoreTimer);
        StopTimer(ref _scrollReleaseTimer);
    }

    /// <summary>把一篇文档灌入编辑控件。此路径不标记 dirty；不传光标时恢复到该标签上次的位置。</summary>
    public static void Load(string text, int caret = -1)
    {
        if (_box is null)
        {
            return;
        }

        var target = caret >= 0 ? caret : DocumentSession.Active?.Caret ?? 0;
        target = Math.Clamp(target, 0, text.Length);
        var scroll = Math.Clamp(DocumentSession.Active?.Scroll ?? 0, 0.0, 1.0);

        // 换文本之前就进入恢复状态：SetText 引发的 ViewChanged 不回写滚动比例、也不驱动打字机居中。
        _restoringScroll = true;
        _pendingScroll = scroll;
        _scrollRestoreAttempts = 0;

        _loading = true;
        try
        {
            var document = _box.Document;
            document.SetText(TextSetOptions.None, ToTom(text));
            document.Selection.SetRange(target, target);
        }
        finally
        {
            _loading = false;
        }

        if (_palette is not null)
        {
            MarkupStyler.Apply(_box, _palette);
        }

        PreviewBridge.Update(text);
        PreviewBridge.RestoreScroll(scroll);
        PublishStatus();

        TryApplyPendingScroll();
    }

    public static void SetPalette(Palette palette)
    {
        if (ReferenceEquals(_palette, palette))
        {
            return;
        }

        _palette = palette;
        if (_box is not null)
        {
            ScheduleStyle();
        }
    }

    public static void Focus() => _box?.Focus(FocusState.Programmatic);

    /// <summary>打字机模式：光标所在行保持视口 45% 高度（专注模式自动开启）。</summary>
    public static void SetTypewriter(bool enabled)
    {
        if (_typewriter == enabled)
        {
            return;
        }

        _typewriter = enabled;
        if (enabled)
        {
            CenterCaret();
        }
    }

    /// <summary>会话恢复：把编辑区滚到标签上次离开时的纵向比例（等待滚动范围就绪后重试）。</summary>
    private static void TryApplyPendingScroll()
    {
        if (!_restoringScroll || _box is null)
        {
            return;
        }

        var viewer = _scrollHooked ?? FindScrollViewer(_box);
        if (viewer is null)
        {
            RetryScrollRestore();
            return;
        }

        _scrollHooked = viewer;
        var target = Math.Clamp(_pendingScroll, 0.0, 1.0);
        var scrollable = viewer.ScrollableHeight;
        if (scrollable <= 0 && target > 0.001)
        {
            // 文本灌入后滚动范围要等一轮排版才就绪。
            RetryScrollRestore();
            return;
        }

        _pendingScroll = -1;
        if (target > 0.001 || viewer.VerticalOffset > 0.5)
        {
            try
            {
                viewer.ChangeView(null, target * scrollable, null, disableAnimation: true);
            }
            catch
            {
                // 滚动失败保持现状。
            }
        }

        // 留一小段抑制窗口，等 ChangeView 引发的 ViewChanged 走完再恢复滚动同步。
        Schedule(ref _scrollReleaseTimer, 180, () =>
        {
            _restoringScroll = false;
            if (_typewriter)
            {
                CenterCaret();
            }
        });
    }

    private static void RetryScrollRestore()
    {
        if (++_scrollRestoreAttempts > 30)
        {
            _pendingScroll = -1;
            _restoringScroll = false;
            if (_typewriter)
            {
                CenterCaret();
            }

            return;
        }

        Schedule(ref _scrollRestoreTimer, 50, TryApplyPendingScroll);
    }

    private static void CenterCaret()
    {
        if (!_typewriter || _box is null || _loading || _restoringScroll)
        {
            return;
        }

        var viewer = _scrollHooked;
        if (viewer is null || viewer.ScrollableHeight <= 0 || viewer.ViewportHeight <= 0)
        {
            return;
        }

        double caretY;
        try
        {
            var text = DocumentSession.Active.Text;
            var position = Math.Clamp(_box.Document.Selection.StartPosition, 0, text.Length);
            var start = text.Length == 0 ? 0 : Math.Min(position, text.Length - 1);
            var end = Math.Min(start + 1, text.Length);
            var range = _box.Document.GetRange(start, end);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            caretY = rect.Y;
        }
        catch
        {
            return;
        }

        var viewport = _box.ActualHeight > 0 ? _box.ActualHeight : viewer.ViewportHeight;
        var delta = caretY - (viewport * 0.45);
        if (Math.Abs(delta) < 1.5)
        {
            return;
        }

        var target = Math.Clamp(viewer.VerticalOffset + delta, 0, viewer.ScrollableHeight);
        if (Math.Abs(target - viewer.VerticalOffset) < 0.5)
        {
            return;
        }

        try
        {
            viewer.ChangeView(null, target, null, disableAnimation: true);
        }
        catch
        {
            // 滚动失败不影响输入。
        }
    }

    /// <summary>把编辑器的纵向滚动比例同步给预览（滚动条在模板加载后异步挂接）。</summary>
    public static void HookScrollSync(RichEditBox box)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            return;
        }

        void TryHook()
        {
            if (!ReferenceEquals(box, _box))
            {
                return;
            }

            var viewer = FindScrollViewer(box);
            if (viewer is null || ReferenceEquals(viewer, _scrollHooked))
            {
                return;
            }

            _scrollHooked = viewer;
            viewer.ViewChanged += (_, _) =>
            {
                // 滚动时光标行相对视口移动，但不会触发 SelectionChanged，需要手动刷新竖条位置。
                RefreshCaretLine();

                if (_restoringScroll)
                {
                    return;
                }

                var scrollable = viewer.ScrollableHeight;
                if (scrollable > 0)
                {
                    var ratio = viewer.VerticalOffset / scrollable;
                    DocumentSession.UpdateScroll(ratio);
                    PreviewBridge.SyncScroll(ratio);
                }
            };

            if (_restoringScroll)
            {
                TryApplyPendingScroll();
            }
        }

        box.Loaded += (_, _) => queue.TryEnqueue(TryHook);
        queue.TryEnqueue(TryHook);
    }

    private static ScrollViewer? _scrollHooked;

    private static ScrollViewer? FindScrollViewer(Microsoft.UI.Xaml.DependencyObject root)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
            {
                return viewer;
            }

            if (FindScrollViewer(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    public static void NotifyEscape() => Escape?.Invoke();

    /// <summary>撤销/重做时直接换掉整篇文本，不再产生新的历史记录。</summary>
    public static void ApplyHistory(string text)
    {
        if (_box is null)
        {
            return;
        }

        var document = _box.Document;
        var caret = Math.Clamp(document.Selection.StartPosition, 0, text.Length);

        _loading = true;
        try
        {
            document.SetText(TextSetOptions.None, ToTom(text));
            document.Selection.SetRange(caret, caret);
        }
        finally
        {
            _loading = false;
        }

        if (_palette is not null)
        {
            MarkupStyler.Apply(_box, _palette);
        }

        PublishStatus();
        if (_typewriter)
        {
            CenterCaret();
        }
    }

    /// <summary>取当前选区（归一化后）在文档中的位置；无选区时返回光标位。</summary>
    public static (int Start, int End, string Text) GetSelection()
    {
        var text = CurrentText;
        if (_box is null)
        {
            return (0, 0, string.Empty);
        }

        var document = _box.Document;
        var start = Math.Clamp(document.Selection.StartPosition, 0, text.Length);
        var end = Math.Clamp(document.Selection.EndPosition, 0, text.Length);
        if (start > end)
        {
            (start, end) = (end, start);
        }

        return (start, end, text[start..end]);
    }

    /// <summary>用一段文本替换文档中的区间，作为单步撤销记录。</summary>
    public static void ReplaceRange(int start, int end, string replacement)
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);

        var document = _box.Document;
        StartUndoBoundary();

        var range = document.GetRange(start, end);
        range.SetText(TextSetOptions.None, ToTom(replacement));

        var caret = start + replacement.Length;
        document.Selection.SetRange(caret, caret);
        _box.Focus(FocusState.Programmatic);
    }

    public static void ToggleWrap(string prefix, string suffix)
    {
        if (_composing)
        {
            return;
        }

        var (start, end, selected) = GetSelection();
        if (start == end)
        {
            ReplaceRange(start, end, prefix + suffix);
            Select(start + prefix.Length, start + prefix.Length);
            return;
        }

        var wrapped = selected.Length >= prefix.Length + suffix.Length &&
                      selected.StartsWith(prefix, StringComparison.Ordinal) &&
                      selected.EndsWith(suffix, StringComparison.Ordinal);

        if (wrapped)
        {
            var inner = selected[prefix.Length..^suffix.Length];
            ReplaceRange(start, end, inner);
            Select(start, start + inner.Length);
            return;
        }

        ReplaceRange(start, end, prefix + selected + suffix);
        Select(start + prefix.Length, start + prefix.Length + selected.Length);
    }

    public static void ToggleQuote()
    {
        if (_composing)
        {
            return;
        }

        var (start, end, _) = GetSelection();
        var text = CurrentText;

        var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var lineEnd = text.IndexOf('\n', end);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        var block = text[lineStart..lineEnd];
        var lines = block.Split('\n');
        var allQuoted = lines.All(line => line.StartsWith("> ", StringComparison.Ordinal));

        var replacement = string.Join(
            "\n",
            lines.Select(line => allQuoted
                ? line.StartsWith("> ", StringComparison.Ordinal) ? line[2..] : line
                : "> " + line));

        ReplaceRange(lineStart, lineEnd, replacement);
        Select(lineStart, lineStart + replacement.Length);
    }

    public static void InsertLink()
    {
        if (_composing)
        {
            return;
        }

        var (start, end, selected) = GetSelection();
        var label = string.IsNullOrWhiteSpace(selected) ? "链接文字" : selected;
        var replacement = $"[{label}](url)";

        ReplaceRange(start, end, replacement);

        var urlStart = start + replacement.Length - 4;
        Select(urlStart, urlStart + 3);
    }

    public static void GoToLine(int lineIndex)
    {
        if (_box is null)
        {
            return;
        }

        var text = CurrentText;
        var offset = 0;
        for (var line = 0; line < lineIndex; line++)
        {
            var next = text.IndexOf('\n', offset);
            if (next < 0)
            {
                break;
            }

            offset = next + 1;
        }

        _box.Document.Selection.SetRange(offset, offset);
        _box.Focus(FocusState.Programmatic);

        if (_typewriter)
        {
            CenterCaret();
        }
        else
        {
            // 等选区与焦点落定后的布局再启动滚动动画，避免被控件自身的“光标入视口”打断。
            var queue = DispatcherQueue.GetForCurrentThread();
            if (queue is not null)
            {
                queue.TryEnqueue(() => ScrollToLine(offset));
            }
            else
            {
                ScrollToLine(offset);
            }
        }

        ScheduleSelection();
        ScheduleStatus();
    }

    /// <summary>大纲跳转：用滚动动画把目标行带到视口上部约三分之一处（约 250ms 缓动）。</summary>
    private static void ScrollToLine(int position)
    {
        var viewer = _scrollHooked;
        if (_box is null || viewer is null || viewer.ScrollableHeight <= 0)
        {
            return;
        }

        try
        {
            var text = CurrentText;
            var start = Math.Clamp(position, 0, Math.Max(0, text.Length - 1));
            var end = Math.Min(start + 1, text.Length);
            var range = _box.Document.GetRange(start, end);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            var viewport = viewer.ViewportHeight > 0 ? viewer.ViewportHeight : _box.ActualHeight;
            if (viewport <= 0)
            {
                return;
            }

            var target = Math.Clamp(viewer.VerticalOffset + rect.Y - (viewport * 0.32), 0, viewer.ScrollableHeight);
            if (Math.Abs(target - viewer.VerticalOffset) < 1)
            {
                return;
            }

            viewer.ChangeView(null, target, null, disableAnimation: false);
        }
        catch
        {
            // 滚动失败时 RichEditBox 自身会把光标带入视口。
        }
    }

    public static void SelectAll()
    {
        if (_box is null)
        {
            return;
        }

        var length = CurrentText.Length;
        _box.Document.Selection.SetRange(0, length);
        _box.Focus(FocusState.Programmatic);
    }

    private static void Select(int start, int end)
    {
        if (_box is null)
        {
            return;
        }

        _box.Document.Selection.SetRange(start, end);
        _box.Focus(FocusState.Programmatic);
    }

    private static void OnTextChanged(object sender, RoutedEventArgs args)
    {
        if (_loading || sender is not RichEditBox box)
        {
            return;
        }

        var text = Normalize(GetRawText(box));

        // 字符格式变化同样会触发 TextChanged；文本没变就不再走更新链路，避免着色自激。
        if (string.Equals(text, DocumentSession.Active.Text, StringComparison.Ordinal))
        {
            return;
        }

        DocumentSession.UpdateActiveText(text);
        PreviewBridge.Update(text);
        ScheduleStyle();
        ScheduleStatus();
        if (_typewriter)
        {
            CenterCaret();
        }
    }

    private static void OnSelectionChanged(object sender, RoutedEventArgs args)
    {
        if (!_loading && _box is not null)
        {
            DocumentSession.UpdateCaret(_box.Document.Selection.StartPosition);
        }

        ScheduleSelection();
        ScheduleStatus();
        if (!_loading && _typewriter)
        {
            CenterCaret();
        }
    }

    private static void StartUndoBoundary() => DocumentSession.BeginUndoBoundary();

    private static void OnPreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        // 输入法组合期间不拦截任何按键，交给输入法处理。
        if (_composing)
        {
            return;
        }

        var control = IsDown(VirtualKey.Control);
        var shift = IsDown(VirtualKey.Shift);

        if (control)
        {
            switch (args.Key)
            {
                case VirtualKey.Z when shift:
                case VirtualKey.Y:
                    DocumentSession.Redo();
                    args.Handled = true;
                    return;
                case VirtualKey.Z:
                    DocumentSession.Undo();
                    args.Handled = true;
                    return;
                case VirtualKey.S:
                    _ = DocumentSession.SaveActiveAsync(forceDialog: shift);
                    args.Handled = true;
                    return;
                case VirtualKey.N:
                    DocumentSession.NewTab();
                    args.Handled = true;
                    return;
                case VirtualKey.O:
                    _ = DocumentSession.OpenAsync();
                    args.Handled = true;
                    return;
                case VirtualKey.K:
                    PaletteRequested?.Invoke();
                    args.Handled = true;
                    return;
                case VirtualKey.B:
                    ToggleWrap("**", "**");
                    args.Handled = true;
                    return;
                case VirtualKey.I:
                    ToggleWrap("_", "_");
                    args.Handled = true;
                    return;
            }
        }

        if (args.Key == VirtualKey.Escape)
        {
            Escape?.Invoke();
        }
    }

    private static bool IsDown(VirtualKey key) =>
        (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private static void OnCompositionStarted(RichEditBox sender, TextCompositionStartedEventArgs args) => _composing = true;

    private static void OnCompositionEnded(RichEditBox sender, TextCompositionEndedEventArgs args)
    {
        _composing = false;
        ScheduleStyle();
    }

    private static void OnUnloaded(object sender, RoutedEventArgs args)
    {
        if (ReferenceEquals(sender, _box))
        {
            Detach();
        }
    }

    private static string GetRawText(RichEditBox box)
    {
        box.Document.GetText(TextGetOptions.None, out var text);
        return text;
    }

    /// <summary>RichEdit 用 \r 分段，且末尾总带一个段落符；这里统一成 \n 并去掉尾部。</summary>
    internal static string Normalize(string raw)
    {
        if (raw.EndsWith('\r'))
        {
            raw = raw[..^1];
        }

        return raw.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string ToTom(string text) =>
        (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r");

    private static void ScheduleStyle()
    {
        if (_composing)
        {
            return;
        }

        Schedule(ref _styleTimer, 120, () =>
        {
            if (_box is not null && _palette is not null && !_composing)
            {
                MarkupStyler.Apply(_box, _palette);
            }
        });
    }

    private static void ScheduleStatus() => Schedule(ref _statusTimer, 300, PublishStatus);

    private static void ScheduleSelection() =>
        Schedule(ref _selectionTimer, 150, () =>
        {
            Selection = ComputeSelection();
            CaretLine = ComputeCaretLine();
            SelectionSettled?.Invoke();

            if (_typewriter)
            {
                CenterCaret();
            }

            // 光标移到其它行时重新着色，让“当前行淡底”跟随光标（离开即消失）。
            if (_box is not null && _palette is not null)
            {
                var text = DocumentSession.Active.Text;
                if (text.Length > 0 && text.Length <= 120_000)
                {
                    var line = MarkupStyler.LineOf(text, _box.Document.Selection.StartPosition);
                    if (line != MarkupStyler.LastCursorLine)
                    {
                        ScheduleStyle();
                    }
                }
            }
        });

    private static void RefreshCaretLine()
    {
        if (_box is null)
        {
            return;
        }

        var next = ComputeCaretLine();
        if (next != CaretLine)
        {
            CaretLine = next;
            SelectionSettled?.Invoke();
        }
    }

    private static void PublishStatus()
    {
        var (line, column) = Caret();
        var words = TextStats.CountWords(DocumentSession.Active.Text);
        var hasSelection = _box is not null && _box.Document.Selection.Length > 0;

        Status = new EditorStatus(words, line, column, hasSelection);
        StatusChanged?.Invoke();
    }

    private static (int Line, int Column) Caret()
    {
        if (_box is null)
        {
            return (1, 1);
        }

        var text = DocumentSession.Active.Text;
        var position = Math.Clamp(_box.Document.Selection.StartPosition, 0, text.Length);

        var line = 1;
        var lastBreak = -1;
        for (var i = 0; i < position; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lastBreak = i;
            }
        }

        return (line, position - lastBreak);
    }

    private static CaretLineInfo ComputeCaretLine()
    {
        if (_box is null)
        {
            return default;
        }

        var text = DocumentSession.Active.Text;
        var position = Math.Clamp(_box.Document.Selection.StartPosition, 0, text.Length);
        var start = text.Length == 0 ? 0 : Math.Min(position, text.Length - 1);
        var end = Math.Min(start + 1, text.Length);

        try
        {
            var range = _box.Document.GetRange(start, end);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            var height = rect.Height > 0 ? rect.Height : Metrics.EditorLineHeight;
            var visible = _box.ActualHeight > 0 && rect.Y + height > 0 && rect.Y < _box.ActualHeight;
            return new CaretLineInfo(visible, rect.Y, height);
        }
        catch
        {
            return default;
        }
    }

    private static SelectionInfo ComputeSelection()
    {
        if (_box is null)
        {
            return default;
        }

        var document = _box.Document;
        if (document.Selection.Length <= 0)
        {
            return new SelectionInfo(false, 0, 0, _box.ActualWidth, _box.ActualHeight);
        }

        try
        {
            var range = document.GetRange(document.Selection.StartPosition, document.Selection.StartPosition + 1);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            return new SelectionInfo(
                true,
                rect.X + (rect.Width / 2),
                rect.Y,
                _box.ActualWidth,
                _box.ActualHeight);
        }
        catch
        {
            return new SelectionInfo(true, _box.ActualWidth / 2, 56, _box.ActualWidth, _box.ActualHeight);
        }
    }

    private static void Schedule(ref DispatcherQueueTimer? timer, int milliseconds, Action action)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            action();
            return;
        }

        if (timer is null)
        {
            timer = queue.CreateTimer();
            timer.IsRepeating = false;
            timer.Tick += (_, _) => action();
        }

        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.Stop();
        timer.Start();
    }

    private static void StopTimer(ref DispatcherQueueTimer? timer)
    {
        timer?.Stop();
        timer = null;
    }
}
