namespace FluentMarkdown.App.Theming;

/// <summary>一套主题：包含浅色与深色两套色板，界面明暗切换时自动取对应色板。</summary>
internal sealed record ThemeDefinition(string Id, string Name, string Description, Palette Light, Palette Dark);

/// <summary>内置主题目录。默认主题沿用 Fluent 云母灰；其余主题各自定义浅/深两套色板并跟随明暗切换。</summary>
internal static class Themes
{
    public const string DefaultId = "fluent";

    private const string LightSuccess = "#3FB950";
    private const string LightWarning = "#9D5D00";
    private const string LightDanger = "#C42B1C";
    private const string DarkSuccess = "#4CC26A";
    private const string DarkWarning = "#F4B942";
    private const string DarkDanger = "#FF99A4";

    /// <summary>按 id 解析主题，未知或缺失时回退到默认主题。</summary>
    public static ThemeDefinition Resolve(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (var theme in All)
            {
                if (string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return theme;
                }
            }
        }

        return All[0];
    }

    private static readonly Palette WarmLight = Create(
        isDark: false,
        baseColor: "#F2EADF",
        tintA: "#1FB4531F",
        tintB: "#14D08A3C",
        layer: "#FBF5EB",
        panel: "#C2FFF9F0",
        panelStrong: "#E6FFFBF4",
        card: "#FFFBF4",
        code: "#F3EADB",
        textPrimary: "#2A241C",
        textSecondary: "#6B5F50",
        textTertiary: "#9A8D7C",
        markup: "#C0B3A1",
        accent: "#B4531F",
        success: LightSuccess,
        warning: LightWarning,
        danger: LightDanger);

    private static readonly Palette WarmDark = Create(
        isDark: true,
        baseColor: "#1E1914",
        tintA: "#2ED98545",
        tintB: "#1FF2B56B",
        layer: "#28221B",
        panel: "#14FFE9CF",
        panelStrong: "#24FFE9CF",
        card: "#261F18",
        code: "#1A1510",
        textPrimary: "#EFE6D8",
        textSecondary: "#B9AB96",
        textTertiary: "#8F8270",
        markup: "#635849",
        accent: "#F0A566",
        success: DarkSuccess,
        warning: DarkWarning,
        danger: DarkDanger);

    private static readonly Palette ForestLight = Create(
        isDark: false,
        baseColor: "#E9F0EA",
        tintA: "#1F1F7A52",
        tintB: "#1463B98A",
        layer: "#F7FBF7",
        panel: "#C4F9FDF9",
        panelStrong: "#E8FCFEFB",
        card: "#FBFEFB",
        code: "#EDF4EE",
        textPrimary: "#18241D",
        textSecondary: "#4B6053",
        textTertiary: "#7C8F83",
        markup: "#A5B6AA",
        accent: "#1F7A52",
        success: LightSuccess,
        warning: LightWarning,
        danger: LightDanger);

    private static readonly Palette ForestDark = Create(
        isDark: true,
        baseColor: "#151D18",
        tintA: "#2E2E9E6B",
        tintB: "#1F52B8D8",
        layer: "#1E2822",
        panel: "#14E3F5E9",
        panelStrong: "#24E3F5E9",
        card: "#1C2721",
        code: "#111813",
        textPrimary: "#E6F0E9",
        textSecondary: "#A9BFB0",
        textTertiary: "#7E9586",
        markup: "#55695C",
        accent: "#6FD3A3",
        success: DarkSuccess,
        warning: DarkWarning,
        danger: DarkDanger);

    private static readonly Palette OceanLight = Create(
        isDark: false,
        baseColor: "#E8EEF4",
        tintA: "#1F206A9E",
        tintB: "#1454A7C7",
        layer: "#F6FAFD",
        panel: "#C2F8FBFE",
        panelStrong: "#E6FAFDFF",
        card: "#FAFDFF",
        code: "#ECF2F7",
        textPrimary: "#15212B",
        textSecondary: "#465B6B",
        textTertiary: "#7A8E9E",
        markup: "#A4B4C1",
        accent: "#206A9E",
        success: LightSuccess,
        warning: LightWarning,
        danger: LightDanger);

    private static readonly Palette OceanDark = Create(
        isDark: true,
        baseColor: "#121B23",
        tintA: "#2E2D82C4",
        tintB: "#1F3FB6AC",
        layer: "#1A2630",
        panel: "#14DCEBF7",
        panelStrong: "#24DCEBF7",
        card: "#19242E",
        code: "#0E161C",
        textPrimary: "#E3EDF4",
        textSecondary: "#A6BAC9",
        textTertiary: "#7B909F",
        markup: "#506575",
        accent: "#6BB8F0",
        success: DarkSuccess,
        warning: DarkWarning,
        danger: DarkDanger);

    private static readonly Palette SakuraLight = Create(
        isDark: false,
        baseColor: "#F5EAEE",
        tintA: "#1FB0416B",
        tintB: "#14976CB5",
        layer: "#FDF7F9",
        panel: "#C6FFF9FB",
        panelStrong: "#E8FFFCFD",
        card: "#FFFBFD",
        code: "#F7EDF0",
        textPrimary: "#2A1E23",
        textSecondary: "#6A545D",
        textTertiary: "#9B858E",
        markup: "#C2AEB6",
        accent: "#B0416B",
        success: LightSuccess,
        warning: LightWarning,
        danger: LightDanger);

    private static readonly Palette SakuraDark = Create(
        isDark: true,
        baseColor: "#1E161A",
        tintA: "#2EBF4B80",
        tintB: "#1F9C6CD0",
        layer: "#281E23",
        panel: "#14FFE6EE",
        panelStrong: "#24FFE6EE",
        card: "#271D22",
        code: "#191216",
        textPrimary: "#F2E4EA",
        textSecondary: "#C2A9B4",
        textTertiary: "#967F89",
        markup: "#69525C",
        accent: "#F58BB0",
        success: DarkSuccess,
        warning: DarkWarning,
        danger: DarkDanger);

    public static IReadOnlyList<ThemeDefinition> All { get; } =
    [
        new(DefaultId, "Fluent 默认", "云母灰底 · 经典蓝强调", Palette.Light, Palette.Dark),
        new("warm", "暖纸", "米黄纸感 · 琥珀强调", WarmLight, WarmDark),
        new("forest", "青林", "淡苔绿底 · 森林绿强调", ForestLight, ForestDark),
        new("ocean", "海雾", "冷调蓝灰 · 海蓝强调", OceanLight, OceanDark),
        new("sakura", "樱霞", "浅樱粉底 · 玫红强调", SakuraLight, SakuraDark),
    ];

    /// <summary>
    /// 从少量锚点色派生完整色板：半透明强调/选区/光标行由强调色叠加透明度得到，
    /// 发丝线/分隔线/悬停底沿用对应明暗模式的中性叠加层，保证与默认主题同一套层级语言。
    /// </summary>
    private static Palette Create(
        bool isDark,
        string baseColor,
        string tintA,
        string tintB,
        string layer,
        string panel,
        string panelStrong,
        string card,
        string code,
        string textPrimary,
        string textSecondary,
        string textTertiary,
        string markup,
        string accent,
        string success,
        string warning,
        string danger)
    {
        var accentSoftAlpha = isDark ? (byte)0x2B : (byte)0x21;
        var selectionAlpha = isDark ? (byte)0x3D : (byte)0x29;
        var semanticSoftAlpha = isDark ? (byte)0x24 : (byte)0x1F;

        return new Palette
        {
            IsDark = isDark,
            Base = baseColor,
            TintA = tintA,
            TintB = tintB,
            Layer = layer,
            Panel = panel,
            PanelStrong = panelStrong,
            Card = card,
            Code = code,
            TextPrimary = textPrimary,
            TextSecondary = textSecondary,
            TextTertiary = textTertiary,
            Markup = markup,
            Accent = accent,
            AccentSoft = WithAlpha(accent, accentSoftAlpha),
            Selection = WithAlpha(accent, selectionAlpha),
            Hairline = isDark ? "#14FFFFFF" : "#13000000",
            StrongStroke = isDark ? "#26FFFFFF" : "#21000000",
            Divider = isDark ? "#24FFFFFF" : "#1A000000",
            Hover = isDark ? "#0EFFFFFF" : "#0B000000",
            Success = success,
            SuccessSoft = WithAlpha(success, semanticSoftAlpha),
            Warning = warning,
            WarningSoft = WithAlpha(warning, semanticSoftAlpha),
            Danger = danger,
            DangerSoft = WithAlpha(danger, semanticSoftAlpha),
            Scrim = isDark ? "#66000000" : "#3D000000",
            CursorLine = WithAlpha(accent, 0x0D),
        };
    }

    private static string WithAlpha(string rgb, byte alpha) => $"#{alpha:X2}{rgb.TrimStart('#')}";
}
