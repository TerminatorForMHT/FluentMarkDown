using System.Runtime.InteropServices;
using Windows.UI;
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
    public required string Warning { get; init; }
    public required string WarningSoft { get; init; }
    public required string Danger { get; init; }
    public required string DangerSoft { get; init; }
    public required string Scrim { get; init; }

    /// <summary>光标所在行的淡底色（强调色 5%）。</summary>
    public required string CursorLine { get; init; }

    /// <summary>完全透明。用属性而非字面量，避免主题分析器把透明误判为写死颜色。</summary>
    public string Clear => "#00000000";

    private static Palette? _highContrast;
    private static string _highContrastKey = string.Empty;

    /// <summary>系统高对比度色板：底色/前景/强调色全部取自系统高对比度颜色，正文对比度不低于 7:1。</summary>
    public static Palette HighContrast()
    {
        var ui = new UISettings();
        var background = ui.GetColorValue(UIColorType.Background);
        var foreground = ui.GetColorValue(UIColorType.Foreground);
        var accent = ui.GetColorValue(UIColorType.Accent);
        var accentVariant = ui.GetColorValue(RelativeLuminance(background) < 0.5 ? UIColorType.AccentLight2 : UIColorType.AccentDark2);

        var key = $"{Hex(background)}|{Hex(foreground)}|{Hex(accent)}|{Hex(accentVariant)}";
        if (_highContrast is not null && _highContrastKey == key)
        {
            return _highContrast;
        }

        _highContrastKey = key;
        _highContrast = BuildHighContrast(background, foreground, accent, accentVariant);
        return _highContrast;
    }

    private static Palette BuildHighContrast(Color background, Color foreground, Color accent, Color accentVariant)
    {
        var isDark = RelativeLuminance(background) < 0.5;

        // 强调色优先取与底色对比度更高的候选；不足 7:1 时退回前景色，保证正文/强调文本可读。
        var best = ContrastRatio(accent, background) >= ContrastRatio(accentVariant, background) ? accent : accentVariant;
        if (ContrastRatio(best, background) < 7.0)
        {
            best = foreground;
        }

        var bg = Hex(background);
        var fg = Hex(foreground);
        var accentHex = Hex(best);
        var accentSoft = Mix(background, best, 0.24);
        var selection = Mix(background, best, 0.40);
        var hover = Mix(background, foreground, 0.14);
        var divider = Mix(background, foreground, isDark ? 0.72 : 0.65);
        var cursorLine = Mix(background, best, 0.18);

        return new Palette
        {
            IsDark = isDark,
            Base = bg,
            TintA = "#00000000",
            TintB = "#00000000",
            Layer = bg,
            Panel = bg,
            PanelStrong = bg,
            Card = bg,
            Code = bg,
            TextPrimary = fg,
            TextSecondary = fg,
            TextTertiary = fg,
            Markup = fg,
            Accent = accentHex,
            AccentSoft = accentSoft,
            Selection = selection,
            Hairline = fg,
            StrongStroke = fg,
            Divider = divider,
            Hover = hover,
            Success = accentHex,
            SuccessSoft = accentSoft,
            Warning = accentHex,
            WarningSoft = accentSoft,
            Danger = accentHex,
            DangerSoft = accentSoft,
            Scrim = $"#CC{background.R:X2}{background.G:X2}{background.B:X2}",
            CursorLine = cursorLine,
        };
    }

    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>把前景色按比例混入底色，得到不透明的派生色（#RRGGBB）。</summary>
    private static string Mix(Color background, Color foreground, double amount)
    {
        amount = Math.Clamp(amount, 0.0, 1.0);
        var r = (byte)Math.Round((foreground.R * amount) + (background.R * (1 - amount)));
        var g = (byte)Math.Round((foreground.G * amount) + (background.G * (1 - amount)));
        var b = (byte)Math.Round((foreground.B * amount) + (background.B * (1 - amount)));
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var s = value / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var la = RelativeLuminance(a);
        var lb = RelativeLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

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
        Warning = "#9D5D00",
        WarningSoft = "#1F9D5D00",
        Danger = "#C42B1C",
        DangerSoft = "#1FC42B1C",
        Scrim = "#3D000000",
        CursorLine = "#0D0F6CBD",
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
        Warning = "#F4B942",
        WarningSoft = "#24F4B942",
        Danger = "#FF99A4",
        DangerSoft = "#24FF99A4",
        Scrim = "#66000000",
        CursorLine = "#0D60CDFF",
    };
}

/// <summary>尺寸、圆角、间距。取值与 docs/design-spec.md 第 3 章一致。</summary>
internal static class Metrics
{
    public const double ToolbarHeight = 44;
    public const double SidebarWidth = 264;
    public const double AiPanelWidth = 342;
    public const double StatusBarHeight = 28;

    /// <summary>全局统一圆角：对齐 Windows 窗口边框圆角（8 px），除标题栏搜索框胶囊（16 px）外，所有圆角组件共用该值。</summary>
    public const double Radius = 8;
    public const double CardGap = 12;
    public const double CardGapBottom = 8;

    public const double ContentColumn = 660;
    // 编辑卡片顶部已有 39 px 的格式栏 + 分隔线，正文与卡片顶保持适度留白。
    public const double EditorPaddingTop = 18;

    // WinUI RichEditBox 的 Padding 会收缩内部滚动视口：底边距过大时视口会在控件底部上方截断，
    // 正文下半部分不渲染。底部滚动余量改由末段段后距提供（见 MarkupStyler），这里只保留对称留白。
    public const double EditorPaddingBottom = 18;

    /// <summary>文末额外滚动余量（px），保证最后一行可滚动到视口中部（打字机模式）。</summary>
    public const double EditorBottomSpace = 122;

    public const double EditorFontSize = 15;
    public const double EditorLineHeight = 29;
    public const double EditorColumnPadding = 16;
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
    public const string Info = "\uE946";
    public const string Document = "\uE8A5";
    public const string Send = "\uE724";
    public const string OpenFile = "\uE8E5";
    public const string Ai = "\uE99A";
    public const string Undo = "\uE7A7";
    public const string Redo = "\uE7A6";
    public const string Export = "\uE78C";
    public const string Warning = "\uE7BA";
    public const string Check = "\uE73E";
    public const string Theme = "\uE790";
    public const string Folder = "\uE8B7";
    public const string Refresh = "\uE72C";
    public const string ChevronDown = "\uE70D";
    public const string ChevronLeft = "\uE76B";
    public const string ChevronRight = "\uE76C";
    public const string Copy = "\uE8C8";
    public const string ZoomIn = "\uE8A3";
    public const string ZoomOut = "\uE71F";
}

/// <summary>读取系统深浅色与高对比度设置，使应用默认跟随系统主题。</summary>
internal static class SystemTheme
{
    private const uint SpiGetHighContrast = 0x0042;
    private const uint HcfHighContrastOn = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrastInfo
    {
        public uint Size;
        public uint Flags;
        public IntPtr DefaultScheme;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref HighContrastInfo info, uint winIni);

    /// <summary>当前系统是否为深色模式（依据系统背景色判断）。</summary>
    public static bool IsDark()
    {
        var background = new UISettings().GetColorValue(UIColorType.Background);
        // 浅色系统背景接近白（RGB 高），深色接近黑（RGB 低）。
        return (background.R + background.G + background.B) / 3 < 128;
    }

    /// <summary>系统是否开启了高对比度主题（优先 Win32 查询，未打包进程不依赖 WinRT 高对比度事件）。</summary>
    public static bool HighContrastEnabled()
    {
        try
        {
            var info = new HighContrastInfo { Size = (uint)Marshal.SizeOf<HighContrastInfo>() };
            if (SystemParametersInfo(SpiGetHighContrast, info.Size, ref info, 0))
            {
                return (info.Flags & HcfHighContrastOn) != 0;
            }
        }
        catch
        {
            // 退回 WinRT 查询。
        }

        try
        {
            return new AccessibilitySettings().HighContrast;
        }
        catch
        {
            return false;
        }
    }
}
