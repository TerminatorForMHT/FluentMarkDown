using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;
using VirtualKey = Windows.System.VirtualKey;

namespace FluentMarkdown.App;

internal sealed record AiPanelProps(Palette P, Action OnClose);

internal sealed record ChatMsg(string Id, bool IsUser, string Text);

/// <summary>
/// AI 面板：本地流式 stub → 完成后给出替换 / 插入 / 重试；
/// 替换先走行级 Diff 预览，确认后作为单步撤销写入编辑器。
/// </summary>
internal sealed class AiPanel : Component<AiPanelProps>
{
    private sealed class StreamState
    {
        public DispatcherQueueTimer? Timer;
        public string Remaining = string.Empty;
        public string MessageId = string.Empty;
        public string Accumulated = string.Empty;
        public int Attempt;
    }

    private readonly StreamState _stream = new();

    public override Element Render()
    {
        var p = Props.P;
        var (messages, setMessages) = UseReducer<List<ChatMsg>>(new List<ChatMsg>());
        var (input, setInput) = UseState(string.Empty);
        var (streaming, setStreaming) = UseState(false);
        var (diff, setDiff) = UseState<IReadOnlyList<DiffLine>?>(null);
        var source = UseRef<(int Start, int End, string Text)>(default);

        UseEffect(
            () => () => _stream.Timer?.Stop(),
            Array.Empty<object>());

        void Send()
        {
            if (streaming)
            {
                return;
            }

            var (start, end, selected) = EditorBridge.GetSelection();
            if (selected.Length == 0)
            {
                start = 0;
                end = EditorBridge.CurrentText.Length;
                selected = EditorBridge.CurrentText;
            }

            source.Current = (start, end, selected);

            var prompt = input.Trim();
            var replyId = Guid.NewGuid().ToString("N");

            var user = new ChatMsg(
                Guid.NewGuid().ToString("N"),
                true,
                prompt.Length == 0 ? "帮我改写这段内容" : prompt);

            setMessages(list => [.. list, user, new ChatMsg(replyId, false, string.Empty)]);
            setInput(string.Empty);
            setDiff(null);
            BeginStream(replyId, Compose(selected, 1), 1, setMessages, setStreaming);
        }

        void Retry()
        {
            if (streaming || messages.Count == 0)
            {
                return;
            }

            var last = messages[^1];
            if (last.IsUser)
            {
                return;
            }

            var replyId = Guid.NewGuid().ToString("N");
            setDiff(null);
            setMessages(list =>
            {
                var copy = list.ToList();
                copy.RemoveAt(copy.Count - 1);
                copy.Add(new ChatMsg(replyId, false, string.Empty));
                return copy;
            });

            BeginStream(replyId, Compose(source.Current.Text, 2), 2, setMessages, setStreaming);
        }

        void Apply()
        {
            var reply = LastAssistant(messages);
            if (reply is null)
            {
                return;
            }

            EditorBridge.ReplaceRange(source.Current.Start, source.Current.End, reply.Text);
            setDiff(null);
        }

        var body = Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto, GridSize.Auto],
            ContextChip(p).Grid(row: 0),
            ScrollView(Conversation(messages, p, streaming))
                .Margin(left: 0, top: 12, right: 0, bottom: 8)
                .Grid(row: 1),
            diff is not null
                ? DiffPreview(diff, p, Apply, () => setDiff(null)).Grid(row: 2)
                : Actions(messages, streaming, p, () =>
                    {
                        var reply = LastAssistant(messages);
                        if (reply is null)
                        {
                            return;
                        }

                        var oldText = source.Current.Text;
                        var next = reply.Text;
                        if (oldText.Length > 40_000 || next.Length > 40_000)
                        {
                            Apply();
                            return;
                        }

                        setDiff(TextDiff.Compute(oldText, next));
                    },
                    () =>
                    {
                        var reply = LastAssistant(messages);
                        if (reply is not null)
                        {
                            var (start, end, _) = EditorBridge.GetSelection();
                            EditorBridge.ReplaceRange(end, end, reply.Text.Length > 0 ? reply.Text : string.Empty);
                        }
                    },
                    Retry).Grid(row: 2),
            InputRow(p, input, setInput, Send, streaming).Grid(row: 3));

        return Prim.CardSurface(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star()],
                Header(p, Props.OnClose).Grid(row: 0),
                body.Padding(left: 14, top: 10, right: 14, bottom: 12).Grid(row: 1)),
            p,
            p.Panel);
    }

    private void BeginStream(
        string messageId,
        string full,
        int attempt,
        Action<Func<List<ChatMsg>, List<ChatMsg>>> setMessages,
        Action<bool> setStreaming)
    {
        _stream.Timer?.Stop();
        _stream.MessageId = messageId;
        _stream.Remaining = full;
        _stream.Accumulated = string.Empty;
        _stream.Attempt = attempt;

        var queue = DispatcherQueue.GetForCurrentThread();
        var timer = queue?.CreateTimer();
        if (timer is null)
        {
            setMessages(list => list.Select(item =>
                item.Id == messageId ? item with { Text = full } : item).ToList());
            setStreaming(false);
            return;
        }

        setStreaming(true);
        _stream.Timer = timer;
        timer.Interval = TimeSpan.FromMilliseconds(24);
        timer.IsRepeating = true;

        timer.Tick += (_, _) =>
        {
            if (_stream.Remaining.Length == 0)
            {
                timer.Stop();
                setStreaming(false);
                return;
            }

            var take = Math.Min(2, _stream.Remaining.Length);
            var chunk = _stream.Remaining[..take];
            _stream.Remaining = _stream.Remaining[take..];
            _stream.Accumulated += chunk;

            var id = _stream.MessageId;
            setMessages(list => list.Select(item =>
                item.Id == id ? item with { Text = item.Text + chunk } : item).ToList());
        };

        timer.Start();
    }

    private static ChatMsg? LastAssistant(IReadOnlyList<ChatMsg> messages)
    {
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (!messages[i].IsUser)
            {
                return messages[i];
            }
        }

        return null;
    }

    private static string Compose(string source, int attempt)
    {
        var cleaned = source
            .Replace("其实", string.Empty)
            .Replace("非常", string.Empty)
            .Replace("真的", string.Empty)
            .Replace("比较", string.Empty);

        var lines = cleaned
            .Replace("\r\n", "\n")
            .Split('\n')
            .Where(line => line.Trim().Length > 0)
            .Take(6)
            .ToArray();

        var core = string.Join("\n", lines);
        if (core.Length > 640)
        {
            core = core[..640] + "…";
        }

        if (core.Length == 0)
        {
            core = "（当前段落为空，先写下第一句判断。）";
        }

        return attempt % 2 == 1
            ? $"我把这一段收紧了语序，删掉程度副词，并把结论提前：\n\n{core}\n\n保留原来的信息密度，只让句子更短。"
            : $"换一种更克制的写法：\n\n{core}\n\n界面与文字都应该后退一步，让判断本身站到前面。";
    }

    private static Element Header(Palette p, Action onClose) =>
        VStack(0,
            Grid(
                    columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    HStack(7,
                            Prim.GlyphIcon("\uE99A", p, 13, p.Accent),
                            TextBlock("AI 助手")
                                .FontFamily(Fonts.Text)
                                .FontSize(13)
                                .SemiBold()
                                .Foreground(p.TextPrimary)
                                .VCenter())
                        .Grid(column: 0),
                    Border(TextBlock("本地模型")
                            .FontFamily(Fonts.Text)
                            .FontSize(10)
                            .Foreground(p.TextTertiary)
                            .VCenter())
                        .CornerRadius(4)
                        .Background(p.Hover)
                        .Padding(left: 6, top: 2, right: 6, bottom: 2)
                        .HAlign(HorizontalAlignment.Left)
                        .Margin(left: 8, top: 0, right: 0, bottom: 0)
                        .Grid(column: 1),
                    Border(Prim.GlyphIcon(Glyphs.Close, p, 11))
                        .Size(24, 24)
                        .CornerRadius(5)
                        .Background(p.Clear)
                        .Clickable(onClose)
                        .Grid(column: 2))
                .Padding(left: 14, top: 12, right: 10, bottom: 10),
            Prim.Divider(p, 14));

    private static Element ContextChip(Palette p) =>
        Border(HStack(6,
                Prim.GlyphIcon(Glyphs.Document, p, 10, p.TextTertiary),
                TextBlock($"已读取当前文档 · {EditorBridge.Status.Words:N0} 字")
                    .FontFamily(Fonts.Text)
                    .FontSize(10.5)
                    .Foreground(p.TextSecondary)
                    .VCenter()))
            .CornerRadius(5)
            .Background(p.Hover)
            .Padding(left: 8, top: 4, right: 8, bottom: 4)
            .HAlign(HorizontalAlignment.Left);

    private static Element Conversation(IReadOnlyList<ChatMsg> messages, Palette p, bool streaming)
    {
        if (messages.Count == 0)
        {
            return VStack(6,
                TextBlock("选中一段文字，然后告诉我怎么改。")
                    .FontFamily(Fonts.Text)
                    .FontSize(12.5)
                    .LineHeight(21)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(p.TextSecondary),
                TextBlock("回答会以流式出现；确认后先看 Diff，再决定是否写回编辑器。")
                    .FontFamily(Fonts.Text)
                    .FontSize(11.5)
                    .LineHeight(20)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(p.TextTertiary));
        }

        var items = new List<Element>();

        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            var isLast = i == messages.Count - 1;

            if (message.IsUser)
            {
                items.Add(Border(TextBlock(message.Text)
                        .FontFamily(Fonts.Text)
                        .FontSize(12.5)
                        .LineHeight(20)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                        .Foreground(p.TextPrimary))
                    .CornerRadius(8)
                    .Background(p.Hover)
                    .Padding(left: 10, top: 8, right: 10, bottom: 8)
                    .HAlign(HorizontalAlignment.Right));
                continue;
            }

            var text = message.Text;
            if (isLast && streaming)
            {
                text += "▍";
            }

            items.Add(TextBlock(text)
                .FontFamily(Fonts.Text)
                .FontSize(12.5)
                .LineHeight(21)
                .TextWrapping(TextWrapping.WrapWholeWords)
                .Foreground(p.TextSecondary)
                .HAlign(HorizontalAlignment.Left));
        }

        return VStack(14, items.ToArray());
    }

    private static Element Actions(
        IReadOnlyList<ChatMsg> messages,
        bool streaming,
        Palette p,
        Action onReplace,
        Action onInsert,
        Action onRetry)
    {
        var last = messages.Count == 0 ? null : messages[^1];
        if (streaming || last is null || last.IsUser || last.Text.Length == 0)
        {
            return Empty();
        }

        return HStack(6,
            Chip("替换原文", p, true, onReplace),
            Chip("插入", p, false, onInsert),
            Chip("重试", p, false, onRetry));
    }

    private static Element Chip(string label, Palette p, bool primary, Action onClick) =>
        Border(TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(primary ? p.Accent : p.TextSecondary)
                .Center())
            .CornerRadius(5)
            .Background(primary ? p.AccentSoft : p.Hover)
            .Padding(left: 8, top: 4, right: 8, bottom: 4)
            .Clickable(onClick);

    private static Element DiffPreview(
        IReadOnlyList<DiffLine> diff,
        Palette p,
        Action onApply,
        Action onCancel)
    {
        const int maxLines = 80;
        var lines = diff.Take(maxLines).ToList();

        var rows = new List<Element>();
        foreach (var line in lines)
        {
            var (background, color, prefix) = line.Kind switch
            {
                DiffKind.Added => (p.SuccessSoft, p.Success, "+ "),
                DiffKind.Removed => (p.DangerSoft, p.Danger, "- "),
                _ => (p.Clear, p.TextTertiary, "  "),
            };

            rows.Add(Border(TextBlock(prefix + line.Text)
                    .FontFamily(Fonts.Code)
                    .FontSize(10.5)
                    .TextWrapping(TextWrapping.NoWrap)
                    .Foreground(color))
                .Background(background)
                .Padding(left: 6, top: 2, right: 6, bottom: 2));
        }

        return VStack(8,
                HStack(8,
                        TextBlock("Diff 预览")
                            .FontFamily(Fonts.Text)
                            .FontSize(11)
                            .SemiBold()
                            .Foreground(p.TextPrimary)
                            .VCenter(),
                        TextBlock($"{TextDiff.CountChanged(diff)} 行变化")
                            .FontFamily(Fonts.Text)
                            .FontSize(10)
                            .Foreground(p.TextTertiary)
                            .VCenter())
                    .HAlign(HorizontalAlignment.Left),
                Border(
                        ScrollView(VStack(0, rows.ToArray()))
                            .MaxHeight(150))
                    .CornerRadius(6)
                    .Background(p.PanelStrong)
                    .WithBorder(p.Hairline, 1)
                    .Padding(4),
                HStack(6,
                    Chip("应用改写", p, true, onApply),
                    Chip("取消", p, false, onCancel)));
    }

    private static Element InputRow(
        Palette p,
        string input,
        Action<string> setInput,
        Action send,
        bool streaming) =>
        Border(Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                TextBox(input, setInput)
                    .PlaceholderText("描述你想改写或补充的内容…")
                    .AutomationName("向 AI 描述你的需求")
                    .FontSize(12)
                    .Foreground(p.TextPrimary)
                    .Background(p.Clear)
                    .BorderThickness(0)
                    .Padding(left: 10, top: 9, right: 10, bottom: 9)
                    .OnMount(tb => tb.UseSystemFocusVisuals = false)
                    .OnKeyDown((_, args) =>
                    {
                        if (args.Key == VirtualKey.Enter)
                        {
                            send();
                            args.Handled = true;
                        }
                    })
                    .Grid(column: 0),
                Border(Prim.GlyphIcon(Glyphs.Send, p, 11, p.IsDark ? "#0B1A24" : "#FFFFFF"))
                    .Size(26, 26)
                    .CornerRadius(6)
                    .Background(streaming ? p.Hover : p.Accent)
                    .Margin(left: 8, top: 0, right: 0, bottom: 0)
                    .VAlign(VerticalAlignment.Center)
                    .Clickable(send)
                    .Grid(column: 1)))
            .CornerRadius(8)
            .Background(p.PanelStrong)
            .WithBorder(p.Hairline, 1)
            .Padding(6);
}
