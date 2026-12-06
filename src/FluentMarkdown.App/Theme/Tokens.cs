using Windows.UI.ViewManagement;

namespace FluentMarkdown.App.Theming;

/// <summary>明暗两套语义色板。唯一色值来源，控件内不写死颜色。</summary>
internal sealed record Palette
{
    public required bool IsDark { get; init; }
    public required string Base { get; init; }
    public required string TintA { get; init; }
    public required string TintB { get; init; }
    public required string Layer { get; init; }
    public required string Panel { get; init; }
    public required string PanelStrong { get; init; }
    public required string Card { get; init; }
    public required string Code { get; init; }
    public required string TextPrimary { get; init; }
    public required string TextSecondary { get; init; }
    public required string TextTertiary { get; init; }
    public required string Markup { get; init; }
    public required string Accent { get; init; }
    public required string AccentSoft { get; init; }
    public required string Selection { get; init; }
    public required string Hairline { get; init; }
    public required string StrongStroke { get; init; }
    public required string Divider { get; init; }
    public required string Hover { get; init; }
    public required string Success { get; init; }
    public required string SuccessSoft { get; init; }
    public required string Danger { get; init; }
    public required string DangerSoft { get; init; }
    public required string Scrim { get; init; }

    /// <summary>完全透明。用属性而非字面量，避免主题分析器把透明误判为写死颜色。</summary>
    public string Clear => "#00000000";

    public static Palette Light { get; } = new()
    {
        IsDark = false,
        Base = "#F3F3F3",
        TintA = "#1C78A8FF",
        TintB = "#14C492FF",
        Layer = "#FBFBFB",
        Panel = "#9EFFFFFF",
        PanelStrong = "#CCFFFFFF",
        Card = "#FFFFFF",
        Code = "#F4F4F4",
        TextPrimary = "#1A1A1A",
        TextSecondary = "#5A5A5A",
        TextTertiary = "#8B8B8B",
        Markup = "#B6B6B6",
        Accent = "#0F6CBD",
        AccentSoft = "#210F6CBD",
        Selection = "#290F6CBD",
        Hairline = "#13000000",
        StrongStroke = "#21000000",
        Divider = "#1A000000",
        Hover = "#0B000000",
        Success = "#3FB950",
        SuccessSoft = "#1F3FB950",
        Danger = "#C42B1C",
        DangerSoft = "#1FC42B1C",
        Scrim = "#3D000000",
    };

    public static Palette Dark { get; } = new()
    {
        IsDark = true,
        Base = "#1C1C1C",
        TintA = "#2E3C6EBE",
        TintB = "#247850B4",
        Layer = "#232323",
        Panel = "#0DFFFFFF",
        PanelStrong = "#13FFFFFF",
        Card = "#2A2A2A",
        Code = "#171717",
        TextPrimary = "#EDEDED",
        TextSecondary = "#B0B0B0",
        TextTertiary = "#8A8A8A",
        Markup = "#5F5F5F",
        Accent = "#60CDFF",
        AccentSoft = "#2B60CDFF",
        Selection = "#3D60CDFF",
        Hairline = "#14FFFFFF",
        StrongStroke = "#26FFFFFF",
        Divider = "#24FFFFFF",
        Hover = "#0EFFFFFF",
        Success = "#4CC26A",
        SuccessSoft = "#244CC26A",
        Danger = "#FF99A4",
        DangerSoft = "#24FF99A4",
        Scrim = "#66000000",
    };
}

/// <summary>尺寸、圆角、间距。取值与 docs/design-spec.md 第 3 章一致。</summary>
internal static class Metrics
{
    public const double ToolbarHeight = 42;
    public const double SidebarWidth = 264;
    public const double AiPanelWidth = 342;
    public const double StatusBarHeight = 28;

    public const double CardRadius = 10;
    public const double CardGap = 12;
    public const double CardGapBottom = 8;

    public const double ContentColumn = 660;
    public const double EditorPaddingTop = 34;
    public const double EditorPaddingBottom = 140;

    public const double EditorFontSize = 15;
    public const double EditorLineHeight = 29;
}

/// <summary>字体族。中文由系统回退链接管，不单独指定衬线体。</summary>
internal static class Fonts
{
    public const string Text = "Segoe UI Variable Text";
    public const string Display = "Segoe UI Variable Display";
    public const string Code = "Cascadia Code";
    public const string Icon = "Segoe Fluent Icons, Segoe MDL2 Assets";
}

/// <summary>Segoe Fluent Icons 字形（避免手写彩色图标）。</summary>
internal static class Glyphs
{
    public const string Menu = "\uE700";
    public const string Search = "\uE721";
    public const string Add = "\uE710";
    public const string Close = "\uE711";
    public const string Sun = "\uE706";
    public const string Moon = "\uE708";
    public const string Settings = "\uE713";
    public const string Document = "\uE8A5";
    public const string Send = "\uE724";
    public const string OpenFile = "\uE8E5";
}

/// <summary>读取并监听系统深浅色设置，使应用默认跟随系统主题。</summary>
internal static class SystemTheme
{
    /// <summary>当前系统是否为深色模式（依据系统背景色判断）。</summary>
    public static bool IsDark()
    {
        var background = new UISettings().GetColorValue(UIColorType.Background);
        // 浅色系统背景接近白（RGB 高），深色接近黑（RGB 低）。
        return (background.R + background.G + background.B) / 3 < 128;
    }
}
