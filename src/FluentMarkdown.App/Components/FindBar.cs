using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

internal enum FindBarMode
{
    Closed,
    Find,
    Replace,
}

internal sealed record FindBarProps(Palette P, FindBarMode Mode, Action<FindBarMode> SetMode);

/// <summary>
/// 编辑器右上角的查找 / 替换浮层：输入即定位第一处匹配，Enter 下一处、Shift+Enter 上一处，
/// Aa 切换大小写敏感，替换支持单处与全部（单步撤销）。
/// </summary>
internal sealed class FindBarLayer : Component<FindBarProps>
{
    private TextBox? _queryBox;
    private TextBox? _replaceBox;

    public override Element Render()
    {
        var p = Props.P;
        var (query, setQuery) = UseState(string.Empty);
        var (replacement, setReplacement) = UseState(string.Empty);
        var (matchCase, setMatchCase) = UseState(false);
        var (index, setIndex) = UseState(-1);
        var (count, setCount) = UseState(0);
        var (note, setNote) = UseState(string.Empty);
        var (_, bump) = UseReducer(0);

        UseEffect(
            () =>
            {
                Action onSession = () => bump(value => value + 1);
                Action<bool> onFind = _ => FocusQuery();
                DocumentSession.Changed += onSession;
                EditorBridge.FindRequested += onFind;
                return () =>
                {
                    DocumentSession.Changed -= onSession;
                    EditorBridge.FindRequested -= onFind;
                };
            },
            Array.Empty<object>());

        // 每次从关闭切到查找/替换（或切换模式）时把焦点放回查找框并全选。
        UseEffect(
            () =>
            {
                if (Props.Mode != FindBarMode.Closed)
                {
                    FocusQuery();
                }
            },
            Props.Mode);

        if (Props.Mode == FindBarMode.Closed)
        {
            return Empty();
        }

        void FocusQuery()
        {
            var box = _queryBox;
            if (box is null)
            {
                return;
            }

            box.DispatcherQueue.TryEnqueue(() =>
            {
                if (!box.IsLoaded)
                {
                    return;
                }

                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            });
        }

        int CurrentPosition()
        {
            if (EditorBridge.IsAttached)
            {
                return EditorBridge.GetSelection().Start;
            }

            return Math.Max(0, DocumentSession.Active?.Caret ?? 0);
        }

        void SelectMatch(IReadOnlyList<TextSearch.TextMatch> matches, int position)
        {
            if (position < 0 || position >= matches.Count)
            {
                return;
            }

            var match = matches[position];
            if (EditorBridge.IsAttached)
            {
                EditorBridge.SelectRange(match.Start, match.End, focus: false);
            }
            else if (DocumentSession.Active is { } tab)
            {
                DocumentSession.UpdateCaret(match.Start);
            }
        }

        void ApplyQuery(string value)
        {
            setQuery(value);
            setNote(string.Empty);
            var matches = TextSearch.FindAll(DocumentSession.ActiveText, value, matchCase);
            setCount(matches.Count);
            if (matches.Count == 0)
            {
                setIndex(-1);
                return;
            }

            var next = TextSearch.NextIndex(matches, CurrentPosition());
            setIndex(next);
            SelectMatch(matches, next);
        }

        void ToggleCase()
        {
            var nextCase = !matchCase;
            setMatchCase(nextCase);
            setNote(string.Empty);
            var matches = TextSearch.FindAll(DocumentSession.ActiveText, query, nextCase);
            setCount(matches.Count);
            if (matches.Count == 0)
            {
                setIndex(-1);
                return;
            }

            var next = TextSearch.NextIndex(matches, CurrentPosition());
            setIndex(next);
            SelectMatch(matches, next);
        }

        void Step(bool forward)
        {
            var matches = TextSearch.FindAll(DocumentSession.ActiveText, query, matchCase);
            setCount(matches.Count);
            setNote(string.Empty);
            if (matches.Count == 0)
            {
                setIndex(-1);
                return;
            }

            var current = index >= 0 && index < matches.Count ? index : -1;
            int next;
            if (forward)
            {
                next = current < 0 ? TextSearch.NextIndex(matches, CurrentPosition()) : (current + 1) % matches.Count;
            }
            else
            {
                next = current <= 0 ? matches.Count - 1 : current - 1;
            }

            setIndex(next);
            SelectMatch(matches, next);
        }

        void ReplaceCurrent()
        {
            if (!EditorBridge.IsAttached || string.IsNullOrEmpty(query))
            {
                return;
            }

            var matches = TextSearch.FindAll(DocumentSession.ActiveText, query, matchCase);
            if (matches.Count == 0)
            {
                setCount(0);
                setIndex(-1);
                setNote(string.Empty);
                return;
            }

            var current = index >= 0 && index < matches.Count ? index : 0;
            var match = matches[current];
            EditorBridge.ApplyReplacements([match], replacement);

            var updated = TextSearch.FindAll(DocumentSession.ActiveText, query, matchCase);
            setCount(updated.Count);
            setNote(string.Empty);
            if (updated.Count == 0)
            {
                setIndex(-1);
                return;
            }

            var next = TextSearch.NextIndex(updated, match.Start + replacement.Length);
            setIndex(next);
            SelectMatch(updated, next);
        }

        void ReplaceAllMatches()
        {
            if (!EditorBridge.IsAttached || string.IsNullOrEmpty(query))
            {
                return;
            }

            var matches = TextSearch.FindAll(DocumentSession.ActiveText, query, matchCase);
            if (matches.Count == 0)
            {
                setCount(0);
                setIndex(-1);
                return;
            }

            var applied = EditorBridge.ApplyReplacements(matches, replacement);
            var updated = TextSearch.FindAll(DocumentSession.ActiveText, query, matchCase);
            setCount(updated.Count);
            setNote($"已替换 {applied} 处");
            if (updated.Count == 0)
            {
                setIndex(-1);
                return;
            }

            setIndex(0);
            SelectMatch(updated, 0);
        }

        void Close()
        {
            Props.SetMode(FindBarMode.Closed);
            EditorBridge.Focus();
        }

        void OnQueryKeyDown(KeyRoutedEventArgs args)
        {
            switch (args.Key)
            {
                case VirtualKey.Enter:
                    Step(!IsShiftDown());
                    args.Handled = true;
                    break;
                case VirtualKey.Escape:
                    Close();
                    args.Handled = true;
                    break;
            }
        }

        void OnReplaceKeyDown(KeyRoutedEventArgs args)
        {
            switch (args.Key)
            {
                case VirtualKey.Enter:
                    if (IsShiftDown())
                    {
                        ReplaceAllMatches();
                    }
                    else
                    {
                        ReplaceCurrent();
                    }

                    args.Handled = true;
                    break;
                case VirtualKey.Escape:
                    Close();
                    args.Handled = true;
                    break;
            }
        }

        Element IconButton(string glyph, string tip, Action onClick) =>
            Border(Prim.GlyphIcon(glyph, p, 11, p.TextSecondary))
                .Size(28, 28)
                .CornerRadius(Metrics.Radius)
                .Background(p.Clear)
                .Interactive(hoverFill: p.Hover, pressedScale: 0.92f)
                .ToolTip(tip)
                .Clickable(onClick)
                .AutomationName(tip);

        Element TextButton(string label, string tip, Action onClick, bool active = false) =>
            Border(TextBlock(label)
                    .FontFamily(Fonts.Text)
                    .FontSize(11.5)
                    .Foreground(active ? p.Accent : p.TextSecondary)
                    .Center())
                .Height(28)
                .MinWidth(28)
                .CornerRadius(Metrics.Radius)
                .Background(active ? p.AccentSoft : p.Clear)
                .Interactive(hoverFill: p.Hover, pressedScale: 0.94f)
                .Padding(left: 8, top: 0, right: 8, bottom: 0)
                .ToolTip(tip)
                .Clickable(onClick)
                .AutomationName(tip);

        Element Field(
            string value,
            Action<string> onChanged,
            string placeholder,
            string automationName,
            Action<KeyRoutedEventArgs>? onKeyDown,
            bool isQuery)
        {
            var box = TextBox(value, onChanged)
                .PlaceholderText(placeholder)
                .AutomationName(automationName)
                .FontSize(12.5)
                .Foreground(p.TextPrimary)
                .BorderThickness(0)
                .Background(Theme.Ref("SubtleFillColorTransparentBrush"))
                .Padding(left: 8, top: 4, right: 8, bottom: 4);

            if (onKeyDown is not null)
            {
                box = box.OnKeyDown((_, args) => onKeyDown(args));
            }

            return Border(box.OnMount(native =>
                    {
                        if (native is not TextBox textBox)
                        {
                            return;
                        }

                        textBox.UseSystemFocusVisuals = false;
                        if (isQuery)
                        {
                            _queryBox = textBox;
                            textBox.DispatcherQueue.TryEnqueue(() =>
                            {
                                if (textBox.IsLoaded)
                                {
                                    textBox.Focus(FocusState.Programmatic);
                                    textBox.SelectAll();
                                }
                            });
                        }
                        else
                        {
                            _replaceBox = textBox;
                        }
                    }))
                .CornerRadius(Metrics.Radius)
                .Background(p.Code)
                .WithBorder(p.Hairline, 1);
        }

        var statusText = note.Length > 0
            ? note
            : string.IsNullOrEmpty(query)
                ? string.Empty
                : count == 0
                    ? "无结果"
                    : $"{Math.Max(0, index) + 1}/{count}";

        var queryRow = Grid(
            columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Auto, GridSize.Auto],
            rows: [GridSize.Auto],
            Field(query, ApplyQuery, "查找", "查找", OnQueryKeyDown, isQuery: true)
                .Grid(column: 0),
            TextBlock(statusText)
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(p.TextTertiary)
                .VCenter()
                .Margin(left: 8, top: 0, right: 4, bottom: 0)
                .Grid(column: 1),
            TextButton("Aa", "区分大小写", ToggleCase, active: matchCase)
                .Margin(left: 0, top: 0, right: 0, bottom: 0)
                .Grid(column: 2),
            IconButton(Glyphs.ChevronLeft, "上一个匹配 (Shift+Enter)", () => Step(false))
                .Grid(column: 3),
            IconButton(Glyphs.ChevronRight, "下一个匹配 (Enter)", () => Step(true))
                .Grid(column: 4),
            IconButton(Glyphs.Close, "关闭查找 (Esc)", Close)
                .Grid(column: 5));

        Element? replaceRow = null;
        if (Props.Mode == FindBarMode.Replace)
        {
            replaceRow = Grid(
                columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto],
                rows: [GridSize.Auto],
                Field(replacement, value =>
                    {
                        setReplacement(value);
                        setNote(string.Empty);
                    }, "替换为", "替换为", OnReplaceKeyDown, isQuery: false)
                    .Grid(column: 0),
                TextButton("替换", "替换当前匹配 (Enter)", ReplaceCurrent)
                    .Grid(column: 1),
                TextButton("全部替换", "替换全部匹配 (Shift+Enter)", ReplaceAllMatches)
                    .Grid(column: 2))
                .Margin(top: 6);
        }

        var card = Border(VStack(0,
                queryRow,
                replaceRow is null ? null : replaceRow!))
            .Width(360)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 6, top: 6, right: 6, bottom: 6)
            .HAlign(HorizontalAlignment.Right)
            .VAlign(VerticalAlignment.Top)
            .Margin(left: 0, top: 8, right: 14, bottom: 0)
            .PopMotion(140);

        return card;
    }

    private static bool IsShiftDown() =>
        (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
}
