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

    private static DispatcherQueueTimer? _styleTimer;
    private static DispatcherQueueTimer? _statusTimer;
    private static DispatcherQueueTimer? _selectionTimer;

    public static EditorStatus Status { get; private set; }

    public static SelectionInfo Selection { get; private set; }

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

        StopTimer(ref _styleTimer);
        StopTimer(ref _selectionTimer);
    }

    /// <summary>把一篇文档灌入编辑控件。此路径不标记 dirty。</summary>
    public static void Load(string text)
    {
        if (_box is null)
        {
            return;
        }

        _loading = true;
        try
        {
            var document = _box.Document;
            document.SetText(TextSetOptions.None, ToTom(text));
            document.Selection.SetRange(0, 0);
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
        PublishStatus();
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
        if (_box is null)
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
        ScheduleSelection();
        ScheduleStatus();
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
    }

    private static void OnSelectionChanged(object sender, RoutedEventArgs args)
    {
        ScheduleSelection();
        ScheduleStatus();
    }

    private static void StartUndoBoundary() => DocumentSession.BeginUndoBoundary();

    private static void OnPreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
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
            SelectionSettled?.Invoke();
        });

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
