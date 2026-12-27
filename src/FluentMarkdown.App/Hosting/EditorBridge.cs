using System.Text;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI.Core;
using VirtualKey = Windows.System.VirtualKey;

namespace FluentMarkdown.App.Hosting;

internal readonly record struct EditorStatus(int Words, int Line, int Column, bool HasSelection, int SelectedCharacters);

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
    /// <summary>打字机模式光标居中动画时长：单行位移短促，多行跳转也足够柔和。</summary>
    private const int CaretCenterAnimationMilliseconds = 160;

    /// <summary>大纲 / 搜索跳转滚动动画时长，与设计规范中的 250ms 缓动一致。</summary>
    private const int GoToLineAnimationMilliseconds = 250;

    /// <summary>滚轮每档滚动 3 行，与系统文本控件一致；阶梯输入再由临界阻尼弹簧抹平。</summary>
    private const double WheelLinesPerNotch = 3;

    /// <summary>滚轮平滑的临界阻尼角频率（每毫秒）：约 0.025 时单档约 200ms 到位，起步与收尾都柔和。</summary>
    private const double WheelScrollOmega = 0.025;

    private static RichEditBox? _box;

    // 文档与选区的包装对象各缓存一份长期持有：每次访问 box.Document / Document.Selection 都会经过一次 COM 引用
    // 计数，包装对象被 GC 回收时引用在终结器线程上释放，而终结器线程与界面线程同时碰文本引擎正是着色闪退的根源
    //（见 TomObjects）。
    private static RichEditTextDocument? _document;
    private static ITextSelection? _selection;
    private static Palette? _palette;
    private static bool _loading;
    private static bool _composing;
    private static bool _typewriter;
    private static bool _restoringScroll;
    private static double _pendingScroll = -1;
    private static int _scrollRestoreAttempts;
    private static bool _scrollAnimActive;
    private static double _scrollAnimFrom;
    private static double _scrollAnimTo;
    private static double _scrollAnimCurrent;
    private static DateTime _scrollAnimStart;
    private static int _scrollAnimDuration;
    private static bool _scrollAnimWheel;
    private static double _scrollAnimVelocity;
    private static DateTime _scrollAnimLastTick;

    private static DispatcherQueueTimer? _styleTimer;
    private static DispatcherQueueTimer? _statusTimer;
    private static DispatcherQueueTimer? _selectionTimer;
    private static DispatcherQueueTimer? _scrollRestoreTimer;
    private static DispatcherQueueTimer? _scrollReleaseTimer;
    private static DispatcherQueueTimer? _scrollAnimTimer;

    public static EditorStatus Status { get; private set; }

    public static SelectionInfo Selection { get; private set; }

    public static CaretLineInfo CaretLine { get; private set; }

    public static event Action? StatusChanged;

    public static event Action? SelectionSettled;

    /// <summary>光标行位置变化（选区落定或滚动跟随），由强调竖条直接消费，不经过 Reactor 状态。</summary>
    public static event Action<CaretLineInfo>? CaretLineChanged;

    public static event Action? Escape;

    public static event Action? PaletteRequested;

    public static event Action? QuickOpenRequested;

    public static event Action? WorkspaceSearchRequested;

    /// <summary>参数为 true 时打开替换模式（Ctrl+H），否则为查找模式（Ctrl+F）。</summary>
    public static event Action<bool>? FindRequested;

    public static bool IsAttached => _box is not null;

    /// <summary>挂接期间长期持有的文档包装；编辑区未挂载时为 null。</summary>
    internal static RichEditTextDocument Document => _document!;

    /// <summary>挂接期间长期持有的选区包装；编辑区未挂载时为 null。</summary>
    internal static ITextSelection SelectionRange => _selection!;

    public static string CurrentText => DocumentSession.Active.Text;

    /// <summary>当前选区的文本；没有选区或编辑区未挂载时返回空串（复制为 HTML / 纯文本时优先使用）。</summary>
    public static string SelectedText
    {
        get
        {
            if (_box is null)
            {
                return string.Empty;
            }

            try
            {
                var selection = SelectionRange;
                if (selection.Length <= 0)
                {
                    return string.Empty;
                }

                var range = Document.GetRange(selection.StartPosition, selection.StartPosition + selection.Length);
                TomObjects.Keep(range);
                range.GetText(TextGetOptions.None, out var raw);
                TomObjects.FlushLater();
                return Normalize(raw);
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    public static void Attach(RichEditBox box)
    {
        if (ReferenceEquals(_box, box))
        {
            return;
        }

        Detach();

        _box = box;
        _document = box.Document;
        _selection = _document.Selection;
        box.TextChanged += OnTextChanged;
        box.SelectionChanged += OnSelectionChanged;
        box.TextCompositionStarted += OnCompositionStarted;
        box.TextCompositionEnded += OnCompositionEnded;
        box.Unloaded += OnUnloaded;
        box.Paste += OnPaste;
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
        _box.Paste -= OnPaste;
        _box.RemoveHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown));

        _box = null;

        // 文档 / 选区包装不再使用：交给 TomObjects 等界面线程空闲时统一释放，避免在下一次着色途中落到终结器线程。
        if (_document is not null)
        {
            TomObjects.Keep(_document);
        }

        if (_selection is not null)
        {
            TomObjects.Keep(_selection);
        }

        _document = null;
        _selection = null;
        TomObjects.FlushLater();
        _composing = false;
        _scrollHooked = null;
        _wheelHooked = null;
        _restoringScroll = false;
        _pendingScroll = -1;
        _scrollRestoreAttempts = 0;
        _scrollAnimActive = false;
        _scrollAnimWheel = false;
        _scrollAnimVelocity = 0;
        _scrollAnimCurrent = 0;

        StopTimer(ref _styleTimer);
        StopTimer(ref _selectionTimer);
        StopTimer(ref _scrollRestoreTimer);
        StopTimer(ref _scrollReleaseTimer);
        StopTimer(ref _scrollAnimTimer);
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
        StopScrollAnimation();
        _restoringScroll = true;
        _pendingScroll = scroll;
        _scrollRestoreAttempts = 0;

        _loading = true;
        try
        {
            var document = Document;
            document.SetText(TextSetOptions.None, ToTom(text));
            SelectionRange.SetRange(target, target);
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
            StopScrollAnimation();
            ChangeViewSilently(viewer, target * scrollable);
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
            var position = Math.Clamp(SelectionRange.StartPosition, 0, text.Length);
            var start = text.Length == 0 ? 0 : Math.Min(position, text.Length - 1);
            var end = Math.Min(start + 1, text.Length);
            var range = Document.GetRange(start, end);
            TomObjects.Keep(range);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            TomObjects.FlushLater();
            caretY = TomToBox(rect.X, rect.Y).Y;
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

        // 平滑追随光标：每次移动都以当前偏移为起点缓动到新目标，连续输入时自然衔接。
        AnimateScrollTo(target, CaretCenterAnimationMilliseconds);
    }

    /// <summary>把编辑器的纵向滚动比例同步给预览（滚动条在模板加载后异步挂接）。</summary>
    public static void HookScrollSync(RichEditBox box)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            return;
        }

        var wheelHookAttempts = 0;

        void TryHook()
        {
            if (!ReferenceEquals(box, _box))
            {
                return;
            }

            var viewer = FindScrollViewer(box);
            if (viewer is null)
            {
                return;
            }

            if (!ReferenceEquals(viewer, _scrollHooked))
            {
                _scrollHooked = viewer;
                // 拖动滚动条时中止进行中的平滑滚动；点按正文交由选区变化后的 CenterCaret 重新接续。
                viewer.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnViewerPointerPressed), true);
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

            // 在内部 ScrollContentPresenter 上拦下滚轮：再往外就是 ScrollViewer 的原生按档跳转。
            var presenter = FindScrollContentPresenter(viewer);
            if (presenter is null)
            {
                if (wheelHookAttempts++ < 30)
                {
                    // 模板子级要等一轮布局才生成。
                    queue.TryEnqueue(TryHook);
                }
            }
            else if (!ReferenceEquals(presenter, _wheelHooked))
            {
                _wheelHooked = presenter;
                presenter.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnEditorPointerWheel), true);
            }
        }

        box.Loaded += (_, _) => queue.TryEnqueue(TryHook);
        queue.TryEnqueue(TryHook);
    }

    private static ScrollViewer? _scrollHooked;

    private static ScrollContentPresenter? _wheelHooked;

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

    private static ScrollContentPresenter? FindScrollContentPresenter(Microsoft.UI.Xaml.DependencyObject root)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ScrollContentPresenter presenter)
            {
                return presenter;
            }

            if (FindScrollContentPresenter(child) is { } nested)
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

        var document = Document;
        var caret = Math.Clamp(SelectionRange.StartPosition, 0, text.Length);

        _loading = true;
        try
        {
            document.SetText(TextSetOptions.None, ToTom(text));
            SelectionRange.SetRange(caret, caret);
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

        var start = Math.Clamp(SelectionRange.StartPosition, 0, text.Length);
        var end = Math.Clamp(SelectionRange.EndPosition, 0, text.Length);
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

        var document = Document;
        StartUndoBoundary();

        var range = document.GetRange(start, end);
        TomObjects.Keep(range);
        range.SetText(TextSetOptions.None, ToTom(replacement));
        TomObjects.FlushLater();

        var caret = start + replacement.Length;
        SelectionRange.SetRange(caret, caret);
        _box.Focus(FocusState.Programmatic);
    }

    /// <summary>不抢焦点的区间替换：保持（平移）原有选区，用于预览端勾选任务等后台修改。</summary>
    public static void ReplaceAt(int start, int end, string replacement)
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);

        var document = Document;
        var selectionStart = Math.Clamp(SelectionRange.StartPosition, 0, text.Length);
        var selectionEnd = Math.Clamp(SelectionRange.EndPosition, 0, text.Length);
        var range = document.GetRange(start, end);
        TomObjects.Keep(range);
        range.SetText(TextSetOptions.None, ToTom(replacement));
        TomObjects.FlushLater();

        var delta = replacement.Length - (end - start);
        var newLength = Math.Max(0, text.Length + delta);
        int Shift(int position) => position <= start
            ? position
            : position >= end
                ? position + delta
                : start + Math.Min(position - start, replacement.Length);
        SelectionRange.SetRange(
            Math.Clamp(Shift(selectionStart), 0, newLength),
            Math.Clamp(Shift(selectionEnd), 0, newLength));
    }

    /// <summary>
    /// 把一组匹配替换为同一段文本，作为单步撤销；不抢焦点。
    /// 少量匹配逐个改写，大量匹配整篇重写一次，避免反复触发文本变更链路。
    /// </summary>
    public static int ApplyReplacements(IReadOnlyList<TextSearch.TextMatch> matches, string replacement)
    {
        if (_box is null || _composing || matches.Count == 0)
        {
            return 0;
        }

        replacement ??= string.Empty;
        var text = CurrentText;
        var document = Document;
        var selectionStart = Math.Clamp(SelectionRange.StartPosition, 0, text.Length);
        var selectionEnd = Math.Clamp(SelectionRange.EndPosition, 0, text.Length);

        var ascending = new List<TextSearch.TextMatch>(matches.Count);
        foreach (var match in matches)
        {
            if (match.Start >= 0 && match.End <= text.Length)
            {
                ascending.Add(match);
            }
        }

        if (ascending.Count == 0)
        {
            return 0;
        }

        ascending.Sort((a, b) => a.Start.CompareTo(b.Start));
        var applied = 0;

        _loading = true;
        try
        {
            if (ascending.Count > 100)
            {
                var builder = new StringBuilder(text.Length);
                var cursor = 0;
                foreach (var match in ascending)
                {
                    if (match.Start < cursor)
                    {
                        continue;
                    }

                    builder.Append(text, cursor, match.Start - cursor);
                    builder.Append(replacement);
                    cursor = match.End;
                    applied++;
                }

                builder.Append(text, cursor, text.Length - cursor);
                document.SetText(TextSetOptions.None, ToTom(builder.ToString()));
            }
            else
            {
                for (var i = ascending.Count - 1; i >= 0; i--)
                {
                    var match = ascending[i];
                    var range = document.GetRange(match.Start, match.End);
                    TomObjects.Keep(range);
                    range.SetText(TextSetOptions.None, ToTom(replacement));
                    applied++;
                }
            }
        }
        finally
        {
            _loading = false;
        }

        TomObjects.FlushLater();

        var updated = Normalize(GetRawText());
        var newLength = updated.Length;
        int Map(int position)
        {
            var shift = 0;
            foreach (var match in ascending)
            {
                if (match.End <= position)
                {
                    shift += replacement.Length - match.Length;
                }
                else if (match.Start < position)
                {
                    return match.Start + shift;
                }
                else
                {
                    break;
                }
            }

            return position + shift;
        }

        SelectionRange.SetRange(
            Math.Clamp(Map(selectionStart), 0, newLength),
            Math.Clamp(Map(selectionEnd), 0, newLength));

        if (!string.Equals(updated, text, StringComparison.Ordinal))
        {
            DocumentSession.BeginUndoBoundary();
            DocumentSession.UpdateActiveText(updated);
            PreviewBridge.Update(updated);
            ScheduleStyle();
            ScheduleStatus();
        }

        return applied;
    }

    /// <summary>不抢焦点地选中区间（查找定位使用）；focus 为 false 时只滚动到目标附近。</summary>
    public static void SelectRange(int start, int end, bool focus = true)
    {
        if (_box is null)
        {
            return;
        }

        var length = CurrentText.Length;
        start = Math.Clamp(start, 0, length);
        end = Math.Clamp(end, start, length);
        SelectionRange.SetRange(start, end);

        if (focus)
        {
            _box.Focus(FocusState.Programmatic);
            return;
        }

        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is not null)
        {
            queue.TryEnqueue(() => ScrollToLine(start));
        }
        else
        {
            ScrollToLine(start);
        }

        ScheduleSelection();
        ScheduleStatus();
    }

    /// <summary>插入预设片段；片段中的 $0 表示插入后光标落点。</summary>
    public static void InsertSnippet(string snippet)
    {
        if (_box is null || _composing || string.IsNullOrEmpty(snippet))
        {
            return;
        }

        var text = CurrentText;
        var (start, end, _) = GetSelection();
        var isBlock = snippet.StartsWith("```", StringComparison.Ordinal) ||
                      snippet.StartsWith("|", StringComparison.Ordinal) ||
                      snippet.StartsWith("- [", StringComparison.Ordinal) ||
                      snippet.StartsWith("<!--", StringComparison.Ordinal);
        var prefix = isBlock && start > 0 && text[start - 1] != '\n' ? "\n" : string.Empty;

        var marker = snippet.IndexOf("$0", StringComparison.Ordinal);
        var clean = marker >= 0 ? snippet[..marker] + snippet[(marker + 2)..] : snippet;
        ReplaceRange(start, end, prefix + clean);

        if (marker >= 0)
        {
            var caret = start + prefix.Length + marker;
            Select(caret, caret);
        }
    }

    /// <summary>把选区所在（或光标所在）的行切换为指定级别的标题，同级则取消标题。</summary>
    public static void ToggleHeading(int level)
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        var (start, end, _) = GetSelection();
        var blockStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var effectiveEnd = end;
        if (end > start && text[end - 1] == '\n')
        {
            effectiveEnd = end - 1;
        }

        var blockEnd = text.IndexOf('\n', effectiveEnd);
        if (blockEnd < 0)
        {
            blockEnd = text.Length;
        }

        var block = text[blockStart..blockEnd];
        var replacement = MarkdownEditing.ToggleHeadingLines(block, level);
        if (string.Equals(block, replacement, StringComparison.Ordinal))
        {
            return;
        }

        var delta = replacement.Length - block.Length;
        var caretOffset = start - blockStart;
        var endOffset = end - blockStart;
        ReplaceRange(blockStart, blockEnd, replacement);

        if (start == end)
        {
            var caret = blockStart + Math.Clamp(caretOffset + delta, 0, replacement.Length);
            Select(caret, caret);
        }
        else
        {
            Select(blockStart, blockStart + replacement.Length);
        }
    }

    /// <summary>Tab / Shift+Tab：空行插入两个空格，多行或整行按块缩进/反缩进。</summary>
    private static void IndentSelection(bool outdent)
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        var (start, end, _) = GetSelection();

        if (start == end && !outdent)
        {
            var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
            var lineEnd = text.IndexOf('\n', start);
            if (lineEnd < 0)
            {
                lineEnd = text.Length;
            }

            if (string.IsNullOrWhiteSpace(text[lineStart..lineEnd]))
            {
                ReplaceRange(start, start, "  ");
                return;
            }
        }

        var blockStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var effectiveEnd = end;
        if (end > start && text[end - 1] == '\n')
        {
            effectiveEnd = end - 1;
        }

        var blockEnd = text.IndexOf('\n', effectiveEnd);
        if (blockEnd < 0)
        {
            blockEnd = text.Length;
        }

        var block = text[blockStart..blockEnd];
        var replacement = outdent ? MarkdownEditing.OutdentLines(block) : MarkdownEditing.IndentLines(block);
        if (string.Equals(block, replacement, StringComparison.Ordinal))
        {
            return;
        }

        var caretOffset = start - blockStart;
        var endOffset = end - blockStart;
        ReplaceRange(blockStart, blockEnd, replacement);
        Select(
            blockStart + Math.Clamp(caretOffset, 0, replacement.Length),
            blockStart + Math.Clamp(endOffset, 0, replacement.Length));
    }

    /// <summary>Alt+↑/↓：把选区所在行块与相邻行交换。</summary>
    private static void MoveLines(int direction)
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        if (text.Length == 0)
        {
            return;
        }

        var (start, end, _) = GetSelection();
        var blockStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var effectiveEnd = end;
        if (end > start && text[end - 1] == '\n')
        {
            effectiveEnd = end - 1;
        }

        var blockEnd = text.IndexOf('\n', effectiveEnd);
        if (blockEnd < 0)
        {
            blockEnd = text.Length;
        }

        var block = text[blockStart..blockEnd];
        var offset = start - blockStart;
        var endOffset = effectiveEnd - blockStart;

        if (direction < 0)
        {
            if (blockStart == 0)
            {
                return;
            }

            var prevStart = blockStart >= 2 ? text.LastIndexOf('\n', blockStart - 2) + 1 : 0;
            var prev = text[prevStart..(blockStart - 1)];
            ReplaceRange(prevStart, blockEnd, block + "\n" + prev);
            Select(prevStart + offset, prevStart + endOffset);
        }
        else
        {
            if (blockEnd >= text.Length)
            {
                return;
            }

            var nextStart = blockEnd + 1;
            var nextEnd = text.IndexOf('\n', nextStart);
            if (nextEnd < 0)
            {
                nextEnd = text.Length;
            }

            var next = text[nextStart..nextEnd];
            ReplaceRange(blockStart, nextEnd, next + "\n" + block);
            var shifted = blockStart + next.Length + 1;
            Select(shifted + offset, shifted + endOffset);
        }
    }

    /// <summary>Ctrl+Shift+D：复制选区所在行块，光标/选区落到新复制的块上。</summary>
    private static void DuplicateLines()
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        if (text.Length == 0)
        {
            return;
        }

        var (start, end, _) = GetSelection();
        var blockStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var effectiveEnd = end;
        if (end > start && text[end - 1] == '\n')
        {
            effectiveEnd = end - 1;
        }

        var blockEnd = text.IndexOf('\n', effectiveEnd);
        if (blockEnd < 0)
        {
            blockEnd = text.Length;
        }

        var block = text[blockStart..blockEnd];
        var offset = start - blockStart;
        var endOffset = effectiveEnd - blockStart;
        ReplaceRange(blockEnd, blockEnd, "\n" + block);
        var shifted = blockStart + block.Length + 1;
        Select(shifted + offset, shifted + endOffset);
    }

    /// <summary>Ctrl+Shift+K：删除选区所在（或光标所在）的整行。</summary>
    public static void DeleteLines()
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        if (text.Length == 0)
        {
            return;
        }

        var (start, end, _) = GetSelection();
        var blockStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var effectiveEnd = end;
        if (end > start && text[end - 1] == '\n')
        {
            effectiveEnd = end - 1;
        }

        var lineEnd = effectiveEnd >= text.Length ? -1 : text.IndexOf('\n', effectiveEnd);
        if (lineEnd >= 0)
        {
            ReplaceRange(blockStart, lineEnd + 1, string.Empty);
            Select(blockStart, blockStart);
            return;
        }

        // 最后一行：连同前面的换行一起删除，光标落到新的行尾。
        if (blockStart > 0)
        {
            ReplaceRange(blockStart - 1, text.Length, string.Empty);
            Select(blockStart - 1, blockStart - 1);
        }
        else
        {
            ReplaceRange(0, text.Length, string.Empty);
            Select(0, 0);
        }
    }

    /// <summary>把光标定位到指定行列并选中命中文本（工作区搜索跳转使用，行列从 1 开始）。</summary>
    public static void RevealAt(int line, int column, int length)
    {
        if (_box is null)
        {
            return;
        }

        // 磁盘文件可能保留 \r\n，而编辑控件内部统一使用 \n，按规范化后的文本计算偏移。
        var text = CurrentText.Replace("\r\n", "\n").Replace('\r', '\n');
        var lineStart = 0;
        var current = 1;
        while (current < line)
        {
            var next = text.IndexOf('\n', lineStart);
            if (next < 0)
            {
                lineStart = text.Length;
                break;
            }

            lineStart = next + 1;
            current++;
        }

        var lineEnd = text.IndexOf('\n', lineStart);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        var start = Math.Clamp(lineStart + Math.Max(0, column - 1), lineStart, lineEnd);
        var end = Math.Clamp(start + Math.Max(1, length), start, lineEnd);
        SelectionRange.SetRange(start, end);
        _box.Focus(FocusState.Programmatic);

        if (_typewriter)
        {
            CenterCaret();
        }
        else
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            if (queue is not null)
            {
                queue.TryEnqueue(() => ScrollToLine(start));
            }
            else
            {
                ScrollToLine(start);
            }
        }

        ScheduleSelection();
        ScheduleStatus();
    }

    /// <summary>格式化光标或选区所在的 Markdown 管道表格（按显示宽度对齐各列）。</summary>
    public static void FormatTable()
    {
        if (_box is null || _composing)
        {
            return;
        }

        var (start, end, _) = GetSelection();
        if (!MarkdownTable.TryFormatSelection(CurrentText, start, end, out var span))
        {
            return;
        }

        ReplaceRange(span.Start, span.End, span.Replacement);
        Select(span.Start, span.Start + span.Replacement.Length);
    }

    /// <summary>转换选区（无选区时为光标所在整行）的大小写。</summary>
    public static void TransformCase(TextCaseMode mode)
    {
        if (_box is null || _composing)
        {
            return;
        }

        var text = CurrentText;
        var (start, end, selected) = GetSelection();
        if (start == end)
        {
            // 无选区：转换光标所在整行，光标保持在同一列。
            var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
            var lineEnd = text.IndexOf('\n', start);
            if (lineEnd < 0)
            {
                lineEnd = text.Length;
            }

            var line = text[lineStart..lineEnd];
            var converted = TextCase.Convert(line, mode);
            if (string.Equals(line, converted, StringComparison.Ordinal))
            {
                return;
            }

            var column = start - lineStart;
            ReplaceRange(lineStart, lineEnd, converted);
            var caret = lineStart + Math.Min(column, converted.Length);
            Select(caret, caret);
            return;
        }

        var replacement = TextCase.Convert(selected, mode);
        if (string.Equals(selected, replacement, StringComparison.Ordinal))
        {
            return;
        }

        ReplaceRange(start, end, replacement);
        Select(start, start + replacement.Length);
    }

    /// <summary>Enter 键：列表 / 任务 / 引用行自动续写前缀，空项回车退出。</summary>
    private static bool TryContinueList()
    {
        if (_box is null || _composing)
        {
            return false;
        }

        var (start, end, _) = GetSelection();
        if (start != end)
        {
            return false;
        }

        var text = CurrentText;
        var caret = start;
        var lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var lineEnd = text.IndexOf('\n', caret);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        var line = text[lineStart..lineEnd];
        var continuation = MarkdownEditing.ContinueOnEnter(line, caret - lineStart);
        if (continuation is null)
        {
            return false;
        }

        if (continuation.Value.ExitList)
        {
            ReplaceRange(lineStart, caret, "\n");
        }
        else
        {
            ReplaceRange(caret, caret, "\n" + continuation.Value.Prefix);
        }

        return true;
    }

    private static void OnPaste(object sender, TextControlPasteEventArgs args)
    {
        if (_box is null || _composing)
        {
            return;
        }

        try
        {
            var content = Clipboard.GetContent();
            if (content is null)
            {
                return;
            }

            // 纯文本粘贴到选区上：剪贴板是单个 URL 时生成 Markdown 链接，否则按普通文本替换选区。
            var hasText = content.Contains(StandardDataFormats.Text);
            var hasRich = content.Contains(StandardDataFormats.Rtf) || content.Contains(StandardDataFormats.Html);
            if (hasText && !hasRich)
            {
                var selection = GetSelection();
                if (selection.Start < selection.End)
                {
                    args.Handled = true;
                    _ = PasteTextSmartAsync(content, selection);
                }

                return;
            }

            // 有富文本时保持默认粘贴，只有纯图片才接管。
            if (hasText || hasRich)
            {
                return;
            }

            if (!content.Contains(StandardDataFormats.Bitmap))
            {
                return;
            }

            args.Handled = true;
            _ = PasteImageAsync(content);
        }
        catch
        {
            // 剪贴板读取失败时交给默认行为。
        }
    }

    /// <summary>纯文本粘贴到选区上：单个 URL 时把选中文字变成 Markdown 链接，否则用规范化换行的文本替换选区。</summary>
    private static async Task PasteTextSmartAsync(DataPackageView content, (int Start, int End, string Text) selection)
    {
        try
        {
            var pasted = await content.GetTextAsync();
            if (_box is null || _composing || string.IsNullOrEmpty(pasted))
            {
                return;
            }

            // 异步取文本期间选区可能已经变化，只在选区未变时接管。
            var current = GetSelection();
            if (current.Start != selection.Start || current.End != selection.End)
            {
                return;
            }

            if (MarkdownEditing.NormalizePastedUrl(pasted) is { } url)
            {
                var label = MarkdownEditing.CollapseLabel(selection.Text);
                var link = MarkdownEditing.FormatLink(selection.Text, url);
                ReplaceRange(selection.Start, selection.End, link);
                // 选中链接文字，方便继续改写标题。
                Select(selection.Start + 1, selection.Start + 1 + label.Length);
                return;
            }

            var normalized = pasted.Replace("\r\n", "\n").Replace('\r', '\n');
            ReplaceRange(selection.Start, selection.End, normalized);
        }
        catch
        {
            // 剪贴板文本读取失败时忽略本次粘贴。
        }
    }

    private static async Task PasteImageAsync(DataPackageView content)
    {
        try
        {
            var reference = await content.GetBitmapAsync();
            using var input = await reference.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(input);
            using var bitmap = await decoder.GetSoftwareBitmapAsync();
            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync();

            var size = (uint)output.Size;
            if (size == 0 || size > 20 * 1024 * 1024)
            {
                return;
            }

            var bytes = new byte[size];
            using (var reader = new DataReader(output.GetInputStreamAt(0)))
            {
                await reader.LoadAsync(size);
                reader.ReadBytes(bytes);
            }

            await DocumentSession.InsertImageBytesAsync(bytes, "pasted-image", ".png");
        }
        catch
        {
            // 图片解码失败时忽略本次粘贴。
        }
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

        SelectionRange.SetRange(offset, offset);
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
            var range = Document.GetRange(start, end);
            TomObjects.Keep(range);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            TomObjects.FlushLater();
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

            AnimateScrollTo(target, GoToLineAnimationMilliseconds);
        }
        catch
        {
            // 目标行坐标取不到时 RichEditBox 自身会把光标带入视口。
        }
    }

    /// <summary>
    /// 以三次缓出曲线把编辑区平滑滚动到目标偏移：约 16ms 步进一次，新调用会从当前位置无缝接续。
    /// </summary>
    private static void AnimateScrollTo(double target, int durationMilliseconds)
    {
        var viewer = _scrollHooked;
        if (viewer is null || viewer.ScrollableHeight <= 0)
        {
            return;
        }

        target = Math.Clamp(target, 0, viewer.ScrollableHeight);
        if (_scrollAnimActive && Math.Abs(target - _scrollAnimTo) < 0.8)
        {
            // 目标未变（同一次选区变化会连续触发 TextChanged / SelectionChanged），延续当前动画即可。
            return;
        }

        var from = _scrollAnimActive ? _scrollAnimCurrent : viewer.VerticalOffset;
        if (Math.Abs(target - from) < 0.5)
        {
            StopScrollAnimation();
            ChangeViewSilently(viewer, target);
            return;
        }

        var queue = durationMilliseconds > 0 ? DispatcherQueue.GetForCurrentThread() : null;
        if (queue is null)
        {
            StopScrollAnimation();
            ChangeViewSilently(viewer, target);
            return;
        }

        EnsureScrollAnimTimer(queue);

        _scrollAnimFrom = from;
        _scrollAnimTo = target;
        _scrollAnimCurrent = from;
        _scrollAnimStart = DateTime.UtcNow;
        _scrollAnimDuration = durationMilliseconds;
        _scrollAnimWheel = false;
        _scrollAnimVelocity = 0;
        _scrollAnimActive = true;
        _scrollAnimTimer!.Stop();
        _scrollAnimTimer.Start();
    }

    /// <summary>滚轮驱动的平滑滚动：目标随每次滚轮累加，临界阻尼弹簧带着速度平滑追随，不因单档跳变。</summary>
    private static void StartWheelScroll(double target)
    {
        var viewer = _scrollHooked;
        if (viewer is null || viewer.ScrollableHeight <= 0)
        {
            return;
        }

        target = Math.Clamp(target, 0, viewer.ScrollableHeight);
        var continuing = _scrollAnimActive && _scrollAnimWheel;
        if (!continuing)
        {
            _scrollAnimCurrent = viewer.VerticalOffset;
            _scrollAnimVelocity = 0;
        }
        else if (Math.Abs(target - _scrollAnimTo) < 0.01)
        {
            // 已到边界，目标不再前移时让现有动画自然收尾。
            return;
        }

        if (Math.Abs(target - _scrollAnimCurrent) < 0.5 && Math.Abs(_scrollAnimVelocity) < 0.01)
        {
            if (continuing)
            {
                return;
            }

            StopScrollAnimation();
            ChangeViewSilently(viewer, target);
            return;
        }

        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            StopScrollAnimation();
            ChangeViewSilently(viewer, target);
            return;
        }

        EnsureScrollAnimTimer(queue);
        _scrollAnimTo = target;
        _scrollAnimWheel = true;
        _scrollAnimActive = true;
        _scrollAnimLastTick = DateTime.UtcNow;
        if (!_scrollAnimTimer!.IsRunning)
        {
            _scrollAnimTimer.Start();
        }
    }

    private static void EnsureScrollAnimTimer(DispatcherQueue queue)
    {
        if (_scrollAnimTimer is not null)
        {
            return;
        }

        _scrollAnimTimer = queue.CreateTimer();
        _scrollAnimTimer.Interval = TimeSpan.FromMilliseconds(8);
        _scrollAnimTimer.IsRepeating = true;
        _scrollAnimTimer.Tick += (_, _) => TickScrollAnimation();
    }

    private static void TickScrollAnimation()
    {
        var viewer = _scrollHooked;
        if (!_scrollAnimActive || viewer is null)
        {
            StopScrollAnimation();
            return;
        }

        if (_scrollAnimWheel)
        {
            TickWheelScroll(viewer);
            return;
        }

        var elapsed = (DateTime.UtcNow - _scrollAnimStart).TotalMilliseconds;
        var progress = _scrollAnimDuration <= 0 ? 1.0 : Math.Clamp(elapsed / _scrollAnimDuration, 0.0, 1.0);
        // 三次缓出：起步轻快、收尾柔和，贴近系统滚动的减速感。
        var eased = 1 - Math.Pow(1 - progress, 3);
        var value = _scrollAnimFrom + ((_scrollAnimTo - _scrollAnimFrom) * eased);
        _scrollAnimCurrent = value;
        if (progress >= 1.0)
        {
            _scrollAnimActive = false;
            _scrollAnimTimer?.Stop();
            value = _scrollAnimTo;
        }

        ChangeViewSilently(viewer, Math.Clamp(value, 0, viewer.ScrollableHeight));
    }

    private static void TickWheelScroll(ScrollViewer viewer)
    {
        var now = DateTime.UtcNow;
        var dt = Math.Clamp((now - _scrollAnimLastTick).TotalMilliseconds, 1.0, 64.0);
        _scrollAnimLastTick = now;

        // 临界阻尼弹簧的精确解：从当前速度平滑加减速，连续滚轮时目标前移但速度不断层，
        // 也没有一阶指数缓动那种首帧猛跳、尾巴拖得很长的问题。
        var offset = _scrollAnimCurrent - _scrollAnimTo;
        var b = _scrollAnimVelocity + (WheelScrollOmega * offset);
        var decay = Math.Exp(-WheelScrollOmega * dt);
        var next = _scrollAnimTo + ((offset + (b * dt)) * decay);
        var velocity = (_scrollAnimVelocity - (WheelScrollOmega * b * dt)) * decay;

        var max = viewer.ScrollableHeight;
        if (next < 0 || next > max)
        {
            // 碰到边界时截断位移并吃掉朝外的速度，避免贴边反弹。
            next = Math.Clamp(next, 0, max);
            velocity = (next <= 0 && velocity < 0) || (next >= max && velocity > 0) ? 0 : velocity;
        }

        _scrollAnimCurrent = next;
        _scrollAnimVelocity = velocity;

        if (Math.Abs(_scrollAnimTo - next) < 0.5 && Math.Abs(velocity) < 0.05)
        {
            _scrollAnimCurrent = _scrollAnimTo;
            _scrollAnimVelocity = 0;
            _scrollAnimActive = false;
            _scrollAnimWheel = false;
            _scrollAnimTimer?.Stop();
            ChangeViewSilently(viewer, Math.Clamp(_scrollAnimTo, 0, max));
            return;
        }

        ChangeViewSilently(viewer, Math.Clamp(next, 0, max));
    }

    private static void StopScrollAnimation()
    {
        _scrollAnimActive = false;
        _scrollAnimWheel = false;
        _scrollAnimVelocity = 0;
        _scrollAnimTimer?.Stop();
    }

    private static void ChangeViewSilently(ScrollViewer viewer, double verticalOffset)
    {
        try
        {
            viewer.ChangeView(null, verticalOffset, null, disableAnimation: true);
        }
        catch
        {
            // 滚动失败不影响输入。
        }
    }

    private static void OnEditorPointerWheel(object sender, PointerRoutedEventArgs args)
    {
        var viewer = _scrollHooked;
        if (viewer is null || sender is not UIElement source)
        {
            return;
        }

        var properties = args.GetCurrentPoint(source).Properties;
        var delta = properties.MouseWheelDelta;
        if (delta == 0 || properties.IsHorizontalMouseWheel)
        {
            return;
        }

        // 拦下原生滚轮（每档直接跳转），交给平滑滚动控制器按行数缓动推进。
        args.Handled = true;
        if (viewer.ScrollableHeight <= 0)
        {
            return;
        }

        if (_restoringScroll)
        {
            // 恢复滚动期间用户主动滚轮：取消恢复，尊重用户意图。
            _restoringScroll = false;
            _pendingScroll = -1;
            _scrollRestoreTimer?.Stop();
        }

        var baseOffset = _scrollAnimActive && _scrollAnimWheel ? _scrollAnimTo : viewer.VerticalOffset;
        var step = delta / 120.0 * Metrics.EditorLineHeight * WheelLinesPerNotch;
        StartWheelScroll(baseOffset + step);
    }

    private static void OnViewerPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (args.OriginalSource is not DependencyObject node)
        {
            return;
        }

        while (node is not null && !ReferenceEquals(node, sender))
        {
            if (node is Microsoft.UI.Xaml.Controls.Primitives.ScrollBar)
            {
                StopScrollAnimation();
                return;
            }

            node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node);
        }
    }

    public static void SelectAll()
    {
        if (_box is null)
        {
            return;
        }

        var length = CurrentText.Length;
        SelectionRange.SetRange(0, length);
        _box.Focus(FocusState.Programmatic);
    }

    private static void Select(int start, int end)
    {
        if (_box is null)
        {
            return;
        }

        SelectionRange.SetRange(start, end);
        _box.Focus(FocusState.Programmatic);
    }

    private static void OnTextChanged(object sender, RoutedEventArgs args)
    {
        if (_loading || sender is not RichEditBox)
        {
            return;
        }

        var text = Normalize(GetRawText());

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
            DocumentSession.UpdateCaret(SelectionRange.StartPosition);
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
                case VirtualKey.W:
                    DocumentSession.CloseTab(DocumentSession.Active.Id);
                    args.Handled = true;
                    return;
                case VirtualKey.Tab:
                    DocumentSession.CycleTab(shift ? -1 : 1);
                    args.Handled = true;
                    return;
                case VirtualKey.P:
                    QuickOpenRequested?.Invoke();
                    args.Handled = true;
                    return;
                case VirtualKey.K when shift:
                    DeleteLines();
                    args.Handled = true;
                    return;
                case VirtualKey.K:
                    PaletteRequested?.Invoke();
                    args.Handled = true;
                    return;
                case VirtualKey.F when shift:
                    WorkspaceSearchRequested?.Invoke();
                    args.Handled = true;
                    return;
                case VirtualKey.F:
                    FindRequested?.Invoke(false);
                    args.Handled = true;
                    return;
                case VirtualKey.H:
                    FindRequested?.Invoke(true);
                    args.Handled = true;
                    return;
                case VirtualKey.D when shift:
                    DuplicateLines();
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

        if (args.Key == VirtualKey.Tab && !control)
        {
            IndentSelection(outdent: shift);
            args.Handled = true;
            return;
        }

        var alt = IsDown(VirtualKey.Menu);
        if (alt && !control)
        {
            if (args.Key == VirtualKey.Up)
            {
                MoveLines(-1);
                args.Handled = true;
                return;
            }

            if (args.Key == VirtualKey.Down)
            {
                MoveLines(1);
                args.Handled = true;
                return;
            }
        }

        if (args.Key == VirtualKey.Enter && !control && !shift && !alt)
        {
            if (TryContinueList())
            {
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

    private static string GetRawText()
    {
        Document.GetText(TextGetOptions.None, out var text);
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
            CaretLineChanged?.Invoke(CaretLine);
            SelectionSettled?.Invoke();

            if (_typewriter)
            {
                CenterCaret();
            }

            // 光标移到其它行时只改新旧两行的底色，避免整篇重新着色（实测可达数百毫秒）。
            if (_box is not null && _palette is not null && !_composing)
            {
                MarkupStyler.MoveCursorLine(_box, _palette);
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
            // 只通知竖条层直接改 TranslateTransform；不发 SelectionSettled，避免滚动时逐帧触发 Reactor 重渲染。
            CaretLineChanged?.Invoke(next);
        }
    }

    private static void PublishStatus()
    {
        var (line, column) = Caret();
        var words = TextStats.CountWords(DocumentSession.Active.Text);
        var selected = _box is not null ? SelectionRange.Length : 0;

        Status = new EditorStatus(words, line, column, selected > 0, selected);
        StatusChanged?.Invoke();
    }

    private static (int Line, int Column) Caret()
    {
        if (_box is null)
        {
            return (1, 1);
        }

        var text = DocumentSession.Active.Text;
        var position = Math.Clamp(SelectionRange.StartPosition, 0, text.Length);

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

    /// <summary>
    /// TOM 的 ClientCoordinates 是内容坐标：不扣外部 ScrollViewer 的滚动偏移，也不含 RichEditBox 的 Padding。
    /// 格式浮层与竖条和编辑控件同格、从控件左上角起算，这里统一换算到控件坐标。
    /// </summary>
    private static (double X, double Y) TomToBox(double x, double y)
    {
        var pad = _box is { } box ? box.Padding : default;
        var viewer = _scrollHooked;
        return (pad.Left + x - (viewer?.HorizontalOffset ?? 0), pad.Top + y - (viewer?.VerticalOffset ?? 0));
    }

    private static CaretLineInfo ComputeCaretLine()
    {
        if (_box is null)
        {
            return default;
        }

        var text = DocumentSession.Active.Text;
        var position = Math.Clamp(SelectionRange.StartPosition, 0, text.Length);
        var start = text.Length == 0 ? 0 : Math.Min(position, text.Length - 1);
        var end = Math.Min(start + 1, text.Length);

        try
        {
            var range = Document.GetRange(start, end);
            TomObjects.Keep(range);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            TomObjects.FlushLater();
            var top = TomToBox(rect.X, rect.Y).Y;
            var height = rect.Height > 0 ? rect.Height : Metrics.EditorLineHeight;
            var visible = _box.ActualHeight > 0 && top + height > 0 && top < _box.ActualHeight;
            return new CaretLineInfo(visible, top, height);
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

        var document = Document;
        if (SelectionRange.Length <= 0)
        {
            return new SelectionInfo(false, 0, 0, _box.ActualWidth, _box.ActualHeight);
        }

        try
        {
            var range = document.GetRange(SelectionRange.StartPosition, SelectionRange.StartPosition + 1);
            TomObjects.Keep(range);
            range.GetRect(PointOptions.Start | PointOptions.ClientCoordinates, out var rect, out _);
            TomObjects.FlushLater();
            var point = TomToBox(rect.X, rect.Y);
            return new SelectionInfo(
                true,
                point.X + (rect.Width / 2),
                point.Y,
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
