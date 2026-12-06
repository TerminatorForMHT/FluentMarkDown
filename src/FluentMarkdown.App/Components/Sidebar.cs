using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record SidebarProps(
    Palette P,
    SidebarSection Section,
    Action<SidebarSection> SetSection,
    bool Dark,
    Action ToggleTheme);

/// <summary>侧栏：不做卡片，直接坐在 Mica 上，与标题栏 / 状态栏连续。</summary>
internal sealed class Sidebar : Component<SidebarProps>
{
    public override Element Render()
    {
        var p = Props.P;
        var (tick, bump) = UseReducer(0);
        _ = tick;

        UseEffect(
            () =>
            {
                Action handler = () => bump(value => value + 1);
                DocumentSession.Changed += handler;
                EditorBridge.StatusChanged += handler;

                return () =>
                {
                    DocumentSession.Changed -= handler;
                    EditorBridge.StatusChanged -= handler;
                };
            },
            Array.Empty<object>());

        Element body = Props.Section == SidebarSection.Files
            ? FileList(p)
            : OutlineList(p);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            Segment(p, Props.Section, Props.SetSection).Grid(row: 0),
            ScrollView(body).Grid(row: 1),
            Footer(p, Props.Dark, Props.ToggleTheme).Grid(row: 2));
    }

    private static Element Segment(Palette p, SidebarSection section, Action<SidebarSection> setSection) =>
        Border(Grid(
                columns: [GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto],
                SegmentItem("文件", p, section == SidebarSection.Files, () => setSection(SidebarSection.Files)).Grid(column: 0),
                SegmentItem("大纲", p, section == SidebarSection.Outline, () => setSection(SidebarSection.Outline)).Grid(column: 1)))
            .Height(30)
            .CornerRadius(7)
            .Background(p.Hover)
            .Padding(2)
            .Margin(left: 8, top: 10, right: 8, bottom: 8);

    private static Element SegmentItem(string label, Palette p, bool active, Action onClick) =>
        Border(TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(11.5)
                .Foreground(active ? p.TextPrimary : p.TextSecondary)
                .Center())
            .Height(26)
            .CornerRadius(5)
            .Background(active ? p.PanelStrong : p.Clear)
            .WithBorder(active ? p.Hairline : p.Clear, 1)
            .Clickable(onClick);

    private static Element FileList(Palette p)
    {
        var items = new List<Element>
        {
            TextBlock("工作区")
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(p.TextTertiary)
                .Margin(left: 12, top: 4, right: 12, bottom: 6),
        };

        foreach (var tab in DocumentSession.Tabs)
        {
            var active = ReferenceEquals(tab, DocumentSession.Active);
            items.Add(FileItem(tab, active, p));
        }

        items.Add(OpenFileItem(p));

        return VStack(0, items.ToArray()).Padding(left: 6, top: 0, right: 6, bottom: 8);
    }

    private static Element FileItem(DocumentTab tab, bool active, Palette p) =>
        Border(Grid(
                columns: [GridSize.Px(3), GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                Border(Empty())
                    .Width(2.5)
                    .Height(14)
                    .CornerRadius(1.25)
                    .Background(active ? p.Accent : p.Clear)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                Prim.GlyphIcon(Glyphs.Document, p, 12, active ? p.Accent : p.TextTertiary)
                    .Margin(left: 4, top: 0, right: 7, bottom: 0)
                    .Grid(column: 1),
                TextBlock(tab.Title)
                    .FontFamily(Fonts.Text)
                    .FontSize(12.5)
                    .Foreground(active ? p.TextPrimary : p.TextSecondary)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2),
                tab.IsDirty ? DirtyDot(p).Grid(column: 3) : null))
            .Height(30)
            .CornerRadius(6)
            .Background(active ? p.AccentSoft : p.Clear)
            .Padding(left: 4, top: 0, right: 8, bottom: 0)
            .Clickable(() => DocumentSession.Activate(tab.Id));

    private static Element DirtyDot(Palette p) =>
        Border(Empty())
            .Size(5, 5)
            .CornerRadius(2.5)
            .Background(p.Accent)
            .VAlign(VerticalAlignment.Center);

    private static Element OpenFileItem(Palette p) =>
        Border(HStack(7,
                Prim.GlyphIcon(Glyphs.OpenFile, p, 12, p.TextTertiary),
                TextBlock("打开文件…")
                    .FontFamily(Fonts.Text)
                    .FontSize(12)
                    .Foreground(p.TextTertiary)
                    .VCenter()))
            .Height(30)
            .CornerRadius(6)
            .Background(p.Clear)
            .Padding(left: 10, top: 0, right: 8, bottom: 0)
            .Margin(top: 4)
            .Clickable(() => _ = DocumentSession.OpenAsync());

    private static Element OutlineList(Palette p)
    {
        var headings = Headings(DocumentSession.ActiveText);
        var caretLine = EditorBridge.Status.Line - 1;

        var items = new List<Element>();

        if (headings.Count == 0)
        {
            items.Add(TextBlock("当前文档没有标题")
                .FontFamily(Fonts.Text)
                .FontSize(11.5)
                .Foreground(p.TextTertiary)
                .Margin(left: 12, top: 8, right: 12, bottom: 8));
        }
        else
        {
            var activeIndex = -1;
            for (var i = 0; i < headings.Count; i++)
            {
                if (headings[i].Line <= caretLine)
                {
                    activeIndex = i;
                }
            }

            for (var i = 0; i < headings.Count; i++)
            {
                var item = headings[i];
                var active = i == activeIndex;
                items.Add(Border(TextBlock(item.Text)
                        .FontFamily(Fonts.Text)
                        .FontSize(item.Depth == 0 ? 12.5 : 12)
                        .SemiBold()
                        .Foreground(active ? p.Accent : item.Depth == 0 ? p.TextPrimary : p.TextSecondary)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .VCenter())
                    .Height(30)
                    .CornerRadius(6)
                    .Background(active ? p.AccentSoft : p.Clear)
                    .Padding(left: 10 + item.Depth * 12, top: 0, right: 8, bottom: 0)
                    .Clickable(() => EditorBridge.GoToLine(item.Line)));
            }
        }

        return VStack(0, items.ToArray()).Padding(left: 6, top: 0, right: 6, bottom: 8);
    }

    private static List<(string Text, int Line, int Depth)> Headings(string text)
    {
        var result = new List<(string, int, int)>();
        var lines = text.Replace("\r\n", "\n").Split('\n');

        for (var i = 0; i < lines.Length && result.Count < 60; i++)
        {
            var trimmed = lines[i].TrimStart();
            var hashes = 0;
            while (hashes < trimmed.Length && hashes < 6 && trimmed[hashes] == '#')
            {
                hashes++;
            }

            if (hashes > 0 && hashes < trimmed.Length && trimmed[hashes] == ' ')
            {
                result.Add((trimmed[(hashes + 1)..].Trim(), i, hashes - 1));
            }
        }

        return result;
    }

    private static Element Footer(Palette p, bool dark, Action toggleTheme) =>
        VStack(0,
            Prim.Divider(p, 10),
            // 纯本地单机等写作工具，不登录账户，因此去掉头像与用户名，仅保留明暗切换。
            Border(Prim.GlyphIcon(dark ? Glyphs.Sun : Glyphs.Moon, p, 13))
                .Size(26, 26)
                .CornerRadius(6)
                .Background(p.Clear)
                .Clickable(toggleTheme)
                .HAlign(HorizontalAlignment.Right)
                .Margin(left: 12, top: 8, right: 10, bottom: 10));
}
