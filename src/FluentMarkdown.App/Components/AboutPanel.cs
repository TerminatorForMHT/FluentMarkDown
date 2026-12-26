using System.Reflection;
using System.Runtime.InteropServices;
using FluentMarkdown.App.Theming;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

/// <summary>应用元信息：版本号从程序集元数据读取（由 csproj 的 Version 生成）。</summary>
internal static class AppInfo
{
    public const string ProductName = "Fluent Markdown";

    public const string Tagline = "专注长文写作的 Fluent 风格 Markdown 编辑器";

    public static string Version { get; } = ResolveVersion();

    /// <summary>应用图标文件（.ico，多尺寸，用于窗口 / 任务栏与安装器）。</summary>
    public static string IconIcoPath => Path.Combine(AppContext.BaseDirectory, "Resources", "AppIcon.ico");

    /// <summary>应用图标 PNG（256px，用于界面内展示）。</summary>
    public static string IconPngPath => Path.Combine(AppContext.BaseDirectory, "Resources", "AppIcon.png");

    /// <summary>供 Image 元素使用的本地 file URI；文件缺失时回退到图标名占位。</summary>
    public static string IconPngUri
    {
        get
        {
            try
            {
                var path = IconPngPath;
                if (File.Exists(path))
                {
                    return new Uri(path).AbsoluteUri;
                }
            }
            catch
            {
                // 回退到占位地址。
            }

            return "ms-appx:///Resources/AppIcon.png";
        }
    }

    private static string ResolveVersion()
    {
        var assembly = typeof(AppInfo).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            // 去掉 SDK 可能追加的 "+<源码版本>" 元数据，只展示语义版本号。
            var plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }

        var version = assembly.GetName().Version;
        return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}

internal sealed record AboutPanelProps(Palette P, Action Close);

/// <summary>
/// 关于对话框：居中亚克力卡片（遮罩淡入 + 卡片缩放淡入），
/// 展示产品名、版本号、简介、运行环境与数据目录；Esc、点击遮罩或右上角关闭。
/// </summary>
internal sealed class AboutPanel : Component<AboutPanelProps>
{
    public override Element Render()
    {
        var p = Props.P;
        var version = AppInfo.Version;
        var runtime = $"{RuntimeInformation.FrameworkDescription} · WinUI 3 · Windows App SDK 2.3.1";

        var header = Grid(
            columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Star()],
            Border(Image(AppInfo.IconPngUri)
                    .Size(44, 44)
                    .AccessibilityHidden())
                .Size(44, 44)
                .CornerRadius(Metrics.Radius)
                .Grid(column: 0),
            VStack(3,
                    HStack(8,
                        TextBlock(AppInfo.ProductName)
                            .FontFamily(Fonts.Display)
                            .FontSize(16)
                            .SemiBold()
                            .Foreground(p.TextPrimary)
                            .VCenter(),
                        Border(TextBlock($"v{version}")
                                .FontFamily(Fonts.Code)
                                .FontSize(10.5)
                                .Foreground(p.Accent)
                                .VCenter())
                            .CornerRadius(Metrics.Radius)
                            .Background(p.AccentSoft)
                            .Padding(left: 7, top: 2, right: 7, bottom: 2)
                            .VAlign(VerticalAlignment.Center)
                            .AutomationName($"版本 {version}")),
                    TextBlock(AppInfo.Tagline)
                        .FontFamily(Fonts.Text)
                        .FontSize(11.5)
                        .Foreground(p.TextSecondary))
                .VAlign(VerticalAlignment.Center)
                .Margin(left: 12, top: 0, right: 8, bottom: 0)
                .Grid(column: 1),
            Border(Prim.GlyphIcon(Glyphs.Close, p, 9, p.TextTertiary))
                .Size(24, 24)
                .CornerRadius(Metrics.Radius)
                .Background(p.Clear)
                .Interactive(hoverFill: p.Hover, pressedScale: 0.92f)
                .Clickable(Props.Close)
                .AutomationName("关闭关于")
                .VAlign(VerticalAlignment.Top)
                .Grid(column: 2));

        var description = TextBlock("本地优先的 Markdown 编辑器：实时预览、五套 Fluent 主题、专注与打字机模式，以及可选的 AI 改写助手。文档与配置都只保存在本机。")
            .FontFamily(Fonts.Text)
            .FontSize(12)
            .LineHeight(19)
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(p.TextSecondary);

        var info = VStack(0,
            InfoRow("版本号", version, p),
            InfoRow("运行环境", runtime, p),
            InfoRow("预览引擎", "Markdig · WebView2", p),
            InfoRow("配置目录", "%LOCALAPPDATA%\\FluentMarkdown", p, code: true));

        var footer = TextBlock($"© {DateTime.Now.Year} {AppInfo.ProductName} · 数据仅保存在本机")
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .Foreground(p.TextTertiary);

        var card = Border(VStack(14,
                header,
                description,
                Prim.Divider(p, 0),
                info,
                Prim.Divider(p, 0),
                footer))
            .Width(440)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 20, top: 18, right: 20, bottom: 16);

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
                .VAlign(VerticalAlignment.Center)
                .PopMotion(180)
                .Grid(row: 0, column: 0));
    }

    private static Element InfoRow(string label, string value, Palette p, bool code = false) =>
        Grid(
                columns: [GridSize.Px(84), GridSize.Star()],
                rows: [GridSize.Auto],
                TextBlock(label)
                    .FontFamily(Fonts.Text)
                    .FontSize(11.5)
                    .Foreground(p.TextSecondary)
                    .VCenter()
                    .Grid(column: 0),
                TextBlock(value)
                    .FontFamily(code ? Fonts.Code : Fonts.Text)
                    .FontSize(code ? 10.5 : 11.5)
                    .Foreground(p.TextPrimary)
                    .TextWrapping(TextWrapping.Wrap)
                    .VCenter()
                    .Grid(column: 1))
            .Padding(left: 2, top: 5, right: 2, bottom: 5);
}
