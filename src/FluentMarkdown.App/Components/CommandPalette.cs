using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Theming;
using FluentMarkdown.App.Hosting;
using FluentMarkdown.Core;

internal enum PaletteMode
{
    Closed,
    Commands,
    Files,
}

internal sealed record PaletteCommand(string Group, string Label, string Hint, string Glyph, Action Execute);

internal sealed record CommandPaletteProps(
    Palette P,
    PaletteMode Mode,
    IReadOnlyList<PaletteCommand> Commands,
    Action Close);

/// <summary>命令面板 / 快速打开：遮罩 + 居上 620px 卡片，输入即过滤，↑↓/Enter/Esc 操作。
/// Commands 模式按关键词过滤命令；Files 模式用模糊匹配按名称快速打开文件。</summary>
internal sealed class CommandPalette : Component<CommandPaletteProps>
{
    public override Element Render()
    {
        var p = Props.P;
        var (query, setQuery) = UseState(string.Empty);
        var (index, setIndex) = UseState(0);
        var (hoverKey, setHoverKey) = UseState<string?>(null);

        var matched = Filter(query);
        var selected = matched.Count == 0 ? 0 : Math.Clamp(index, 0, matched.Count - 1);
        var isFileMode = Props.Mode == PaletteMode.Files;

        // 切换模式时清空查询，避免把命令关键词带到文件列表里过滤。
        UseEffect(
            () =>
            {
                setQuery(string.Empty);
                setIndex(0);
                setHoverKey(null);
            },
            Props.Mode);

        void Run(PaletteCommand command)
        {
            Props.Close();
            command.Execute();
        }

        void OnKeyDown(object sender, KeyRoutedEventArgs args)
        {
            switch (args.Key)
            {
                case Windows.System.VirtualKey.Down:
                    setIndex(Math.Clamp(selected + 1, 0, Math.Max(0, matched.Count - 1)));
                    args.Handled = true;
                    break;
                case Windows.System.VirtualKey.Up:
                    setIndex(Math.Clamp(selected - 1, 0, Math.Max(0, matched.Count - 1)));
                    args.Handled = true;
                    break;
                case Windows.System.VirtualKey.Enter:
                    if (matched.Count > 0)
                    {
                        Run(matched[selected]);
                    }

                    args.Handled = true;
                    break;
                case Windows.System.VirtualKey.Escape:
                    Props.Close();
                    args.Handled = true;
                    break;
            }
        }

        var rows = new List<Element>();
        string? group = null;
        for (var i = 0; i < matched.Count; i++)
        {
            var command = matched[i];
            if (command.Group != group)
            {
                group = command.Group;
                rows.Add(GroupHeader(group, p).WithKey("group:" + group));
            }

            var rowKey = "cmd:" + i + ":" + command.Group + ":" + command.Label;
            rows.Add(ResultRow(
                    command,
                    i == selected,
                    p,
                    hoverKey == rowKey,
                    () => setHoverKey(rowKey),
                    () => setHoverKey(null),
                    () => Run(command))
                .WithKey(rowKey));
        }

        if (rows.Count == 0)
        {
            rows.Add(TextBlock(isFileMode ? "没有匹配的文件" : "未找到命令，试试「视图」「文件」等关键词")
                .FontFamily(Fonts.Text)
                .FontSize(12)
                .Foreground(p.TextTertiary)
                .Margin(left: 14, top: 14, right: 14, bottom: 14)
                .WithKey("empty"));
        }

        var card = Border(
                VStack(0,
                    Border(
                            TextBox(query, value =>
                                {
                                    setQuery(value);
                                    setIndex(0);
                                })
                                .PlaceholderText(isFileMode ? "按名称快速打开文件…" : "搜索文件或运行命令")
                                .AutomationName(isFileMode ? "快速打开文件搜索" : "命令面板搜索")
                                .FontSize(14)
                                .OnKeyDown(OnKeyDown)
                                .OnMount(box =>
                                {
                                    box.UseSystemFocusVisuals = false;
                                    box.DispatcherQueue.TryEnqueue(
                                        () => box.Focus(FocusState.Programmatic));
                                })
                                .Foreground(p.TextPrimary)
                                .BorderThickness(0)
                                .Background(Theme.Ref("SubtleFillColorTransparentBrush"))
                                .Padding(left: 14, top: 13, right: 14, bottom: 13))
                        .WithBorder(p.Clear, 1),
                    Prim.Divider(p, 12),
                    ScrollView(VStack(2, rows.ToArray()))
                        .MaxHeight(366)
                        .Padding(left: 6, top: 6, right: 6, bottom: 6),
                    Prim.Divider(p, 12),
                    HStack(8,
                            HintText("↑↓", "选择", p),
                            HintText("Enter", isFileMode ? "打开" : "执行", p),
                            HintText("Esc", "关闭", p))
                        .Padding(left: 14, top: 8, right: 14, bottom: 9)))
            .Width(620)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            Border(Empty())
                .Background(p.Scrim)
                .Clickable(Props.Close)
                .FadeMotion(180)
                .Grid(row: 0, column: 0),
            card
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Top)
                .Margin(top: 88)
                .PopMotion(180)
                .Grid(row: 0, column: 0));
    }

    private List<PaletteCommand> Filter(string query)
    {
        if (Props.Mode == PaletteMode.Files)
        {
            // 文件模式：子序列模糊匹配，连续/词首/靠前命中优先。
            return FuzzyMatcher.Filter(Props.Commands, command => command.Label, query, 14);
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return Props.Commands.Take(14).ToList();
        }

        var needle = query.Trim();
        return Props.Commands
            .Where(command =>
                command.Label.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                command.Group.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                command.Hint.Contains(needle, StringComparison.OrdinalIgnoreCase))
            .Take(14)
            .ToList();
    }

    private static Element GroupHeader(string group, Palette p) =>
        TextBlock(group)
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .Foreground(p.TextTertiary)
            .Margin(left: 10, top: 8, right: 10, bottom: 4);

    private static Element ResultRow(
        PaletteCommand command,
        bool selected,
        Palette p,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut,
        Action onClick) =>
        Border(Grid(
                columns: [GridSize.Px(22), GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                Prim.GlyphIcon(command.Glyph, p, 12, selected ? p.Accent : p.TextTertiary)
                    .Grid(column: 0),
                TextBlock(command.Label)
                    .FontFamily(Fonts.Text)
                    .FontSize(12.5)
                    .Foreground(p.TextPrimary)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 1),
                TextBlock(command.Hint)
                    .FontFamily(Fonts.Code)
                    .FontSize(10)
                    .Foreground(p.TextTertiary)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2)))
            .Height(34)
            .CornerRadius(Metrics.Radius)
            .Background(selected ? p.AccentSoft : hovered ? p.Hover : p.Clear)
            .Interactive(pressedScale: null, pressedOpacity: 0.86f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Padding(left: 8, top: 0, right: 10, bottom: 0)
            .Clickable(onClick)
            .AutomationName(command.Label);

    private static Element HintText(string key, string label, Palette p) =>
        HStack(4,
            Border(TextBlock(key)
                    .FontFamily(Fonts.Code)
                    .FontSize(9.5)
                    .Foreground(p.TextTertiary)
                    .Center())
                .CornerRadius(Metrics.Radius)
                .Background(p.Hover)
                .Padding(left: 5, top: 1, right: 5, bottom: 1),
            TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(10)
                .Foreground(p.TextTertiary)
                .VCenter());
}
