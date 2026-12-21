using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;
using VirtualKey = Windows.System.VirtualKey;

namespace FluentMarkdown.App;

internal sealed record AiPanelProps(
    Palette P,
    AiSettings Ai,
    Action<AiSettings> OnAiChanged,
    Action OnOpenSettings,
    Action OnClose,
    Action<FrameworkElement>? OnHostMount = null);

internal sealed record ChatMsg(string Id, bool IsUser, string Text);

/// <summary>
/// AI 面板：按设置选择本地演示模型或 OpenAI 兼容云端服务，经 IAiProvider 流式产出 →
/// 完成后给出替换 / 插入 / 重试；替换先走行级 Diff 预览，确认后作为单步撤销写入编辑器。Esc 可中止生成。
/// </summary>
internal sealed class AiPanel : Component<AiPanelProps>
{
    private readonly LocalStubAiProvider _local = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private CancellationTokenSource? _cts;

    public override Element Render()
    {
        var p = Props.P;
        var (messages, setMessages) = UseReducer<List<ChatMsg>>(new List<ChatMsg>());
        var (input, setInput) = UseState(string.Empty);
        var (streaming, setStreaming) = UseState(false);
        var (diff, setDiff) = UseState<IReadOnlyList<DiffLine>?>(null);
        var source = UseRef<(int Start, int End, string Text)>(default);
        var instruction = UseRef(string.Empty);

        UseEffect(
            () =>
            {
                Action onEscape = () => Stop();
                EditorBridge.Escape += onEscape;
                return () =>
                {
                    EditorBridge.Escape -= onEscape;
                    _cts?.Cancel();
                };
            },
            Array.Empty<object>());

        void Stop()
        {
            try
            {
                _cts?.Cancel();
            }
            catch
            {
                // 已释放的 CTS 忽略即可。
            }
        }

        void Begin(string replyId, string sourceText, string prompt)
        {
            _ = StreamAsync(replyId, sourceText, prompt, Props.Ai, setMessages, setStreaming);
        }

        void CycleModel()
        {
            var current = Props.Ai;
            if (current.Provider == AiProviderKind.OpenAiCompatible)
            {
                Props.OnAiChanged(current with { Provider = AiProviderKind.Local });
                return;
            }

            var cloud = current with { Provider = AiProviderKind.OpenAiCompatible };
            if (cloud.IsCloudReady)
            {
                Props.OnAiChanged(cloud);
                return;
            }

            Props.OnOpenSettings();
        }

        void Send(string? preset = null)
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

            var prompt = (preset ?? input).Trim();
            if (prompt.Length == 0)
            {
                prompt = "帮我改写这段内容";
            }

            instruction.Current = prompt;

            var replyId = Guid.NewGuid().ToString("N");
            var user = new ChatMsg(Guid.NewGuid().ToString("N"), true, prompt);

            setMessages(list => [.. list, user, new ChatMsg(replyId, false, string.Empty)]);
            setInput(string.Empty);
            setDiff(null);
            Begin(replyId, selected, prompt);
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

            var prompt = messages.LastOrDefault(item => item.IsUser)?.Text ?? instruction.Current;
            if (prompt.Length == 0)
            {
                prompt = "帮我改写这段内容";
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

            Begin(replyId, source.Current.Text, prompt);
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
            ScrollView(Conversation(messages, p, streaming, Send))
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
                            EditorBridge.ReplaceRange(source.Current.End, source.Current.End, reply.Text);
                        }
                    },
                    Retry).Grid(row: 2),
            InputRow(p, input, setInput, () => Send(), Stop, streaming).Grid(row: 3));

        return Prim.CardSurface(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    Header(p, Props.Ai, CycleModel, Props.OnClose).Grid(row: 0),
                    body.Padding(left: 14, top: 10, right: 14, bottom: 12).Grid(row: 1)),
                p,
                p.Panel)
            .OnMount(fe =>
            {
                if (fe is FrameworkElement host)
                {
                    Props.OnHostMount?.Invoke(host);
                }
            });
    }

    private IAiProvider? ResolveProvider(AiSettings settings)
    {
        if (settings.Provider != AiProviderKind.OpenAiCompatible)
        {
            return _local;
        }

        return settings.IsCloudReady ? new OpenAiCompatibleProvider(settings, Http) : null;
    }

    private static string DescribeError(Exception exception)
    {
        var message = exception.Message;
        if (string.IsNullOrWhiteSpace(message))
        {
            message = exception.GetType().Name;
        }

        message = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return message.Length <= 180 ? message : message[..180] + "…";
    }

    private async Task StreamAsync(
        string messageId,
        string sourceText,
        string prompt,
        AiSettings settings,
        Action<Func<List<ChatMsg>, List<ChatMsg>>> setMessages,
        Action<bool> setStreaming)
    {
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;

        setStreaming(true);
        try
        {
            var provider = ResolveProvider(settings);
            if (provider is null)
            {
                setMessages(list => list.Select(item =>
                    item.Id == messageId
                        ? item with { Text = "云端模型配置尚不完整：请在设置中填写服务地址与模型名称（以及需要的 API Key）后再试。" }
                        : item).ToList());
                return;
            }

            await foreach (var chunk in provider.RewriteAsync(sourceText, prompt, cts.Token))
            {
                var piece = chunk;
                setMessages(list => list.Select(item =>
                    item.Id == messageId ? item with { Text = item.Text + piece } : item).ToList());
            }
        }
        catch (OperationCanceledException)
        {
            // 用户中止：保留已生成的文本。
        }
        catch (Exception ex)
        {
            // 提供方失败时不崩溃：把原因写进回复，保留已生成的部分。
            var reason = DescribeError(ex);
            setMessages(list => list.Select(item =>
                item.Id == messageId
                    ? item with
                    {
                        Text = item.Text.Length == 0
                            ? $"（生成失败：{reason}）"
                            : $"{item.Text}\n\n（已中断：{reason}）",
                    }
                    : item).ToList());
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
            }

            cts.Dispose();
            setStreaming(false);
        }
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

    private static List<string> Suggestions => ["润色这一段", "让它更简洁", "扩写并补充细节"];

    /// <summary>悬停底色：比控件常驻底色高一档，浅色用分隔线色、深色用强面板色。</summary>
    private static string HoverFill(Palette p) => p.IsDark ? p.PanelStrong : p.Divider;

    private static Element Header(Palette p, AiSettings ai, Action cycleModel, Action onClose)
    {
        var cloudUnready = ai.Provider == AiProviderKind.OpenAiCompatible && !ai.IsCloudReady;

        return VStack(0,
            Grid(
                    columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    HStack(7,
                            Prim.GlyphIcon(Glyphs.Ai, p, 13, p.Accent),
                            TextBlock("AI 助手")
                                .FontFamily(Fonts.Text)
                                .FontSize(13)
                                .SemiBold()
                                .Foreground(p.TextPrimary)
                                .VCenter())
                        .Grid(column: 0),
                    Border(TextBlock(ai.DisplayName)
                            .FontFamily(Fonts.Text)
                            .FontSize(10)
                            .Foreground(cloudUnready ? p.Warning : p.TextTertiary)
                            .VCenter())
                        .CornerRadius(Metrics.Radius)
                        .Background(p.Hover)
                        .Interactive(hoverFill: HoverFill(p), pressedScale: 0.94f)
                        .Padding(left: 6, top: 2, right: 6, bottom: 2)
                        .HAlign(HorizontalAlignment.Left)
                        .Margin(left: 8, top: 0, right: 0, bottom: 0)
                        .ToolTip(cloudUnready ? "云端模型未配置，点击打开设置" : "点击切换 AI 模型")
                        .Clickable(cycleModel)
                        .AutomationName($"切换 AI 模型，当前{ai.DisplayName}")
                        .Grid(column: 1),
                    Border(Prim.GlyphIcon(Glyphs.Close, p, 11))
                        .Size(24, 24)
                        .CornerRadius(Metrics.Radius)
                        .Background(p.Clear)
                        .Interactive(hoverFill: p.Hover, pressedScale: 0.92f)
                        .ToolTip("关闭 AI 面板")
                        .Clickable(onClose)
                        .AutomationName("关闭 AI 面板")
                        .Grid(column: 2))
                .Padding(left: 14, top: 12, right: 10, bottom: 10),
            Prim.Divider(p, 14));
    }

    private static Element ContextChip(Palette p) =>
        Border(HStack(6,
                Prim.GlyphIcon(Glyphs.Document, p, 10, p.TextTertiary),
                TextBlock($"已读取当前文档 · {EditorBridge.Status.Words:N0} 字")
                    .FontFamily(Fonts.Text)
                    .FontSize(10.5)
                    .Foreground(p.TextSecondary)
                    .VCenter()))
            .CornerRadius(Metrics.Radius)
            .Background(p.Hover)
            .Padding(left: 8, top: 4, right: 8, bottom: 4)
            .HAlign(HorizontalAlignment.Left);

    private static Element Conversation(
        IReadOnlyList<ChatMsg> messages,
        Palette p,
        bool streaming,
        Action<string> sendPreset)
    {
        if (messages.Count == 0)
        {
            var chips = new List<Element>();
            foreach (var suggestion in Suggestions)
            {
                var prompt = suggestion;
                chips.Add(Chip(prompt, p, false, () => sendPreset(prompt)));
            }

            return VStack(10,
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
                    .Foreground(p.TextTertiary),
                HStack(6, chips.ToArray()));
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
                    .CornerRadius(Metrics.Radius)
                    .Background(p.Hover)
                    .Padding(left: 10, top: 8, right: 10, bottom: 8)
                    .HAlign(HorizontalAlignment.Right)
                    .WithKey(message.Id)
                    .OverlayMotion(Edge.Bottom, 200));
                continue;
            }

            var text = message.Text;
            if (isLast && streaming)
            {
                // 生成中占位：还没有任何文本时显示三点，否则在末尾跟一个光标。
                text = text.Length == 0 ? "· · ·" : text + "▍";
            }

            items.Add(TextBlock(text)
                .FontFamily(Fonts.Text)
                .FontSize(12.5)
                .LineHeight(21)
                .TextWrapping(TextWrapping.WrapWholeWords)
                .Foreground(p.TextSecondary)
                .HAlign(HorizontalAlignment.Left)
                .WithKey(message.Id)
                .OverlayMotion(Edge.Bottom, 200));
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
            Chip("重试", p, false, onRetry))
            .PopMotion(160);
    }

    private static Element Chip(string label, Palette p, bool primary, Action onClick) =>
        Border(TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(primary ? p.Accent : p.TextSecondary)
                .Center())
            .CornerRadius(Metrics.Radius)
            .Background(primary ? p.AccentSoft : p.Hover)
            .Interactive(hoverFill: primary ? p.Selection : HoverFill(p), pressedScale: 0.95f)
            .Padding(left: 8, top: 4, right: 8, bottom: 4)
            .Clickable(onClick)
            .AutomationName(label);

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
                    .CornerRadius(Metrics.Radius)
                    .Background(p.PanelStrong)
                    .WithBorder(p.Hairline, 1)
                    .Padding(4),
                HStack(6,
                    Chip("应用改写", p, true, onApply),
                    Chip("取消", p, false, onCancel)))
            .PopMotion(160);
    }

    private static Element InputRow(
        Palette p,
        string input,
        Action<string> setInput,
        Action send,
        Action stop,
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
                        else if (args.Key == VirtualKey.Escape && streaming)
                        {
                            stop();
                            args.Handled = true;
                        }
                    })
                    .Grid(column: 0),
                Border(Prim.GlyphIcon(streaming ? Glyphs.Close : Glyphs.Send, p, 11, p.IsDark ? "#0B1A24" : "#FFFFFF"))
                    .Size(26, 26)
                    .CornerRadius(Metrics.Radius)
                    .Background(streaming ? p.Hover : p.Accent)
                    .Interactive(pressedScale: 0.9f)
                    .ToolTip(streaming ? "中止生成" : "发送")
                    .Margin(left: 8, top: 0, right: 0, bottom: 0)
                    .VAlign(VerticalAlignment.Center)
                    .Clickable(streaming ? stop : send)
                    .AutomationName(streaming ? "中止生成" : "发送")
                    .Grid(column: 1)))
            .CornerRadius(Metrics.Radius)
            .Background(p.PanelStrong)
            .WithBorder(p.Hairline, 1)
            .Padding(6);
}
