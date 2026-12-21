using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

internal sealed record SettingsPanelProps(
    Palette P,
    string CurrentThemeId,
    string ColorMode,
    AiSettings Ai,
    bool Typewriter,
    Action<string> SelectTheme,
    Action<string> SelectColorMode,
    Action<AiSettings> SaveAi,
    Action ToggleTypewriter,
    Action Close);

/// <summary>
/// 设置浮层：由侧栏底部“设置”入口展开的卡片，分为外观 / AI 助手 / 编辑器三组。
/// 主题同时作用于界面与预览；AI 的显示开关与接入配置每次修改都会立即写入本地 ai.json；
/// 只有显示开关打开且配置就绪（本地模型，或云端地址与模型名称有效）时，AI 助手才会出现在界面中。
/// </summary>
internal sealed class SettingsPanel : Component<SettingsPanelProps>
{
    public override Element Render()
    {
        var p = Props.P;
        var (provider, setProvider) = UseState(Props.Ai.Provider);
        var (showAssistant, setShowAssistant) = UseState(Props.Ai.ShowAssistant);
        var (endpoint, setEndpoint) = UseState(
            string.IsNullOrWhiteSpace(Props.Ai.Endpoint) ? AiSettings.DefaultEndpoint : Props.Ai.Endpoint);
        var (model, setModel) = UseState(Props.Ai.Model ?? string.Empty);
        var (apiKey, setApiKey) = UseState(Props.Ai.ApiKey ?? string.Empty);
        var (hoverKey, setHoverKey) = UseState<string?>(null);

        void Save(
            AiProviderKind nextProvider,
            bool nextShow,
            string nextEndpoint,
            string nextModel,
            string nextKey)
        {
            Props.SaveAi(Props.Ai with
            {
                Provider = nextProvider,
                ShowAssistant = nextShow,
                Endpoint = nextEndpoint,
                Model = nextModel,
                ApiKey = nextKey,
            });
        }

        var rows = new List<Element>();
        foreach (var theme in Themes.All)
        {
            var selected = string.Equals(theme.Id, Props.CurrentThemeId, StringComparison.OrdinalIgnoreCase);
            var key = "theme:" + theme.Id;
            rows.Add(ThemeRow(
                    theme,
                    selected,
                    p,
                    hoverKey == key,
                    () => setHoverKey(key),
                    () => setHoverKey(null),
                    () => Props.SelectTheme(theme.Id))
                .WithKey(theme.Id));
        }

        var header = Grid(
            columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Star()],
            Border(Prim.GlyphIcon(Glyphs.Settings, p, 13, p.Accent))
                .Size(28, 28)
                .CornerRadius(Metrics.Radius)
                .Background(p.AccentSoft)
                .Grid(column: 0),
            VStack(1,
                    TextBlock("设置")
                        .FontFamily(Fonts.Text)
                        .FontSize(13.5)
                        .SemiBold()
                        .Foreground(p.TextPrimary),
                    TextBlock("外观 · AI 助手 · 编辑器")
                        .FontFamily(Fonts.Text)
                        .FontSize(10.5)
                        .Foreground(p.TextTertiary))
                .VAlign(VerticalAlignment.Center)
                .Margin(left: 10, top: 0, right: 8, bottom: 0)
                .Grid(column: 1),
            Border(Prim.GlyphIcon(Glyphs.Close, p, 9, p.TextTertiary))
                .Size(24, 24)
                .CornerRadius(Metrics.Radius)
                .Background(p.Clear)
                .Interactive(hoverFill: p.Hover, pressedScale: 0.92f)
                .Clickable(Props.Close)
                .AutomationName("关闭设置")
                .Grid(column: 2));

        var colorModes = new[] { "跟随系统", "浅色", "深色" };
        var colorModeKeys = new[] { "system", "light", "dark" };
        var colorIndex = Props.ColorMode switch
        {
            "light" => 1,
            "dark" => 2,
            _ => 0,
        };

        var appearance = VStack(8,
            SectionLabel("外观", p),
            VStack(3, rows.ToArray()),
            TextBlock("明暗模式")
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(p.TextSecondary)
                .Margin(left: 2, top: 4, right: 0, bottom: 0),
            Component<Segmented, SegmentedProps>(new SegmentedProps(
                    p,
                    colorModes,
                    colorIndex,
                    index => Props.SelectColorMode(colorModeKeys[index]),
                    AutomationFor: index => index == colorIndex
                        ? $"明暗模式：{colorModes[index]}，当前使用"
                        : $"切换到{colorModes[index]}",
                    FontSize: 11.5,
                    HorizontalPadding: 12,
                    Bold: true,
                    ActiveText: p.Accent,
                    IndicatorFill: p.AccentSoft,
                    IndicatorBorder: p.Clear))
                .HAlign(HorizontalAlignment.Left)
                .WithKey("color-mode"),
            Footnote("跟随系统时随 Windows 深浅色设置自动切换；选定浅色或深色后固定为该明暗。主题同时作用于界面与 Markdown 预览。", p));

        var cloud = provider == AiProviderKind.OpenAiCompatible;
        var draft = Props.Ai with
        {
            Provider = provider,
            ShowAssistant = showAssistant,
            Endpoint = endpoint,
            Model = model,
            ApiKey = apiKey,
        };
        var cloudReady = draft.IsCloudReady;
        var ready = draft.IsAssistantReady;
        var visible = draft.IsAssistantVisible;
        var incomplete = showAssistant && !ready;
        var aiDescription = incomplete
            ? "已开启，但云端配置还不完整：填写服务地址与模型名称后才会显示在界面中"
            : visible
                ? $"已开启 · {(cloud ? $"{model.Trim()} 已就绪" : "本地模型已就绪")}，正在工具栏、格式条与命令面板中显示"
                : "已关闭 · 打开并配置就绪后，才会在工具栏、格式条与命令面板中显示";

        var aiChildren = new List<Element>
        {
            SectionLabel("AI 助手", p).WithKey("ai-label"),
            ToggleRow(
                    "显示 AI 助手",
                    aiDescription,
                    incomplete,
                    showAssistant,
                    p,
                    "显示 AI 助手",
                    hoverKey == "toggle:ai",
                    () => setHoverKey("toggle:ai"),
                    () => setHoverKey(null),
                    () =>
                    {
                        var next = !showAssistant;
                        setShowAssistant(next);
                        Save(provider, next, endpoint, model, apiKey);
                    })
                .WithKey("ai-show"),
            TextBlock("接入方式")
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(p.TextSecondary)
                .Margin(left: 2, top: 2, right: 0, bottom: 0)
                .WithKey("ai-provider-label"),
            Component<Segmented, SegmentedProps>(new SegmentedProps(
                    p,
                    ["本地模型", "云端模型"],
                    cloud ? 1 : 0,
                    index =>
                    {
                        var next = index == 0 ? AiProviderKind.Local : AiProviderKind.OpenAiCompatible;
                        if (provider == next)
                        {
                            return;
                        }

                        setProvider(next);
                        Save(next, showAssistant, endpoint, model, apiKey);
                    },
                    AutomationFor: index => index == (cloud ? 1 : 0)
                        ? $"AI 提供方：{(index == 0 ? "本地模型" : "云端模型")}，当前使用"
                        : $"切换到{(index == 0 ? "本地模型" : "云端模型")}",
                    FontSize: 11.5,
                    HorizontalPadding: 12,
                    Bold: true,
                    ActiveText: p.Accent,
                    IndicatorFill: p.AccentSoft,
                    IndicatorBorder: p.Clear))
                .HAlign(HorizontalAlignment.Left)
                .WithKey("ai-providers"),
        };

        if (cloud)
        {
            aiChildren.Add(Field("服务地址", p,
                TextBox(endpoint, value =>
                        {
                            setEndpoint(value);
                            Save(provider, showAssistant, value, model, apiKey);
                        })
                    .PlaceholderText(AiSettings.DefaultEndpoint)
                    .AutomationName("AI 服务地址")
                    .FontSize(11.5)
                    .Foreground(p.TextPrimary)
                    .Background(p.Hover)
                    .BorderThickness(0)
                    .CornerRadius(Metrics.Radius)
                    .Padding(left: 10, top: 6, right: 10, bottom: 6)
                    .OnMount(tb => tb.UseSystemFocusVisuals = false))
            .WithKey("ai-endpoint")
            .OverlayMotion(Edge.Top, 180));

            aiChildren.Add(Field("模型名称", p,
                TextBox(model, value =>
                        {
                            setModel(value);
                            Save(provider, showAssistant, endpoint, value, apiKey);
                        })
                    .PlaceholderText("例如 gpt-4o-mini、deepseek-chat")
                    .AutomationName("AI 模型名称")
                    .FontSize(11.5)
                    .Foreground(p.TextPrimary)
                    .Background(p.Hover)
                    .BorderThickness(0)
                    .CornerRadius(Metrics.Radius)
                    .Padding(left: 10, top: 6, right: 10, bottom: 6)
                    .OnMount(tb => tb.UseSystemFocusVisuals = false))
            .WithKey("ai-model")
            .OverlayMotion(Edge.Top, 180));

            aiChildren.Add(Field("API Key", p,
                PasswordBox(apiKey, value =>
                        {
                            setApiKey(value);
                            Save(provider, showAssistant, endpoint, model, value);
                        }, "可选；本地或自建服务可留空")
                    .AutomationName("AI API Key")
                    .FontSize(11.5)
                    .Foreground(p.TextPrimary)
                    .Background(p.Hover)
                    .BorderThickness(0)
                    .CornerRadius(Metrics.Radius)
                    .Padding(left: 10, top: 6, right: 10, bottom: 6)
                    .OnMount(box => box.UseSystemFocusVisuals = false))
            .WithKey("ai-key")
            .OverlayMotion(Edge.Top, 180));
        }

        aiChildren.Add(TextBlock(cloud
                ? cloudReady
                    ? $"已就绪：请求将发送到 {endpoint.Trim()}（模型 {model.Trim()}）"
                    : "填写有效的 http(s) 服务地址与模型名称后才会显示 AI 助手"
                : "本地演示模型，离线可用，不发送任何内容。")
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .LineHeight(16)
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(cloud ? (cloudReady ? p.Success : p.Warning) : p.TextTertiary)
            .Margin(left: 2, top: 2, right: 2, bottom: 0)
            .WithKey("ai-status"));

        if (cloud)
        {
            aiChildren.Add(Footnote("API Key 仅保存在本机的 ai.json，并且只会随发往该服务地址的请求携带。", p)
                .WithKey("ai-footnote")
                .OverlayMotion(Edge.Top, 180));
        }

        var editor = VStack(8,
            SectionLabel("编辑器", p),
            ToggleRow(
                "打字机模式",
                Props.Typewriter
                    ? "已开启 · 输入时光标行保持在编辑区中部"
                    : "已关闭 · 输入时视图随光标自然滚动",
                false,
                Props.Typewriter,
                p,
                "打字机模式",
                hoverKey == "toggle:typewriter",
                () => setHoverKey("toggle:typewriter"),
                () => setHoverKey(null),
                Props.ToggleTypewriter),
            Footnote("专注模式下会自动启用打字机效果，退出专注模式后恢复此开关。", p));

        var content = VStack(14,
            appearance,
            Prim.Divider(p, 0),
            VStack(8, aiChildren.ToArray()),
            Prim.Divider(p, 0),
            editor);

        var card = Border(VStack(12,
                header,
                ScrollView(content)
                    .MaxHeight(600)
                    .Padding(left: 0, top: 0, right: 2, bottom: 0)))
            .Width(360)
            .CornerRadius(Metrics.Radius)
            .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
            .WithBorder(p.StrongStroke, 1)
            .Padding(left: 14, top: 12, right: 14, bottom: 14);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            Border(Empty())
                .Background(p.Clear)
                .Clickable(Props.Close)
                .Grid(row: 0, column: 0),
            card
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Top)
                .Margin(left: 0, top: 54, right: 124, bottom: 12)
                .OverlayMotion(Edge.Top, 200)
                .Grid(row: 0, column: 0));
    }

    private static Element ToggleRow(
        string title,
        string description,
        bool warning,
        bool isOn,
        Palette p,
        string automationName,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut,
        Action onToggle) =>
        Border(Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                VStack(2,
                        TextBlock(title)
                            .FontFamily(Fonts.Text)
                            .FontSize(12.5)
                            .SemiBold()
                            .Foreground(p.TextPrimary),
                        TextBlock(description)
                            .FontFamily(Fonts.Text)
                            .FontSize(10.5)
                            .LineHeight(15)
                            .TextWrapping(TextWrapping.Wrap)
                            .Foreground(warning ? p.Warning : p.TextTertiary))
                    .VAlign(VerticalAlignment.Center)
                    .Margin(left: 2, top: 0, right: 10, bottom: 0)
                    .Grid(column: 0),
                Component<Switch, SwitchProps>(new SwitchProps(
                        p,
                        isOn,
                        onToggle,
                        automationName + (isOn ? "，已开启" : "，已关闭")))
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 1)))
            .MinHeight(52)
            .CornerRadius(Metrics.Radius)
            .Background(hovered ? p.Hover : p.Clear)
            .Interactive(pressedScale: null, pressedOpacity: 0.9f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Padding(left: 8, top: 7, right: 10, bottom: 7)
            .Clickable(onToggle);

    private static Element SectionLabel(string text, Palette p) =>
        TextBlock(text)
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .SemiBold()
            .Foreground(p.TextSecondary)
            .Margin(left: 2, top: 0, right: 0, bottom: 0);

    private static Element Footnote(string text, Palette p) =>
        TextBlock(text)
            .FontFamily(Fonts.Text)
            .FontSize(10.5)
            .LineHeight(16)
            .TextWrapping(TextWrapping.WrapWholeWords)
            .Foreground(p.TextTertiary)
            .Margin(left: 2, top: 2, right: 2, bottom: 0);

    private static Element Field(string label, Palette p, Element input) =>
        VStack(4,
            TextBlock(label)
                .FontFamily(Fonts.Text)
                .FontSize(10.5)
                .Foreground(p.TextSecondary)
                .Margin(left: 2, top: 0, right: 0, bottom: 0),
            input);

    private static Element ThemeRow(
        ThemeDefinition theme,
        bool selected,
        Palette p,
        bool hovered,
        Action onHoverIn,
        Action onHoverOut,
        Action onClick) =>
        Border(Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Star()],
                ThemeSwatch(theme, p)
                    .Grid(column: 0),
                VStack(1,
                        TextBlock(theme.Name)
                            .FontFamily(Fonts.Text)
                            .FontSize(12.5)
                            .SemiBold()
                            .Foreground(p.TextPrimary),
                        TextBlock(theme.Description)
                            .FontFamily(Fonts.Text)
                            .FontSize(10.5)
                            .Foreground(p.TextTertiary))
                    .Margin(left: 10, top: 0, right: 8, bottom: 0)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 1),
                selected ? Prim.GlyphIcon(Glyphs.Check, p, 11, p.Accent).Grid(column: 2) : null))
            .Height(46)
            .CornerRadius(Metrics.Radius)
            .Background(selected ? p.AccentSoft : hovered ? p.Hover : p.Clear)
            .Interactive(pressedScale: null, pressedOpacity: 0.86f)
            .OnPointerEntered((_, _) => onHoverIn())
            .OnPointerExited((_, _) => onHoverOut())
            .Padding(left: 7, top: 0, right: 9, bottom: 0)
            .Clickable(onClick)
            .AutomationName(selected ? $"{theme.Name}主题，当前使用" : $"切换到{theme.Name}主题");

    /// <summary>主题色块：左浅右深两张小卡片 + 各自强调色描边，底色为浅色主题的窗口基色。</summary>
    private static Element ThemeSwatch(ThemeDefinition theme, Palette p) =>
        Border(HStack(4,
                Border(Empty())
                    .Width(12)
                    .Height(20)
                    .CornerRadius(Metrics.Radius)
                    .Background(theme.Light.Card)
                    .WithBorder(theme.Light.Accent, 1),
                Border(Empty())
                    .Width(12)
                    .Height(20)
                    .CornerRadius(Metrics.Radius)
                    .Background(theme.Dark.Card)
                    .WithBorder(theme.Dark.Accent, 1)))
            .CornerRadius(Metrics.Radius)
            .Background(theme.Light.Base)
            .WithBorder(p.Hairline, 1)
            .Padding(4);
}
