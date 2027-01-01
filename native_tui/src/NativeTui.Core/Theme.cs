namespace NativeTui.Core;

/// <summary>
/// 主题 — 语义色键全量对齐基准 utils/theme.ts 的 darkTheme/lightTheme（75 键）。
/// 属性名 PascalCase 化（claude → Claude）；FOR_SUBAGENTS_ONLY/FOR_SYSTEM_SPINNER 后缀保留语义。
/// M3 落地 Dark/Light 两套（REPL 主界面所需），色盲/ANSI 四套后续补充。
/// </summary>
public sealed record Theme
{
    // === 品牌与模式色 ===
    /// <summary>Claude 橙（品牌主色，dark/light 同值 rgb(215,119,87)）。</summary>
    public Color Claude { get; init; }

    /// <summary>Claude 橙 shimmer 变体（流光动画亮色端）。</summary>
    public Color ClaudeShimmer { get; init; }

    /// <summary>系统消息 spinner 蓝。</summary>
    public Color ClaudeBlueForSystemSpinner { get; init; }

    /// <summary>系统 spinner 蓝 shimmer。</summary>
    public Color ClaudeBlueShimmerForSystemSpinner { get; init; }

    /// <summary>权限模式色（蓝紫）。</summary>
    public Color Permission { get; init; }

    /// <summary>权限色 shimmer。</summary>
    public Color PermissionShimmer { get; init; }

    /// <summary>计划模式色（sage 绿）。</summary>
    public Color PlanMode { get; init; }

    /// <summary>自动接受模式色（电紫）。</summary>
    public Color AutoAccept { get; init; }

    /// <summary>bash 边框色（亮粉）。</summary>
    public Color BashBorder { get; init; }

    /// <summary>IDE 集成色（哑蓝）。</summary>
    public Color Ide { get; init; }

    // === 输入框 ===
    /// <summary>输入框边框灰。</summary>
    public Color PromptBorder { get; init; }

    /// <summary>输入框边框 shimmer。</summary>
    public Color PromptBorderShimmer { get; init; }

    // === 文本 ===
    /// <summary>正文色。</summary>
    public Color Text { get; init; }

    /// <summary>反色文本。</summary>
    public Color InverseText { get; init; }

    /// <summary>非活动灰。</summary>
    public Color Inactive { get; init; }

    /// <summary>非活动灰 shimmer。</summary>
    public Color InactiveShimmer { get; init; }

    /// <summary>微弱灰（深）。</summary>
    public Color Subtle { get; init; }

    /// <summary>建议提示色（蓝紫）。</summary>
    public Color Suggestion { get; init; }

    /// <summary>记忆提醒色。</summary>
    public Color Remember { get; init; }

    /// <summary>背景强调色（亮青，基准原样）。</summary>
    public Color Background { get; init; }

    /// <summary>成功绿。</summary>
    public Color Success { get; init; }

    /// <summary>错误红。</summary>
    public Color Error { get; init; }

    /// <summary>警告琥珀。</summary>
    public Color Warning { get; init; }

    /// <summary>警告 shimmer。</summary>
    public Color WarningShimmer { get; init; }

    /// <summary>合并色（电紫，同 autoAccept）。</summary>
    public Color Merged { get; init; }

    // === diff 三级色 ===
    /// <summary>diff 新增行。</summary>
    public Color DiffAdded { get; init; }

    /// <summary>diff 删除行。</summary>
    public Color DiffRemoved { get; init; }

    /// <summary>diff 新增行（暗淡上下文）。</summary>
    public Color DiffAddedDimmed { get; init; }

    /// <summary>diff 删除行（暗淡上下文）。</summary>
    public Color DiffRemovedDimmed { get; init; }

    /// <summary>diff 新增词级。</summary>
    public Color DiffAddedWord { get; init; }

    /// <summary>diff 删除词级。</summary>
    public Color DiffRemovedWord { get; init; }

    // === 子代理八色板 ===
    /// <summary>子代理红。</summary>
    public Color RedForSubagentsOnly { get; init; }

    /// <summary>子代理蓝。</summary>
    public Color BlueForSubagentsOnly { get; init; }

    /// <summary>子代理绿。</summary>
    public Color GreenForSubagentsOnly { get; init; }

    /// <summary>子代理黄。</summary>
    public Color YellowForSubagentsOnly { get; init; }

    /// <summary>子代理紫。</summary>
    public Color PurpleForSubagentsOnly { get; init; }

    /// <summary>子代理橙。</summary>
    public Color OrangeForSubagentsOnly { get; init; }

    /// <summary>子代理粉。</summary>
    public Color PinkForSubagentsOnly { get; init; }

    /// <summary>子代理青。</summary>
    public Color CyanForSubagentsOnly { get; init; }

    // === 消息背景 ===
    /// <summary>用户消息灰底。</summary>
    public Color UserMessageBackground { get; init; }

    /// <summary>用户消息悬停底。</summary>
    public Color UserMessageBackgroundHover { get; init; }

    /// <summary>消息操作区底（冷灰）。</summary>
    public Color MessageActionsBackground { get; init; }

    /// <summary>文本选择底色。</summary>
    public Color SelectionBg { get; init; }

    /// <summary>bash 消息底色。</summary>
    public Color BashMessageBackgroundColor { get; init; }

    /// <summary>记忆消息底色。</summary>
    public Color MemoryBackgroundColor { get; init; }

    /// <summary>展开块背景色（ctrl+o 展开的工具输出 / CoT / 错误正文）— 与用户消息灰底、
    /// Bash 紫灰、Memory 蓝灰均不同（青绿色系，色相约 170°），使原地展开的内容一眼可辨。
    /// TASK177 — 原 48,72,82（色相 198°）与注入上下文 52,58,78（色相 225°）同为冷色深底，
    /// 明度相近时**色相差只有 27°**、饱和又低，肉眼读不出边界；改为拉开色相（见下条）。</summary>
    public Color ExpandedBlockBackground { get; init; }

    /// <summary>画布底色（亮色主题显式铺浅底，防止黑底终端切 Light 主题时正文黑底黑字不可读；暗色主题 null 沿用终端原生底色）。</summary>
    public Color? CanvasBackground { get; init; }

    /// <summary>将 RGB 或 xterm 256 色板索引解析为标准 RGB（Standard/Default 返回 false）。</summary>
    public static bool TryResolveRgb(Color color, out Color rgb)
    {
        if (color.Kind == ColorKind.Rgb)
        {
            rgb = color;
            return true;
        }
        if (color.Kind == ColorKind.Ansi256)
        {
            rgb = color.Index < 16
                ? Ansi16ToRgb(color.Index)
                : color.Index < 232
                    ? IndexedCubeToRgb(color.Index - 16)
                    : GrayscaleRampToRgb(color.Index - 232);
            return true;
        }
        rgb = default;
        return false;
    }

    private static Color Ansi16ToRgb(byte idx) => idx switch
    {
        0 => Color.FromRgb(0, 0, 0),
        1 => Color.FromRgb(128, 0, 0),
        2 => Color.FromRgb(0, 128, 0),
        3 => Color.FromRgb(128, 128, 0),
        4 => Color.FromRgb(0, 0, 128),
        5 => Color.FromRgb(128, 0, 128),
        6 => Color.FromRgb(0, 128, 128),
        7 => Color.FromRgb(192, 192, 192),
        8 => Color.FromRgb(128, 128, 128),
        9 => Color.FromRgb(255, 0, 0),
        10 => Color.FromRgb(0, 255, 0),
        11 => Color.FromRgb(255, 255, 0),
        12 => Color.FromRgb(0, 0, 255),
        13 => Color.FromRgb(255, 0, 255),
        14 => Color.FromRgb(0, 255, 255),
        _ => Color.FromRgb(255, 255, 255),
    };

    private static Color IndexedCubeToRgb(int offset)
    {
        ReadOnlySpan<byte> levels = [0, 95, 135, 175, 215, 255];
        return Color.FromRgb(levels[offset / 36], levels[(offset / 6) % 6], levels[offset % 6]);
    }

    private static Color GrayscaleRampToRgb(int offset)
    {
        var v = (byte)(8 + offset * 10);
        return Color.FromRgb(v, v, v);
    }

    /// <summary>WCAG 2.1 相对亮度（0..1；支持 RGB 与 xterm 256 色板，其余返回 0）。</summary>
    public static double RelativeLuminance(Color color)
    {
        if (!TryResolveRgb(color, out var resolved)) return 0.0;
        static double Linearize(byte channel)
        {
            var s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linearize(resolved.R) + 0.7152 * Linearize(resolved.G) + 0.0722 * Linearize(resolved.B);
    }

    /// <summary>WCAG 2.1 对比度比值（1.0..21.0）。</summary>
    public static double ContrastRatio(Color a, Color b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>对比度兜底：若前景色相对底色低于 WCAG 阈值（默认 4.5），自动拉向高对比极值（浅底拉黑、深底拉白）。</summary>
    public static Color EnsureContrast(Color fg, Color bg, double minRatio = 4.5)
    {
        if (!TryResolveRgb(fg, out var fgRgb) || !TryResolveRgb(bg, out var bgRgb)) return fg;
        if (ContrastRatio(fgRgb, bgRgb) >= minRatio) return fg;
        var bgLum = RelativeLuminance(bgRgb);
        var target = bgLum > 0.5 ? Color.FromRgb(24, 24, 24) : Color.FromRgb(245, 245, 245);
        var fgLum = RelativeLuminance(fgRgb);
        for (var step = 1; step <= 10; step++)
        {
            var t = step / 10.0;
            var r = (byte)Math.Clamp((int)Math.Round(fgRgb.R + (target.R - fgRgb.R) * t), 0, 255);
            var g = (byte)Math.Clamp((int)Math.Round(fgRgb.G + (target.G - fgRgb.G) * t), 0, 255);
            var b = (byte)Math.Clamp((int)Math.Round(fgRgb.B + (target.B - fgRgb.B) * t), 0, 255);
            var candidate = Color.FromRgb(r, g, b);
            if (ContrastRatio(candidate, bgRgb) >= minRatio || fgLum == RelativeLuminance(candidate))
                return candidate;
        }
        return target;
    }

    /// <summary>注入上下文底色（每轮系统提示词）— 详情页里与工具输出同用一块底色时，
    /// 两万字的提示词会把整屏染成一片、反而失去区分意义；单列一档**暖紫**（色相约 284°），
    /// 让「注入的上下文」与「工具产出（青绿 170°）」在同一屏上靠**色相**分辨（相差 114°），
    /// 而不是靠明度微差（深色终端上明度差 3~5 级几乎不可辨）。
    /// 两条底色相对亮度刻意压到同一档（≈0.05），避免某一块因更亮而抢视线。</summary>
    public Color PromptContextBackground { get; init; }

    // === 字标 ===
    /// <summary>启动字标行色表（自上而下；null 或不足两色 = 单色回退 ClawdBody）。
    /// 主题只给色标，行间插值由 BannerItem 做 — 改主题即换字标配色。</summary>
    public IReadOnlyList<Color>? LogoGradient { get; init; }

    // === 吉祥物/杂项 ===
    /// <summary>clawd 吉祥物身体色。</summary>
    public Color ClawdBody { get; init; }

    /// <summary>clawd 吉祥物背景。</summary>
    public Color ClawdBackground { get; init; }

    /// <summary>专业蓝（grove）。</summary>
    public Color ProfessionalBlue { get; init; }

    /// <summary>Chrome 黄。</summary>
    public Color ChromeYellow { get; init; }

    /// <summary>速率限制条填充。</summary>
    public Color RateLimitFill { get; init; }

    /// <summary>速率限制条空槽。</summary>
    public Color RateLimitEmpty { get; init; }

    /// <summary>fast 模式电橙。</summary>
    public Color FastMode { get; init; }

    /// <summary>fast 模式 shimmer。</summary>
    public Color FastModeShimmer { get; init; }

    /// <summary>简报标签：你。</summary>
    public Color BriefLabelYou { get; init; }

    /// <summary>简报标签：Claude。</summary>
    public Color BriefLabelClaude { get; init; }

    // === 彩虹 7 色 + shimmer ===
    /// <summary>彩虹红。</summary>
    public Color RainbowRed { get; init; }

    /// <summary>彩虹橙。</summary>
    public Color RainbowOrange { get; init; }

    /// <summary>彩虹黄。</summary>
    public Color RainbowYellow { get; init; }

    /// <summary>彩虹绿。</summary>
    public Color RainbowGreen { get; init; }

    /// <summary>彩虹蓝。</summary>
    public Color RainbowBlue { get; init; }

    /// <summary>彩虹靛。</summary>
    public Color RainbowIndigo { get; init; }

    /// <summary>彩虹紫。</summary>
    public Color RainbowViolet { get; init; }

    /// <summary>彩虹红 shimmer。</summary>
    public Color RainbowRedShimmer { get; init; }

    /// <summary>彩虹橙 shimmer。</summary>
    public Color RainbowOrangeShimmer { get; init; }

    /// <summary>彩虹黄 shimmer。</summary>
    public Color RainbowYellowShimmer { get; init; }

    /// <summary>彩虹绿 shimmer。</summary>
    public Color RainbowGreenShimmer { get; init; }

    /// <summary>彩虹蓝 shimmer。</summary>
    public Color RainbowBlueShimmer { get; init; }

    /// <summary>彩虹靛 shimmer。</summary>
    public Color RainbowIndigoShimmer { get; init; }

    /// <summary>彩虹紫 shimmer。</summary>
    public Color RainbowVioletShimmer { get; init; }

    /// <summary>
    /// 子代理类型取色（M7-7）— 八色板按 AgentType 稳定哈希分配（基准 agentColorManager 按 agentType
    /// 全局分配 8 色板；本项目 FNV-1a 哈希 → 色板索引，同类型恒同色、进程间稳定）。
    /// </summary>
    public Color SubagentColor(string agentType) =>
        (Fnv1a(agentType) % 8) switch
        {
            0 => RedForSubagentsOnly,
            1 => BlueForSubagentsOnly,
            2 => GreenForSubagentsOnly,
            3 => YellowForSubagentsOnly,
            4 => PurpleForSubagentsOnly,
            5 => OrangeForSubagentsOnly,
            6 => PinkForSubagentsOnly,
            _ => CyanForSubagentsOnly,
        };

    /// <summary>FNV-1a 稳定哈希（跨进程确定 — 字符串 GetHashCode 进程随机化不可用于稳定取色）。</summary>
    private static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 16777619;
        }

        return hash;
    }

    /// <summary>暗色主题（默认）— 全量对齐基准 theme.ts darkTheme。</summary>
    public static Theme Dark { get; } = new()
    {
        Claude = Color.FromRgb(215, 119, 87),
        ClaudeShimmer = Color.FromRgb(235, 159, 127),
        ClaudeBlueForSystemSpinner = Color.FromRgb(147, 165, 255),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(177, 195, 255),
        Permission = Color.FromRgb(177, 185, 249),
        PermissionShimmer = Color.FromRgb(207, 215, 255),
        PlanMode = Color.FromRgb(72, 150, 140),
        AutoAccept = Color.FromRgb(175, 135, 255),
        BashBorder = Color.FromRgb(253, 93, 177),
        Ide = Color.FromRgb(71, 130, 200),
        PromptBorder = Color.FromRgb(136, 136, 136),
        PromptBorderShimmer = Color.FromRgb(166, 166, 166),
        Text = Color.FromRgb(255, 255, 255),
        InverseText = Color.FromRgb(0, 0, 0),
        Inactive = Color.FromRgb(153, 153, 153),
        InactiveShimmer = Color.FromRgb(193, 193, 193),
        Subtle = Color.FromRgb(80, 80, 80),
        Suggestion = Color.FromRgb(177, 185, 249),
        Remember = Color.FromRgb(177, 185, 249),
        Background = Color.FromRgb(0, 204, 204),
        Success = Color.FromRgb(78, 186, 101),
        Error = Color.FromRgb(255, 107, 128),
        Warning = Color.FromRgb(255, 193, 7),
        Merged = Color.FromRgb(175, 135, 255),
        WarningShimmer = Color.FromRgb(255, 223, 57),
        DiffAdded = Color.FromRgb(34, 92, 43),
        DiffRemoved = Color.FromRgb(122, 41, 54),
        DiffAddedDimmed = Color.FromRgb(71, 88, 74),
        DiffRemovedDimmed = Color.FromRgb(105, 72, 77),
        DiffAddedWord = Color.FromRgb(56, 166, 96),
        DiffRemovedWord = Color.FromRgb(179, 89, 107),
        RedForSubagentsOnly = Color.FromRgb(220, 38, 38),
        BlueForSubagentsOnly = Color.FromRgb(37, 99, 235),
        GreenForSubagentsOnly = Color.FromRgb(22, 163, 74),
        YellowForSubagentsOnly = Color.FromRgb(202, 138, 4),
        PurpleForSubagentsOnly = Color.FromRgb(147, 51, 234),
        OrangeForSubagentsOnly = Color.FromRgb(234, 88, 12),
        PinkForSubagentsOnly = Color.FromRgb(219, 39, 119),
        CyanForSubagentsOnly = Color.FromRgb(8, 145, 178),
        UserMessageBackground = Color.FromRgb(55, 55, 55),
        UserMessageBackgroundHover = Color.FromRgb(70, 70, 70),
        MessageActionsBackground = Color.FromRgb(44, 50, 62),
        SelectionBg = Color.FromRgb(38, 79, 120),
        BashMessageBackgroundColor = Color.FromRgb(65, 60, 65),
        MemoryBackgroundColor = Color.FromRgb(55, 65, 70),
        ExpandedBlockBackground = Color.FromRgb(46, 82, 76),
        PromptContextBackground = Color.FromRgb(92, 66, 100),
        ClawdBody = Color.FromRgb(215, 119, 87),
        ClawdBackground = Color.FromRgb(0, 0, 0),
        LogoGradient = [Color.FromRgb(0, 204, 204), Color.FromRgb(106, 155, 204), Color.FromRgb(177, 185, 249)],
        ProfessionalBlue = Color.FromRgb(106, 155, 204),
        ChromeYellow = Color.FromRgb(251, 188, 4),
        RateLimitFill = Color.FromRgb(177, 185, 249),
        RateLimitEmpty = Color.FromRgb(80, 83, 112),
        FastMode = Color.FromRgb(255, 120, 20),
        FastModeShimmer = Color.FromRgb(255, 165, 70),
        BriefLabelYou = Color.FromRgb(122, 180, 232),
        BriefLabelClaude = Color.FromRgb(215, 119, 87),
        RainbowRed = Color.FromRgb(235, 95, 87),
        RainbowOrange = Color.FromRgb(245, 139, 87),
        RainbowYellow = Color.FromRgb(250, 195, 95),
        RainbowGreen = Color.FromRgb(145, 200, 130),
        RainbowBlue = Color.FromRgb(130, 170, 220),
        RainbowIndigo = Color.FromRgb(155, 130, 200),
        RainbowViolet = Color.FromRgb(200, 130, 180),
        RainbowRedShimmer = Color.FromRgb(250, 155, 147),
        RainbowOrangeShimmer = Color.FromRgb(255, 185, 137),
        RainbowYellowShimmer = Color.FromRgb(255, 225, 155),
        RainbowGreenShimmer = Color.FromRgb(185, 230, 180),
        RainbowBlueShimmer = Color.FromRgb(180, 205, 240),
        RainbowIndigoShimmer = Color.FromRgb(195, 180, 230),
        RainbowVioletShimmer = Color.FromRgb(230, 180, 210),
    };

    /// <summary>
    /// 亮色主题 — 69 键全量显式对齐基准 theme.ts lightTheme（115-191 行），不继承 Dark 派生。
    /// S9 修复：原 <c>Dark with</c> 部分覆盖曾致 AutoAccept/Merged/BashBorder/Background/
    /// MessageActionsBackground 等键静默继承 Dark 错值（白底终端上深色值不可用）；
    /// 另有 Permission/PlanMode/Inactive/Subtle/Remember/Success/Error/Warning/diff 六键/
    /// UserMessageBackgroundHover/RateLimit 两键/BriefLabelClaude 等显式键值与基准存在漂移，一并修正。
    /// 像素级锁定见 ThemeLightPaletteTests（每键 RGB 断言）。
    /// </summary>
    public static Theme Light { get; } = new()
    {
        Claude = Color.FromRgb(215, 119, 87),
        ClaudeShimmer = Color.FromRgb(245, 149, 117),
        ClaudeBlueForSystemSpinner = Color.FromRgb(87, 105, 247),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(117, 135, 255),
        Permission = Color.FromRgb(87, 105, 247),
        PermissionShimmer = Color.FromRgb(137, 155, 255),
        PlanMode = Color.FromRgb(0, 102, 102),
        AutoAccept = Color.FromRgb(135, 0, 255),
        BashBorder = Color.FromRgb(255, 0, 135),
        Ide = Color.FromRgb(71, 130, 200),
        PromptBorder = Color.FromRgb(153, 153, 153),
        PromptBorderShimmer = Color.FromRgb(183, 183, 183),
        Text = Color.FromRgb(0, 0, 0),
        InverseText = Color.FromRgb(255, 255, 255),
        Inactive = Color.FromRgb(102, 102, 102),
        InactiveShimmer = Color.FromRgb(142, 142, 142),
        Subtle = Color.FromRgb(175, 175, 175),
        Suggestion = Color.FromRgb(87, 105, 247),
        Remember = Color.FromRgb(0, 0, 255),
        Background = Color.FromRgb(0, 153, 153),
        Success = Color.FromRgb(44, 122, 57),
        Error = Color.FromRgb(171, 43, 63),
        Warning = Color.FromRgb(150, 108, 30),
        Merged = Color.FromRgb(135, 0, 255),
        WarningShimmer = Color.FromRgb(200, 158, 80),
        DiffAdded = Color.FromRgb(105, 219, 124),
        DiffRemoved = Color.FromRgb(255, 168, 180),
        DiffAddedDimmed = Color.FromRgb(199, 225, 203),
        DiffRemovedDimmed = Color.FromRgb(253, 210, 216),
        DiffAddedWord = Color.FromRgb(47, 157, 68),
        DiffRemovedWord = Color.FromRgb(209, 69, 75),
        RedForSubagentsOnly = Color.FromRgb(220, 38, 38),
        BlueForSubagentsOnly = Color.FromRgb(37, 99, 235),
        GreenForSubagentsOnly = Color.FromRgb(22, 163, 74),
        YellowForSubagentsOnly = Color.FromRgb(202, 138, 4),
        PurpleForSubagentsOnly = Color.FromRgb(147, 51, 234),
        OrangeForSubagentsOnly = Color.FromRgb(234, 88, 12),
        PinkForSubagentsOnly = Color.FromRgb(219, 39, 119),
        CyanForSubagentsOnly = Color.FromRgb(8, 145, 178),
        UserMessageBackground = Color.FromRgb(240, 240, 240),
        UserMessageBackgroundHover = Color.FromRgb(252, 252, 252),
        MessageActionsBackground = Color.FromRgb(232, 236, 244),
        SelectionBg = Color.FromRgb(180, 213, 255),
        BashMessageBackgroundColor = Color.FromRgb(250, 245, 250),
        MemoryBackgroundColor = Color.FromRgb(230, 245, 250),
        ExpandedBlockBackground = Color.FromRgb(207, 241, 232),
        CanvasBackground = Color.FromRgb(250, 250, 250),
        PromptContextBackground = Color.FromRgb(243, 225, 247),
        ClawdBody = Color.FromRgb(215, 119, 87),
        ClawdBackground = Color.FromRgb(0, 0, 0),
        // 浅底字标渐变：三色与画布底(250,250,250)对比度均 ≥ 4.5，不触发对比度护栏逐行改色
        //（复用深色主题色标时顶行青色对比度不足被拉成暗绿，三行渐变断裂）
        LogoGradient = [Color.FromRgb(14, 116, 144), Color.FromRgb(29, 78, 216), Color.FromRgb(126, 34, 206)],
        ProfessionalBlue = Color.FromRgb(106, 155, 204),
        ChromeYellow = Color.FromRgb(251, 188, 4),
        RateLimitFill = Color.FromRgb(87, 105, 247),
        RateLimitEmpty = Color.FromRgb(39, 47, 111),
        FastMode = Color.FromRgb(255, 106, 0),
        FastModeShimmer = Color.FromRgb(255, 150, 50),
        BriefLabelYou = Color.FromRgb(37, 99, 235),
        BriefLabelClaude = Color.FromRgb(215, 119, 87),
        RainbowRed = Color.FromRgb(235, 95, 87),
        RainbowOrange = Color.FromRgb(245, 139, 87),
        RainbowYellow = Color.FromRgb(250, 195, 95),
        RainbowGreen = Color.FromRgb(145, 200, 130),
        RainbowBlue = Color.FromRgb(130, 170, 220),
        RainbowIndigo = Color.FromRgb(155, 130, 200),
        RainbowViolet = Color.FromRgb(200, 130, 180),
        RainbowRedShimmer = Color.FromRgb(250, 155, 147),
        RainbowOrangeShimmer = Color.FromRgb(255, 185, 137),
        RainbowYellowShimmer = Color.FromRgb(255, 225, 155),
        RainbowGreenShimmer = Color.FromRgb(185, 230, 180),
        RainbowBlueShimmer = Color.FromRgb(180, 205, 240),
        RainbowIndigoShimmer = Color.FromRgb(195, 180, 230),
        RainbowVioletShimmer = Color.FromRgb(230, 180, 210),
    };

    // === 色盲友好（daltonized）— 语义参考 VS Code Dark/Light Modern Daltonized ===
    // 红/绿互换困难的色觉障碍下，状态色改用 Okabe-Ito 色盲友好色相：vermillion(朱红) / bluish green(青绿) /
    // sky blue(天蓝) / orange(橙) / blue(蓝) / yellow(黄) / reddish purple(紫红)，彼此色相拉开可辨。

    /// <summary>暗色色盲友好主题 — 来源：VS Code Dark Modern Daltonized 语义 + Okabe-Ito 色盲友好调色板。</summary>
    public static Theme DarkDaltonized { get; } = Dark with
    {
        Claude = Color.FromRgb(86, 180, 233),
        ClaudeShimmer = Color.FromRgb(136, 200, 245),
        ClaudeBlueForSystemSpinner = Color.FromRgb(86, 180, 233),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(136, 200, 245),
        Permission = Color.FromRgb(0, 114, 178),
        PermissionShimmer = Color.FromRgb(70, 160, 215),
        PlanMode = Color.FromRgb(0, 158, 115),
        AutoAccept = Color.FromRgb(204, 121, 167),
        BashBorder = Color.FromRgb(230, 159, 0),
        Ide = Color.FromRgb(0, 114, 178),
        PromptBorder = Color.FromRgb(110, 110, 110),
        PromptBorderShimmer = Color.FromRgb(140, 140, 140),
        Text = Color.FromRgb(229, 229, 229),
        Inactive = Color.FromRgb(157, 157, 157),
        InactiveShimmer = Color.FromRgb(197, 197, 197),
        Subtle = Color.FromRgb(110, 110, 110),
        Suggestion = Color.FromRgb(86, 180, 233),
        Remember = Color.FromRgb(86, 180, 233),
        Background = Color.FromRgb(86, 180, 233),
        Success = Color.FromRgb(0, 158, 115),
        Error = Color.FromRgb(213, 94, 0),
        Warning = Color.FromRgb(230, 159, 0),
        Merged = Color.FromRgb(0, 114, 178),
        WarningShimmer = Color.FromRgb(245, 195, 80),
        DiffAdded = Color.FromRgb(46, 125, 91),
        DiffRemoved = Color.FromRgb(140, 59, 46),
        DiffAddedDimmed = Color.FromRgb(74, 90, 82),
        DiffRemovedDimmed = Color.FromRgb(90, 68, 68),
        DiffAddedWord = Color.FromRgb(0, 158, 115),
        DiffRemovedWord = Color.FromRgb(213, 94, 0),
        RedForSubagentsOnly = Color.FromRgb(213, 94, 0),
        BlueForSubagentsOnly = Color.FromRgb(0, 114, 178),
        GreenForSubagentsOnly = Color.FromRgb(0, 158, 115),
        YellowForSubagentsOnly = Color.FromRgb(240, 228, 66),
        PurpleForSubagentsOnly = Color.FromRgb(204, 121, 167),
        OrangeForSubagentsOnly = Color.FromRgb(230, 159, 0),
        PinkForSubagentsOnly = Color.FromRgb(204, 121, 167),
        CyanForSubagentsOnly = Color.FromRgb(86, 180, 233),
        UserMessageBackground = Color.FromRgb(51, 51, 51),
        UserMessageBackgroundHover = Color.FromRgb(69, 69, 69),
        MessageActionsBackground = Color.FromRgb(46, 52, 64),
        SelectionBg = Color.FromRgb(47, 93, 115),
        BashMessageBackgroundColor = Color.FromRgb(58, 58, 66),
        MemoryBackgroundColor = Color.FromRgb(46, 52, 64),
        ExpandedBlockBackground = Color.FromRgb(38, 70, 83),
        PromptContextBackground = Color.FromRgb(61, 58, 80),
        ProfessionalBlue = Color.FromRgb(0, 114, 178),
        RateLimitFill = Color.FromRgb(0, 114, 178),
        RateLimitEmpty = Color.FromRgb(74, 74, 96),
        FastMode = Color.FromRgb(230, 159, 0),
        FastModeShimmer = Color.FromRgb(245, 195, 80),
        BriefLabelYou = Color.FromRgb(86, 180, 233),
        BriefLabelClaude = Color.FromRgb(230, 159, 0),
    };

    /// <summary>亮色色盲友好主题 — 来源：VS Code Light Modern Daltonized 语义 + Okabe-Ito 色盲友好调色板。</summary>
    public static Theme LightDaltonized { get; } = Light with
    {
        Claude = Color.FromRgb(0, 114, 178),
        ClaudeShimmer = Color.FromRgb(50, 154, 215),
        ClaudeBlueForSystemSpinner = Color.FromRgb(0, 114, 178),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(50, 154, 215),
        Permission = Color.FromRgb(0, 114, 178),
        PermissionShimmer = Color.FromRgb(70, 160, 215),
        PlanMode = Color.FromRgb(0, 114, 82),
        AutoAccept = Color.FromRgb(140, 60, 112),
        BashBorder = Color.FromRgb(178, 104, 0),
        Ide = Color.FromRgb(0, 114, 178),
        PromptBorder = Color.FromRgb(153, 153, 153),
        PromptBorderShimmer = Color.FromRgb(183, 183, 183),
        Text = Color.FromRgb(31, 31, 31),
        Inactive = Color.FromRgb(102, 102, 102),
        InactiveShimmer = Color.FromRgb(142, 142, 142),
        Subtle = Color.FromRgb(140, 140, 140),
        Suggestion = Color.FromRgb(0, 114, 178),
        Remember = Color.FromRgb(0, 114, 178),
        Background = Color.FromRgb(0, 114, 178),
        Success = Color.FromRgb(0, 114, 82),
        Error = Color.FromRgb(181, 69, 0),
        Warning = Color.FromRgb(154, 106, 0),
        Merged = Color.FromRgb(140, 60, 112),
        WarningShimmer = Color.FromRgb(190, 148, 60),
        DiffAdded = Color.FromRgb(199, 225, 203),
        DiffRemoved = Color.FromRgb(253, 210, 216),
        DiffAddedDimmed = Color.FromRgb(222, 238, 225),
        DiffRemovedDimmed = Color.FromRgb(253, 228, 231),
        DiffAddedWord = Color.FromRgb(0, 114, 82),
        DiffRemovedWord = Color.FromRgb(181, 69, 0),
        RedForSubagentsOnly = Color.FromRgb(181, 69, 0),
        BlueForSubagentsOnly = Color.FromRgb(0, 114, 178),
        GreenForSubagentsOnly = Color.FromRgb(0, 114, 82),
        YellowForSubagentsOnly = Color.FromRgb(154, 106, 0),
        PurpleForSubagentsOnly = Color.FromRgb(140, 60, 112),
        OrangeForSubagentsOnly = Color.FromRgb(178, 104, 0),
        PinkForSubagentsOnly = Color.FromRgb(140, 60, 112),
        CyanForSubagentsOnly = Color.FromRgb(0, 114, 178),
        UserMessageBackground = Color.FromRgb(240, 240, 240),
        UserMessageBackgroundHover = Color.FromRgb(252, 252, 252),
        MessageActionsBackground = Color.FromRgb(232, 236, 244),
        SelectionBg = Color.FromRgb(180, 213, 255),
        BashMessageBackgroundColor = Color.FromRgb(250, 245, 250),
        MemoryBackgroundColor = Color.FromRgb(230, 245, 250),
        ExpandedBlockBackground = Color.FromRgb(207, 241, 232),
        PromptContextBackground = Color.FromRgb(243, 225, 247),
        CanvasBackground = Color.FromRgb(255, 255, 255),
        ProfessionalBlue = Color.FromRgb(0, 114, 178),
        RateLimitFill = Color.FromRgb(0, 114, 178),
        RateLimitEmpty = Color.FromRgb(102, 110, 160),
        FastMode = Color.FromRgb(178, 104, 0),
        FastModeShimmer = Color.FromRgb(215, 144, 60),
        BriefLabelYou = Color.FromRgb(0, 114, 178),
        BriefLabelClaude = Color.FromRgb(0, 114, 178),
    };

    // === ANSI 16 色 — 全部角色色映射系统 16 色索引（xterm 0-15），不使用真彩色 ===
    // 0 黑 1 红 2 绿 3 黄 4 蓝 5 品红 6 青 7 白 8 亮黑(灰) 9 亮红 10 亮绿 11 亮黄 12 亮蓝 13 亮品红 14 亮青 15 亮白。

    /// <summary>暗色 ANSI 主题 — 16 色系统色索引映射（真彩终端退化为标准 ANSI 语义）。</summary>
    public static Theme DarkAnsi { get; } = Dark with
    {
        Claude = Color.FromAnsi256(14),
        ClaudeShimmer = Color.FromAnsi256(15),
        ClaudeBlueForSystemSpinner = Color.FromAnsi256(12),
        ClaudeBlueShimmerForSystemSpinner = Color.FromAnsi256(15),
        Permission = Color.FromAnsi256(13),
        PermissionShimmer = Color.FromAnsi256(15),
        PlanMode = Color.FromAnsi256(10),
        AutoAccept = Color.FromAnsi256(13),
        BashBorder = Color.FromAnsi256(13),
        Ide = Color.FromAnsi256(12),
        PromptBorder = Color.FromAnsi256(8),
        PromptBorderShimmer = Color.FromAnsi256(7),
        Text = Color.FromAnsi256(15),
        Inactive = Color.FromAnsi256(7),
        InactiveShimmer = Color.FromAnsi256(15),
        Subtle = Color.FromAnsi256(8),
        Suggestion = Color.FromAnsi256(13),
        Remember = Color.FromAnsi256(13),
        Background = Color.FromAnsi256(6),
        Success = Color.FromAnsi256(10),
        Error = Color.FromAnsi256(9),
        Warning = Color.FromAnsi256(11),
        Merged = Color.FromAnsi256(13),
        WarningShimmer = Color.FromAnsi256(11),
        DiffAdded = Color.FromAnsi256(2),
        DiffRemoved = Color.FromAnsi256(1),
        DiffAddedDimmed = Color.FromAnsi256(8),
        DiffRemovedDimmed = Color.FromAnsi256(8),
        DiffAddedWord = Color.FromAnsi256(10),
        DiffRemovedWord = Color.FromAnsi256(9),
        RedForSubagentsOnly = Color.FromAnsi256(9),
        BlueForSubagentsOnly = Color.FromAnsi256(12),
        GreenForSubagentsOnly = Color.FromAnsi256(10),
        YellowForSubagentsOnly = Color.FromAnsi256(11),
        PurpleForSubagentsOnly = Color.FromAnsi256(13),
        OrangeForSubagentsOnly = Color.FromAnsi256(11),
        PinkForSubagentsOnly = Color.FromAnsi256(13),
        CyanForSubagentsOnly = Color.FromAnsi256(6),
        UserMessageBackground = Color.FromAnsi256(8),
        UserMessageBackgroundHover = Color.FromAnsi256(7),
        MessageActionsBackground = Color.FromAnsi256(8),
        SelectionBg = Color.FromAnsi256(4),
        BashMessageBackgroundColor = Color.FromAnsi256(8),
        MemoryBackgroundColor = Color.FromAnsi256(8),
        ExpandedBlockBackground = Color.FromAnsi256(8),
        PromptContextBackground = Color.FromAnsi256(8),
        ProfessionalBlue = Color.FromAnsi256(12),
        RateLimitFill = Color.FromAnsi256(13),
        RateLimitEmpty = Color.FromAnsi256(8),
        FastMode = Color.FromAnsi256(11),
        FastModeShimmer = Color.FromAnsi256(15),
        BriefLabelYou = Color.FromAnsi256(12),
        BriefLabelClaude = Color.FromAnsi256(14),
    };

    /// <summary>亮色 ANSI 主题 — 16 色系统色索引映射（白底黑字，标准 ANSI 语义）。</summary>
    public static Theme LightAnsi { get; } = Light with
    {
        Claude = Color.FromAnsi256(6),
        ClaudeShimmer = Color.FromAnsi256(14),
        ClaudeBlueForSystemSpinner = Color.FromAnsi256(4),
        ClaudeBlueShimmerForSystemSpinner = Color.FromAnsi256(12),
        Permission = Color.FromAnsi256(5),
        PermissionShimmer = Color.FromAnsi256(13),
        PlanMode = Color.FromAnsi256(2),
        AutoAccept = Color.FromAnsi256(5),
        BashBorder = Color.FromAnsi256(5),
        Ide = Color.FromAnsi256(4),
        PromptBorder = Color.FromAnsi256(7),
        PromptBorderShimmer = Color.FromAnsi256(8),
        Text = Color.FromAnsi256(0),
        Inactive = Color.FromAnsi256(8),
        InactiveShimmer = Color.FromAnsi256(7),
        Subtle = Color.FromAnsi256(7),
        Suggestion = Color.FromAnsi256(5),
        Remember = Color.FromAnsi256(4),
        Background = Color.FromAnsi256(6),
        Success = Color.FromAnsi256(2),
        Error = Color.FromAnsi256(1),
        Warning = Color.FromAnsi256(3),
        Merged = Color.FromAnsi256(5),
        WarningShimmer = Color.FromAnsi256(11),
        DiffAdded = Color.FromAnsi256(2),
        DiffRemoved = Color.FromAnsi256(1),
        DiffAddedDimmed = Color.FromAnsi256(2),
        DiffRemovedDimmed = Color.FromAnsi256(1),
        DiffAddedWord = Color.FromAnsi256(2),
        DiffRemovedWord = Color.FromAnsi256(1),
        RedForSubagentsOnly = Color.FromAnsi256(1),
        BlueForSubagentsOnly = Color.FromAnsi256(4),
        GreenForSubagentsOnly = Color.FromAnsi256(2),
        YellowForSubagentsOnly = Color.FromAnsi256(3),
        PurpleForSubagentsOnly = Color.FromAnsi256(5),
        OrangeForSubagentsOnly = Color.FromAnsi256(3),
        PinkForSubagentsOnly = Color.FromAnsi256(5),
        CyanForSubagentsOnly = Color.FromAnsi256(6),
        UserMessageBackground = Color.FromAnsi256(7),
        UserMessageBackgroundHover = Color.FromAnsi256(15),
        MessageActionsBackground = Color.FromAnsi256(7),
        SelectionBg = Color.FromAnsi256(4),
        BashMessageBackgroundColor = Color.FromAnsi256(7),
        MemoryBackgroundColor = Color.FromAnsi256(7),
        ExpandedBlockBackground = Color.FromAnsi256(7),
        PromptContextBackground = Color.FromAnsi256(7),
        CanvasBackground = Color.FromAnsi256(15),
        ProfessionalBlue = Color.FromAnsi256(4),
        RateLimitFill = Color.FromAnsi256(5),
        RateLimitEmpty = Color.FromAnsi256(7),
        FastMode = Color.FromAnsi256(3),
        FastModeShimmer = Color.FromAnsi256(11),
        BriefLabelYou = Color.FromAnsi256(4),
        BriefLabelClaude = Color.FromAnsi256(6),
    };

    // === 自适应深浅主题（五套）— 色值取自各官方调色板，深浅变体按终端深浅/时段由 Resolve 选择 ===
    // 主题名在 ThemeSelection 解析：深色终端/夜间取暗变体，浅色终端/白天取亮变体。

    /// <summary>Catppuccin Mocha（暗）— 来源：Catppuccin Mocha 官方调色板。</summary>
    public static Theme CatppuccinMocha { get; } = Dark with
    {
        Claude = Color.FromRgb(245, 194, 231),
        ClaudeShimmer = Color.FromRgb(248, 214, 240),
        ClaudeBlueForSystemSpinner = Color.FromRgb(137, 180, 250),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(174, 190, 254),
        Permission = Color.FromRgb(203, 166, 247),
        PermissionShimmer = Color.FromRgb(220, 196, 250),
        PlanMode = Color.FromRgb(148, 226, 213),
        AutoAccept = Color.FromRgb(180, 190, 254),
        BashBorder = Color.FromRgb(245, 194, 231),
        Ide = Color.FromRgb(137, 180, 250),
        PromptBorder = Color.FromRgb(108, 112, 134),
        PromptBorderShimmer = Color.FromRgb(127, 132, 156),
        Text = Color.FromRgb(205, 214, 244),
        Inactive = Color.FromRgb(166, 173, 200),
        InactiveShimmer = Color.FromRgb(190, 196, 218),
        Subtle = Color.FromRgb(108, 112, 134),
        Suggestion = Color.FromRgb(203, 166, 247),
        Remember = Color.FromRgb(203, 166, 247),
        Background = Color.FromRgb(137, 220, 235),
        Success = Color.FromRgb(166, 227, 161),
        Error = Color.FromRgb(243, 139, 168),
        Warning = Color.FromRgb(249, 226, 175),
        Merged = Color.FromRgb(203, 166, 247),
        WarningShimmer = Color.FromRgb(253, 236, 200),
        DiffAdded = Color.FromRgb(49, 50, 68),
        DiffRemoved = Color.FromRgb(69, 71, 90),
        DiffAddedDimmed = Color.FromRgb(58, 61, 80),
        DiffRemovedDimmed = Color.FromRgb(78, 80, 98),
        DiffAddedWord = Color.FromRgb(166, 227, 161),
        DiffRemovedWord = Color.FromRgb(243, 139, 168),
        RedForSubagentsOnly = Color.FromRgb(243, 139, 168),
        BlueForSubagentsOnly = Color.FromRgb(137, 180, 250),
        GreenForSubagentsOnly = Color.FromRgb(166, 227, 161),
        YellowForSubagentsOnly = Color.FromRgb(249, 226, 175),
        PurpleForSubagentsOnly = Color.FromRgb(203, 166, 247),
        OrangeForSubagentsOnly = Color.FromRgb(250, 179, 135),
        PinkForSubagentsOnly = Color.FromRgb(245, 194, 231),
        CyanForSubagentsOnly = Color.FromRgb(137, 220, 235),
        UserMessageBackground = Color.FromRgb(49, 50, 68),
        UserMessageBackgroundHover = Color.FromRgb(69, 71, 90),
        MessageActionsBackground = Color.FromRgb(24, 24, 37),
        SelectionBg = Color.FromRgb(69, 71, 90),
        BashMessageBackgroundColor = Color.FromRgb(38, 35, 58),
        MemoryBackgroundColor = Color.FromRgb(24, 24, 37),
        ExpandedBlockBackground = Color.FromRgb(35, 35, 54),
        PromptContextBackground = Color.FromRgb(49, 46, 68),
        ProfessionalBlue = Color.FromRgb(137, 180, 250),
        RateLimitFill = Color.FromRgb(203, 166, 247),
        RateLimitEmpty = Color.FromRgb(49, 50, 68),
        FastMode = Color.FromRgb(250, 179, 135),
        FastModeShimmer = Color.FromRgb(253, 209, 170),
        BriefLabelYou = Color.FromRgb(137, 180, 250),
        BriefLabelClaude = Color.FromRgb(245, 194, 231),
        LogoGradient = [Color.FromRgb(137, 180, 250), Color.FromRgb(203, 166, 247), Color.FromRgb(245, 194, 231)],
        RainbowRed = Color.FromRgb(243, 139, 168),
        RainbowOrange = Color.FromRgb(250, 179, 135),
        RainbowYellow = Color.FromRgb(249, 226, 175),
        RainbowGreen = Color.FromRgb(166, 227, 161),
        RainbowBlue = Color.FromRgb(137, 180, 250),
        RainbowIndigo = Color.FromRgb(180, 190, 254),
        RainbowViolet = Color.FromRgb(203, 166, 247),
    };

    /// <summary>Catppuccin Latte（亮）— 来源：Catppuccin Latte 官方调色板。</summary>
    public static Theme CatppuccinLatte { get; } = Light with
    {
        Claude = Color.FromRgb(234, 118, 203),
        ClaudeShimmer = Color.FromRgb(240, 154, 216),
        ClaudeBlueForSystemSpinner = Color.FromRgb(30, 102, 245),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(90, 139, 250),
        Permission = Color.FromRgb(136, 57, 239),
        PermissionShimmer = Color.FromRgb(168, 110, 245),
        PlanMode = Color.FromRgb(23, 146, 153),
        AutoAccept = Color.FromRgb(114, 135, 253),
        BashBorder = Color.FromRgb(234, 118, 203),
        Ide = Color.FromRgb(30, 102, 245),
        PromptBorder = Color.FromRgb(156, 160, 176),
        PromptBorderShimmer = Color.FromRgb(140, 143, 161),
        Text = Color.FromRgb(76, 79, 105),
        Inactive = Color.FromRgb(108, 111, 133),
        InactiveShimmer = Color.FromRgb(132, 135, 153),
        Subtle = Color.FromRgb(156, 160, 176),
        Suggestion = Color.FromRgb(136, 57, 239),
        Remember = Color.FromRgb(136, 57, 239),
        Background = Color.FromRgb(4, 165, 229),
        Success = Color.FromRgb(64, 160, 43),
        Error = Color.FromRgb(210, 15, 57),
        Warning = Color.FromRgb(223, 142, 29),
        Merged = Color.FromRgb(136, 57, 239),
        WarningShimmer = Color.FromRgb(238, 178, 86),
        DiffAdded = Color.FromRgb(204, 208, 218),
        DiffRemoved = Color.FromRgb(188, 192, 204),
        DiffAddedDimmed = Color.FromRgb(222, 224, 232),
        DiffRemovedDimmed = Color.FromRgb(210, 213, 222),
        DiffAddedWord = Color.FromRgb(64, 160, 43),
        DiffRemovedWord = Color.FromRgb(210, 15, 57),
        RedForSubagentsOnly = Color.FromRgb(210, 15, 57),
        BlueForSubagentsOnly = Color.FromRgb(30, 102, 245),
        GreenForSubagentsOnly = Color.FromRgb(64, 160, 43),
        YellowForSubagentsOnly = Color.FromRgb(223, 142, 29),
        PurpleForSubagentsOnly = Color.FromRgb(136, 57, 239),
        OrangeForSubagentsOnly = Color.FromRgb(254, 100, 11),
        PinkForSubagentsOnly = Color.FromRgb(234, 118, 203),
        CyanForSubagentsOnly = Color.FromRgb(4, 165, 229),
        UserMessageBackground = Color.FromRgb(204, 208, 218),
        UserMessageBackgroundHover = Color.FromRgb(239, 241, 245),
        MessageActionsBackground = Color.FromRgb(188, 192, 204),
        SelectionBg = Color.FromRgb(156, 176, 217),
        BashMessageBackgroundColor = Color.FromRgb(244, 237, 230),
        MemoryBackgroundColor = Color.FromRgb(230, 233, 239),
        ExpandedBlockBackground = Color.FromRgb(221, 227, 240),
        PromptContextBackground = Color.FromRgb(232, 222, 240),
        CanvasBackground = Color.FromRgb(239, 241, 245),
        ProfessionalBlue = Color.FromRgb(30, 102, 245),
        RateLimitFill = Color.FromRgb(136, 57, 239),
        RateLimitEmpty = Color.FromRgb(188, 192, 204),
        FastMode = Color.FromRgb(254, 100, 11),
        FastModeShimmer = Color.FromRgb(254, 140, 70),
        BriefLabelYou = Color.FromRgb(30, 102, 245),
        BriefLabelClaude = Color.FromRgb(234, 118, 203),
        LogoGradient = [Color.FromRgb(30, 102, 245), Color.FromRgb(136, 57, 239), Color.FromRgb(234, 118, 203)],
        RainbowRed = Color.FromRgb(210, 15, 57),
        RainbowOrange = Color.FromRgb(254, 100, 11),
        RainbowYellow = Color.FromRgb(223, 142, 29),
        RainbowGreen = Color.FromRgb(64, 160, 43),
        RainbowBlue = Color.FromRgb(30, 102, 245),
        RainbowIndigo = Color.FromRgb(114, 135, 253),
        RainbowViolet = Color.FromRgb(136, 57, 239),
    };

    /// <summary>Tokyo Night（暗）— 来源：Tokyo Night 官方调色板。</summary>
    public static Theme TokyoNight { get; } = Dark with
    {
        Claude = Color.FromRgb(255, 158, 100),
        ClaudeShimmer = Color.FromRgb(255, 184, 135),
        ClaudeBlueForSystemSpinner = Color.FromRgb(122, 162, 247),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(160, 186, 250),
        Permission = Color.FromRgb(187, 154, 247),
        PermissionShimmer = Color.FromRgb(207, 184, 250),
        PlanMode = Color.FromRgb(26, 188, 156),
        AutoAccept = Color.FromRgb(187, 154, 247),
        BashBorder = Color.FromRgb(187, 154, 247),
        Ide = Color.FromRgb(122, 162, 247),
        PromptBorder = Color.FromRgb(86, 95, 137),
        PromptBorderShimmer = Color.FromRgb(122, 130, 171),
        Text = Color.FromRgb(192, 202, 245),
        Inactive = Color.FromRgb(122, 130, 171),
        InactiveShimmer = Color.FromRgb(155, 163, 196),
        Subtle = Color.FromRgb(86, 95, 137),
        Suggestion = Color.FromRgb(187, 154, 247),
        Remember = Color.FromRgb(187, 154, 247),
        Background = Color.FromRgb(125, 207, 255),
        Success = Color.FromRgb(158, 206, 106),
        Error = Color.FromRgb(247, 118, 142),
        Warning = Color.FromRgb(224, 175, 104),
        Merged = Color.FromRgb(187, 154, 247),
        WarningShimmer = Color.FromRgb(235, 198, 135),
        DiffAdded = Color.FromRgb(41, 46, 66),
        DiffRemoved = Color.FromRgb(59, 66, 97),
        DiffAddedDimmed = Color.FromRgb(50, 55, 78),
        DiffRemovedDimmed = Color.FromRgb(68, 74, 104),
        DiffAddedWord = Color.FromRgb(158, 206, 106),
        DiffRemovedWord = Color.FromRgb(247, 118, 142),
        RedForSubagentsOnly = Color.FromRgb(247, 118, 142),
        BlueForSubagentsOnly = Color.FromRgb(122, 162, 247),
        GreenForSubagentsOnly = Color.FromRgb(158, 206, 106),
        YellowForSubagentsOnly = Color.FromRgb(224, 175, 104),
        PurpleForSubagentsOnly = Color.FromRgb(187, 154, 247),
        OrangeForSubagentsOnly = Color.FromRgb(255, 158, 100),
        PinkForSubagentsOnly = Color.FromRgb(219, 75, 75),
        CyanForSubagentsOnly = Color.FromRgb(125, 207, 255),
        UserMessageBackground = Color.FromRgb(41, 46, 66),
        UserMessageBackgroundHover = Color.FromRgb(59, 66, 97),
        MessageActionsBackground = Color.FromRgb(21, 22, 30),
        SelectionBg = Color.FromRgb(59, 66, 97),
        BashMessageBackgroundColor = Color.FromRgb(36, 40, 59),
        MemoryBackgroundColor = Color.FromRgb(21, 22, 30),
        ExpandedBlockBackground = Color.FromRgb(26, 27, 38),
        PromptContextBackground = Color.FromRgb(42, 46, 68),
        ProfessionalBlue = Color.FromRgb(122, 162, 247),
        RateLimitFill = Color.FromRgb(187, 154, 247),
        RateLimitEmpty = Color.FromRgb(59, 66, 97),
        FastMode = Color.FromRgb(255, 158, 100),
        FastModeShimmer = Color.FromRgb(255, 190, 140),
        BriefLabelYou = Color.FromRgb(122, 162, 247),
        BriefLabelClaude = Color.FromRgb(255, 158, 100),
        LogoGradient = [Color.FromRgb(122, 162, 247), Color.FromRgb(187, 154, 247), Color.FromRgb(125, 207, 255)],
        RainbowRed = Color.FromRgb(247, 118, 142),
        RainbowOrange = Color.FromRgb(255, 158, 100),
        RainbowYellow = Color.FromRgb(224, 175, 104),
        RainbowGreen = Color.FromRgb(158, 206, 106),
        RainbowBlue = Color.FromRgb(122, 162, 247),
        RainbowIndigo = Color.FromRgb(187, 154, 247),
        RainbowViolet = Color.FromRgb(192, 202, 245),
    };

    /// <summary>Tokyo Night Day（亮）— 来源：Tokyo Night Day 官方调色板。</summary>
    public static Theme TokyoNightDay { get; } = Light with
    {
        Claude = Color.FromRgb(183, 113, 29),
        ClaudeShimmer = Color.FromRgb(205, 143, 62),
        ClaudeBlueForSystemSpinner = Color.FromRgb(52, 84, 138),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(92, 122, 170),
        Permission = Color.FromRgb(152, 94, 175),
        PermissionShimmer = Color.FromRgb(180, 134, 196),
        PlanMode = Color.FromRgb(21, 146, 158),
        AutoAccept = Color.FromRgb(152, 94, 175),
        BashBorder = Color.FromRgb(152, 94, 175),
        Ide = Color.FromRgb(52, 84, 138),
        PromptBorder = Color.FromRgb(140, 143, 161),
        PromptBorderShimmer = Color.FromRgb(122, 130, 171),
        Text = Color.FromRgb(52, 59, 88),
        Inactive = Color.FromRgb(122, 130, 171),
        InactiveShimmer = Color.FromRgb(150, 156, 184),
        Subtle = Color.FromRgb(86, 95, 137),
        Suggestion = Color.FromRgb(152, 94, 175),
        Remember = Color.FromRgb(152, 94, 175),
        Background = Color.FromRgb(14, 124, 123),
        Success = Color.FromRgb(56, 139, 125),
        Error = Color.FromRgb(158, 40, 54),
        Warning = Color.FromRgb(143, 94, 21),
        Merged = Color.FromRgb(152, 94, 175),
        WarningShimmer = Color.FromRgb(178, 128, 55),
        DiffAdded = Color.FromRgb(233, 233, 236),
        DiffRemoved = Color.FromRgb(223, 216, 218),
        DiffAddedDimmed = Color.FromRgb(242, 242, 244),
        DiffRemovedDimmed = Color.FromRgb(238, 233, 234),
        DiffAddedWord = Color.FromRgb(56, 139, 125),
        DiffRemovedWord = Color.FromRgb(158, 40, 54),
        RedForSubagentsOnly = Color.FromRgb(158, 40, 54),
        BlueForSubagentsOnly = Color.FromRgb(52, 84, 138),
        GreenForSubagentsOnly = Color.FromRgb(56, 139, 125),
        YellowForSubagentsOnly = Color.FromRgb(143, 94, 21),
        PurpleForSubagentsOnly = Color.FromRgb(152, 94, 175),
        OrangeForSubagentsOnly = Color.FromRgb(183, 113, 29),
        PinkForSubagentsOnly = Color.FromRgb(152, 94, 175),
        CyanForSubagentsOnly = Color.FromRgb(21, 146, 158),
        UserMessageBackground = Color.FromRgb(233, 233, 236),
        UserMessageBackgroundHover = Color.FromRgb(244, 245, 247),
        MessageActionsBackground = Color.FromRgb(216, 218, 226),
        SelectionBg = Color.FromRgb(185, 198, 224),
        BashMessageBackgroundColor = Color.FromRgb(245, 239, 239),
        MemoryBackgroundColor = Color.FromRgb(230, 234, 240),
        ExpandedBlockBackground = Color.FromRgb(232, 236, 243),
        PromptContextBackground = Color.FromRgb(237, 230, 240),
        CanvasBackground = Color.FromRgb(225, 226, 231),
        ProfessionalBlue = Color.FromRgb(52, 84, 138),
        RateLimitFill = Color.FromRgb(152, 94, 175),
        RateLimitEmpty = Color.FromRgb(216, 218, 226),
        FastMode = Color.FromRgb(183, 113, 29),
        FastModeShimmer = Color.FromRgb(215, 143, 62),
        BriefLabelYou = Color.FromRgb(52, 84, 138),
        BriefLabelClaude = Color.FromRgb(183, 113, 29),
        LogoGradient = [Color.FromRgb(52, 84, 138), Color.FromRgb(152, 94, 175), Color.FromRgb(21, 146, 158)],
        RainbowRed = Color.FromRgb(158, 40, 54),
        RainbowOrange = Color.FromRgb(183, 113, 29),
        RainbowYellow = Color.FromRgb(143, 94, 21),
        RainbowGreen = Color.FromRgb(56, 139, 125),
        RainbowBlue = Color.FromRgb(52, 84, 138),
        RainbowIndigo = Color.FromRgb(152, 94, 175),
        RainbowViolet = Color.FromRgb(52, 59, 88),
    };

    /// <summary>Nord 暗色（暗）— 来源：Nord 官方 Polar Night / Frost / Snow Storm 调色板。</summary>
    public static Theme Nord { get; } = Dark with
    {
        Claude = Color.FromRgb(208, 135, 112),
        ClaudeShimmer = Color.FromRgb(224, 165, 145),
        ClaudeBlueForSystemSpinner = Color.FromRgb(94, 129, 172),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(130, 157, 190),
        Permission = Color.FromRgb(180, 142, 173),
        PermissionShimmer = Color.FromRgb(202, 174, 196),
        PlanMode = Color.FromRgb(143, 188, 187),
        AutoAccept = Color.FromRgb(180, 142, 173),
        BashBorder = Color.FromRgb(180, 142, 173),
        Ide = Color.FromRgb(94, 129, 172),
        PromptBorder = Color.FromRgb(76, 86, 106),
        PromptBorderShimmer = Color.FromRgb(94, 129, 172),
        Text = Color.FromRgb(236, 239, 244),
        Inactive = Color.FromRgb(216, 222, 233),
        InactiveShimmer = Color.FromRgb(228, 232, 240),
        Subtle = Color.FromRgb(76, 86, 106),
        Suggestion = Color.FromRgb(180, 142, 173),
        Remember = Color.FromRgb(180, 142, 173),
        Background = Color.FromRgb(136, 192, 208),
        Success = Color.FromRgb(163, 190, 140),
        Error = Color.FromRgb(191, 97, 106),
        Warning = Color.FromRgb(235, 203, 139),
        Merged = Color.FromRgb(180, 142, 173),
        WarningShimmer = Color.FromRgb(245, 222, 170),
        DiffAdded = Color.FromRgb(67, 76, 94),
        DiffRemoved = Color.FromRgb(59, 66, 82),
        DiffAddedDimmed = Color.FromRgb(78, 86, 102),
        DiffRemovedDimmed = Color.FromRgb(70, 76, 90),
        DiffAddedWord = Color.FromRgb(163, 190, 140),
        DiffRemovedWord = Color.FromRgb(191, 97, 106),
        RedForSubagentsOnly = Color.FromRgb(191, 97, 106),
        BlueForSubagentsOnly = Color.FromRgb(94, 129, 172),
        GreenForSubagentsOnly = Color.FromRgb(163, 190, 140),
        YellowForSubagentsOnly = Color.FromRgb(235, 203, 139),
        PurpleForSubagentsOnly = Color.FromRgb(180, 142, 173),
        OrangeForSubagentsOnly = Color.FromRgb(208, 135, 112),
        PinkForSubagentsOnly = Color.FromRgb(180, 142, 173),
        CyanForSubagentsOnly = Color.FromRgb(143, 188, 187),
        UserMessageBackground = Color.FromRgb(59, 66, 82),
        UserMessageBackgroundHover = Color.FromRgb(67, 76, 94),
        MessageActionsBackground = Color.FromRgb(46, 52, 64),
        SelectionBg = Color.FromRgb(67, 76, 94),
        BashMessageBackgroundColor = Color.FromRgb(59, 66, 82),
        MemoryBackgroundColor = Color.FromRgb(46, 52, 64),
        ExpandedBlockBackground = Color.FromRgb(46, 52, 64),
        PromptContextBackground = Color.FromRgb(59, 66, 82),
        ProfessionalBlue = Color.FromRgb(94, 129, 172),
        RateLimitFill = Color.FromRgb(180, 142, 173),
        RateLimitEmpty = Color.FromRgb(59, 66, 82),
        FastMode = Color.FromRgb(208, 135, 112),
        FastModeShimmer = Color.FromRgb(224, 165, 145),
        BriefLabelYou = Color.FromRgb(136, 192, 208),
        BriefLabelClaude = Color.FromRgb(208, 135, 112),
        LogoGradient = [Color.FromRgb(136, 192, 208), Color.FromRgb(94, 129, 172), Color.FromRgb(180, 142, 173)],
        RainbowRed = Color.FromRgb(191, 97, 106),
        RainbowOrange = Color.FromRgb(208, 135, 112),
        RainbowYellow = Color.FromRgb(235, 203, 139),
        RainbowGreen = Color.FromRgb(163, 190, 140),
        RainbowBlue = Color.FromRgb(136, 192, 208),
        RainbowIndigo = Color.FromRgb(94, 129, 172),
        RainbowViolet = Color.FromRgb(180, 142, 173),
    };

    /// <summary>Nord 亮色（亮）— 来源：Nord Snow Storm 亮底 + Polar Night 深字，配色对称派生自官方调色板。</summary>
    public static Theme NordLight { get; } = Light with
    {
        Claude = Color.FromRgb(166, 94, 58),
        ClaudeShimmer = Color.FromRgb(196, 124, 88),
        ClaudeBlueForSystemSpinner = Color.FromRgb(59, 102, 153),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(100, 138, 184),
        Permission = Color.FromRgb(122, 82, 144),
        PermissionShimmer = Color.FromRgb(150, 116, 170),
        PlanMode = Color.FromRgb(62, 143, 143),
        AutoAccept = Color.FromRgb(122, 82, 144),
        BashBorder = Color.FromRgb(122, 82, 144),
        Ide = Color.FromRgb(59, 102, 153),
        PromptBorder = Color.FromRgb(129, 161, 193),
        PromptBorderShimmer = Color.FromRgb(94, 129, 172),
        Text = Color.FromRgb(46, 52, 64),
        Inactive = Color.FromRgb(76, 86, 106),
        InactiveShimmer = Color.FromRgb(110, 120, 138),
        Subtle = Color.FromRgb(129, 161, 193),
        Suggestion = Color.FromRgb(122, 82, 144),
        Remember = Color.FromRgb(122, 82, 144),
        Background = Color.FromRgb(94, 129, 172),
        Success = Color.FromRgb(94, 126, 78),
        Error = Color.FromRgb(158, 59, 68),
        Warning = Color.FromRgb(154, 123, 30),
        Merged = Color.FromRgb(122, 82, 144),
        WarningShimmer = Color.FromRgb(184, 150, 64),
        DiffAdded = Color.FromRgb(229, 233, 240),
        DiffRemoved = Color.FromRgb(216, 222, 233),
        DiffAddedDimmed = Color.FromRgb(238, 240, 244),
        DiffRemovedDimmed = Color.FromRgb(232, 235, 240),
        DiffAddedWord = Color.FromRgb(94, 126, 78),
        DiffRemovedWord = Color.FromRgb(158, 59, 68),
        RedForSubagentsOnly = Color.FromRgb(158, 59, 68),
        BlueForSubagentsOnly = Color.FromRgb(59, 102, 153),
        GreenForSubagentsOnly = Color.FromRgb(94, 126, 78),
        YellowForSubagentsOnly = Color.FromRgb(154, 123, 30),
        PurpleForSubagentsOnly = Color.FromRgb(122, 82, 144),
        OrangeForSubagentsOnly = Color.FromRgb(166, 94, 58),
        PinkForSubagentsOnly = Color.FromRgb(122, 82, 144),
        CyanForSubagentsOnly = Color.FromRgb(62, 143, 143),
        UserMessageBackground = Color.FromRgb(229, 233, 240),
        UserMessageBackgroundHover = Color.FromRgb(236, 239, 244),
        MessageActionsBackground = Color.FromRgb(216, 222, 233),
        SelectionBg = Color.FromRgb(184, 204, 220),
        BashMessageBackgroundColor = Color.FromRgb(239, 237, 230),
        MemoryBackgroundColor = Color.FromRgb(233, 236, 239),
        ExpandedBlockBackground = Color.FromRgb(228, 234, 240),
        PromptContextBackground = Color.FromRgb(237, 231, 240),
        CanvasBackground = Color.FromRgb(236, 239, 244),
        ProfessionalBlue = Color.FromRgb(59, 102, 153),
        RateLimitFill = Color.FromRgb(122, 82, 144),
        RateLimitEmpty = Color.FromRgb(216, 222, 233),
        FastMode = Color.FromRgb(166, 94, 58),
        FastModeShimmer = Color.FromRgb(196, 124, 88),
        BriefLabelYou = Color.FromRgb(59, 102, 153),
        BriefLabelClaude = Color.FromRgb(166, 94, 58),
        LogoGradient = [Color.FromRgb(59, 102, 153), Color.FromRgb(122, 82, 144), Color.FromRgb(62, 143, 143)],
        RainbowRed = Color.FromRgb(158, 59, 68),
        RainbowOrange = Color.FromRgb(166, 94, 58),
        RainbowYellow = Color.FromRgb(154, 123, 30),
        RainbowGreen = Color.FromRgb(94, 126, 78),
        RainbowBlue = Color.FromRgb(94, 129, 172),
        RainbowIndigo = Color.FromRgb(59, 102, 153),
        RainbowViolet = Color.FromRgb(122, 82, 144),
    };

    /// <summary>Rosé Pine（暗）— 来源：Rosé Pine Main 官方调色板。</summary>
    public static Theme RosePine { get; } = Dark with
    {
        Claude = Color.FromRgb(235, 188, 186),
        ClaudeShimmer = Color.FromRgb(243, 210, 209),
        ClaudeBlueForSystemSpinner = Color.FromRgb(156, 207, 216),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(187, 222, 228),
        Permission = Color.FromRgb(196, 167, 231),
        PermissionShimmer = Color.FromRgb(216, 196, 240),
        PlanMode = Color.FromRgb(49, 116, 143),
        AutoAccept = Color.FromRgb(196, 167, 231),
        BashBorder = Color.FromRgb(196, 167, 231),
        Ide = Color.FromRgb(156, 207, 216),
        PromptBorder = Color.FromRgb(110, 106, 134),
        PromptBorderShimmer = Color.FromRgb(144, 140, 170),
        Text = Color.FromRgb(224, 222, 244),
        Inactive = Color.FromRgb(144, 140, 170),
        InactiveShimmer = Color.FromRgb(176, 173, 198),
        Subtle = Color.FromRgb(110, 106, 134),
        Suggestion = Color.FromRgb(196, 167, 231),
        Remember = Color.FromRgb(196, 167, 231),
        Background = Color.FromRgb(156, 207, 216),
        Success = Color.FromRgb(156, 207, 216),
        Error = Color.FromRgb(235, 111, 146),
        Warning = Color.FromRgb(246, 193, 119),
        Merged = Color.FromRgb(196, 167, 231),
        WarningShimmer = Color.FromRgb(250, 216, 160),
        DiffAdded = Color.FromRgb(38, 35, 58),
        DiffRemoved = Color.FromRgb(31, 29, 46),
        DiffAddedDimmed = Color.FromRgb(48, 45, 68),
        DiffRemovedDimmed = Color.FromRgb(42, 40, 60),
        DiffAddedWord = Color.FromRgb(156, 207, 216),
        DiffRemovedWord = Color.FromRgb(235, 111, 146),
        RedForSubagentsOnly = Color.FromRgb(235, 111, 146),
        BlueForSubagentsOnly = Color.FromRgb(156, 207, 216),
        GreenForSubagentsOnly = Color.FromRgb(49, 116, 143),
        YellowForSubagentsOnly = Color.FromRgb(246, 193, 119),
        PurpleForSubagentsOnly = Color.FromRgb(196, 167, 231),
        OrangeForSubagentsOnly = Color.FromRgb(235, 188, 186),
        PinkForSubagentsOnly = Color.FromRgb(235, 111, 146),
        CyanForSubagentsOnly = Color.FromRgb(156, 207, 216),
        UserMessageBackground = Color.FromRgb(31, 29, 46),
        UserMessageBackgroundHover = Color.FromRgb(38, 35, 58),
        MessageActionsBackground = Color.FromRgb(25, 23, 36),
        SelectionBg = Color.FromRgb(38, 35, 58),
        BashMessageBackgroundColor = Color.FromRgb(33, 32, 46),
        MemoryBackgroundColor = Color.FromRgb(25, 23, 36),
        ExpandedBlockBackground = Color.FromRgb(31, 29, 46),
        PromptContextBackground = Color.FromRgb(38, 35, 58),
        ProfessionalBlue = Color.FromRgb(156, 207, 216),
        RateLimitFill = Color.FromRgb(196, 167, 231),
        RateLimitEmpty = Color.FromRgb(38, 35, 58),
        FastMode = Color.FromRgb(235, 188, 186),
        FastModeShimmer = Color.FromRgb(243, 210, 209),
        BriefLabelYou = Color.FromRgb(156, 207, 216),
        BriefLabelClaude = Color.FromRgb(235, 188, 186),
        LogoGradient = [Color.FromRgb(235, 188, 186), Color.FromRgb(196, 167, 231), Color.FromRgb(156, 207, 216)],
        RainbowRed = Color.FromRgb(235, 111, 146),
        RainbowOrange = Color.FromRgb(235, 188, 186),
        RainbowYellow = Color.FromRgb(246, 193, 119),
        RainbowGreen = Color.FromRgb(49, 116, 143),
        RainbowBlue = Color.FromRgb(156, 207, 216),
        RainbowIndigo = Color.FromRgb(196, 167, 231),
        RainbowViolet = Color.FromRgb(144, 140, 170),
    };

    /// <summary>Rosé Pine Dawn（亮）— 来源：Rosé Pine Dawn 官方调色板。</summary>
    public static Theme RosePineDawn { get; } = Light with
    {
        Claude = Color.FromRgb(215, 130, 126),
        ClaudeShimmer = Color.FromRgb(232, 160, 156),
        ClaudeBlueForSystemSpinner = Color.FromRgb(86, 148, 159),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(126, 176, 186),
        Permission = Color.FromRgb(144, 122, 169),
        PermissionShimmer = Color.FromRgb(172, 152, 192),
        PlanMode = Color.FromRgb(40, 105, 131),
        AutoAccept = Color.FromRgb(144, 122, 169),
        BashBorder = Color.FromRgb(144, 122, 169),
        Ide = Color.FromRgb(86, 148, 159),
        PromptBorder = Color.FromRgb(152, 147, 165),
        PromptBorderShimmer = Color.FromRgb(121, 117, 147),
        Text = Color.FromRgb(87, 82, 121),
        Inactive = Color.FromRgb(121, 117, 147),
        InactiveShimmer = Color.FromRgb(150, 146, 168),
        Subtle = Color.FromRgb(152, 147, 165),
        Suggestion = Color.FromRgb(144, 122, 169),
        Remember = Color.FromRgb(144, 122, 169),
        Background = Color.FromRgb(86, 148, 159),
        Success = Color.FromRgb(40, 105, 131),
        Error = Color.FromRgb(180, 99, 122),
        Warning = Color.FromRgb(234, 157, 52),
        Merged = Color.FromRgb(144, 122, 169),
        WarningShimmer = Color.FromRgb(242, 186, 102),
        DiffAdded = Color.FromRgb(242, 233, 225),
        DiffRemoved = Color.FromRgb(223, 216, 218),
        DiffAddedDimmed = Color.FromRgb(247, 240, 235),
        DiffRemovedDimmed = Color.FromRgb(236, 229, 230),
        DiffAddedWord = Color.FromRgb(40, 105, 131),
        DiffRemovedWord = Color.FromRgb(180, 99, 122),
        RedForSubagentsOnly = Color.FromRgb(180, 99, 122),
        BlueForSubagentsOnly = Color.FromRgb(86, 148, 159),
        GreenForSubagentsOnly = Color.FromRgb(40, 105, 131),
        YellowForSubagentsOnly = Color.FromRgb(234, 157, 52),
        PurpleForSubagentsOnly = Color.FromRgb(144, 122, 169),
        OrangeForSubagentsOnly = Color.FromRgb(215, 130, 126),
        PinkForSubagentsOnly = Color.FromRgb(180, 99, 122),
        CyanForSubagentsOnly = Color.FromRgb(86, 148, 159),
        UserMessageBackground = Color.FromRgb(242, 233, 225),
        UserMessageBackgroundHover = Color.FromRgb(250, 244, 237),
        MessageActionsBackground = Color.FromRgb(237, 230, 224),
        SelectionBg = Color.FromRgb(216, 205, 217),
        BashMessageBackgroundColor = Color.FromRgb(247, 237, 232),
        MemoryBackgroundColor = Color.FromRgb(241, 233, 228),
        ExpandedBlockBackground = Color.FromRgb(239, 230, 238),
        PromptContextBackground = Color.FromRgb(240, 231, 240),
        CanvasBackground = Color.FromRgb(250, 244, 237),
        ProfessionalBlue = Color.FromRgb(86, 148, 159),
        RateLimitFill = Color.FromRgb(144, 122, 169),
        RateLimitEmpty = Color.FromRgb(237, 230, 224),
        FastMode = Color.FromRgb(215, 130, 126),
        FastModeShimmer = Color.FromRgb(232, 160, 156),
        BriefLabelYou = Color.FromRgb(86, 148, 159),
        BriefLabelClaude = Color.FromRgb(215, 130, 126),
        LogoGradient = [Color.FromRgb(40, 105, 131), Color.FromRgb(144, 122, 169), Color.FromRgb(215, 130, 126)],
        RainbowRed = Color.FromRgb(180, 99, 122),
        RainbowOrange = Color.FromRgb(215, 130, 126),
        RainbowYellow = Color.FromRgb(234, 157, 52),
        RainbowGreen = Color.FromRgb(40, 105, 131),
        RainbowBlue = Color.FromRgb(86, 148, 159),
        RainbowIndigo = Color.FromRgb(144, 122, 169),
        RainbowViolet = Color.FromRgb(121, 117, 147),
    };

    /// <summary>Gruvbox Dark（暗）— 来源：Gruvbox Dark 官方调色板。</summary>
    public static Theme GruvboxDark { get; } = Dark with
    {
        Claude = Color.FromRgb(254, 128, 25),
        ClaudeShimmer = Color.FromRgb(255, 165, 90),
        ClaudeBlueForSystemSpinner = Color.FromRgb(131, 165, 152),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(167, 190, 181),
        Permission = Color.FromRgb(211, 134, 155),
        PermissionShimmer = Color.FromRgb(226, 166, 184),
        PlanMode = Color.FromRgb(142, 192, 124),
        AutoAccept = Color.FromRgb(211, 134, 155),
        BashBorder = Color.FromRgb(211, 134, 155),
        Ide = Color.FromRgb(131, 165, 152),
        PromptBorder = Color.FromRgb(146, 131, 116),
        PromptBorderShimmer = Color.FromRgb(189, 174, 147),
        Text = Color.FromRgb(235, 219, 178),
        Inactive = Color.FromRgb(213, 196, 161),
        InactiveShimmer = Color.FromRgb(229, 215, 188),
        Subtle = Color.FromRgb(146, 131, 116),
        Suggestion = Color.FromRgb(211, 134, 155),
        Remember = Color.FromRgb(211, 134, 155),
        Background = Color.FromRgb(142, 192, 124),
        Success = Color.FromRgb(142, 192, 124),
        Error = Color.FromRgb(251, 73, 52),
        Warning = Color.FromRgb(250, 189, 47),
        Merged = Color.FromRgb(211, 134, 155),
        WarningShimmer = Color.FromRgb(253, 216, 120),
        DiffAdded = Color.FromRgb(80, 73, 69),
        DiffRemoved = Color.FromRgb(60, 56, 54),
        DiffAddedDimmed = Color.FromRgb(92, 85, 80),
        DiffRemovedDimmed = Color.FromRgb(74, 69, 66),
        DiffAddedWord = Color.FromRgb(142, 192, 124),
        DiffRemovedWord = Color.FromRgb(251, 73, 52),
        RedForSubagentsOnly = Color.FromRgb(251, 73, 52),
        BlueForSubagentsOnly = Color.FromRgb(131, 165, 152),
        GreenForSubagentsOnly = Color.FromRgb(184, 187, 38),
        YellowForSubagentsOnly = Color.FromRgb(250, 189, 47),
        PurpleForSubagentsOnly = Color.FromRgb(211, 134, 155),
        OrangeForSubagentsOnly = Color.FromRgb(254, 128, 25),
        PinkForSubagentsOnly = Color.FromRgb(211, 134, 155),
        CyanForSubagentsOnly = Color.FromRgb(142, 192, 124),
        UserMessageBackground = Color.FromRgb(60, 56, 54),
        UserMessageBackgroundHover = Color.FromRgb(80, 73, 69),
        MessageActionsBackground = Color.FromRgb(40, 40, 40),
        SelectionBg = Color.FromRgb(80, 73, 69),
        BashMessageBackgroundColor = Color.FromRgb(50, 48, 47),
        MemoryBackgroundColor = Color.FromRgb(40, 40, 40),
        ExpandedBlockBackground = Color.FromRgb(50, 48, 47),
        PromptContextBackground = Color.FromRgb(60, 56, 54),
        ProfessionalBlue = Color.FromRgb(131, 165, 152),
        RateLimitFill = Color.FromRgb(211, 134, 155),
        RateLimitEmpty = Color.FromRgb(80, 73, 69),
        FastMode = Color.FromRgb(254, 128, 25),
        FastModeShimmer = Color.FromRgb(255, 165, 90),
        BriefLabelYou = Color.FromRgb(131, 165, 152),
        BriefLabelClaude = Color.FromRgb(254, 128, 25),
        LogoGradient = [Color.FromRgb(254, 128, 25), Color.FromRgb(250, 189, 47), Color.FromRgb(142, 192, 124)],
        RainbowRed = Color.FromRgb(251, 73, 52),
        RainbowOrange = Color.FromRgb(254, 128, 25),
        RainbowYellow = Color.FromRgb(250, 189, 47),
        RainbowGreen = Color.FromRgb(184, 187, 38),
        RainbowBlue = Color.FromRgb(131, 165, 152),
        RainbowIndigo = Color.FromRgb(211, 134, 155),
        RainbowViolet = Color.FromRgb(189, 174, 147),
    };

    /// <summary>Gruvbox Light（亮）— 来源：Gruvbox Light 官方调色板。</summary>
    public static Theme GruvboxLight { get; } = Light with
    {
        Claude = Color.FromRgb(175, 58, 3),
        ClaudeShimmer = Color.FromRgb(205, 98, 35),
        ClaudeBlueForSystemSpinner = Color.FromRgb(7, 102, 120),
        ClaudeBlueShimmerForSystemSpinner = Color.FromRgb(60, 138, 155),
        Permission = Color.FromRgb(143, 63, 113),
        PermissionShimmer = Color.FromRgb(172, 102, 138),
        PlanMode = Color.FromRgb(66, 123, 88),
        AutoAccept = Color.FromRgb(143, 63, 113),
        BashBorder = Color.FromRgb(143, 63, 113),
        Ide = Color.FromRgb(7, 102, 120),
        PromptBorder = Color.FromRgb(146, 131, 116),
        PromptBorderShimmer = Color.FromRgb(102, 92, 84),
        Text = Color.FromRgb(60, 56, 54),
        Inactive = Color.FromRgb(102, 92, 84),
        InactiveShimmer = Color.FromRgb(132, 122, 114),
        Subtle = Color.FromRgb(146, 131, 116),
        Suggestion = Color.FromRgb(143, 63, 113),
        Remember = Color.FromRgb(143, 63, 113),
        Background = Color.FromRgb(7, 102, 120),
        Success = Color.FromRgb(66, 123, 88),
        Error = Color.FromRgb(157, 0, 6),
        Warning = Color.FromRgb(181, 118, 20),
        Merged = Color.FromRgb(143, 63, 113),
        WarningShimmer = Color.FromRgb(200, 148, 70),
        DiffAdded = Color.FromRgb(235, 219, 178),
        DiffRemoved = Color.FromRgb(213, 196, 161),
        DiffAddedDimmed = Color.FromRgb(244, 234, 210),
        DiffRemovedDimmed = Color.FromRgb(232, 223, 202),
        DiffAddedWord = Color.FromRgb(66, 123, 88),
        DiffRemovedWord = Color.FromRgb(157, 0, 6),
        RedForSubagentsOnly = Color.FromRgb(157, 0, 6),
        BlueForSubagentsOnly = Color.FromRgb(7, 102, 120),
        GreenForSubagentsOnly = Color.FromRgb(66, 123, 88),
        YellowForSubagentsOnly = Color.FromRgb(181, 118, 20),
        PurpleForSubagentsOnly = Color.FromRgb(143, 63, 113),
        OrangeForSubagentsOnly = Color.FromRgb(175, 58, 3),
        PinkForSubagentsOnly = Color.FromRgb(143, 63, 113),
        CyanForSubagentsOnly = Color.FromRgb(66, 123, 88),
        UserMessageBackground = Color.FromRgb(235, 219, 178),
        UserMessageBackgroundHover = Color.FromRgb(251, 241, 199),
        MessageActionsBackground = Color.FromRgb(213, 196, 161),
        SelectionBg = Color.FromRgb(205, 185, 160),
        BashMessageBackgroundColor = Color.FromRgb(247, 238, 220),
        MemoryBackgroundColor = Color.FromRgb(239, 233, 216),
        ExpandedBlockBackground = Color.FromRgb(240, 233, 214),
        PromptContextBackground = Color.FromRgb(242, 231, 224),
        CanvasBackground = Color.FromRgb(251, 241, 199),
        ProfessionalBlue = Color.FromRgb(7, 102, 120),
        RateLimitFill = Color.FromRgb(143, 63, 113),
        RateLimitEmpty = Color.FromRgb(213, 196, 161),
        FastMode = Color.FromRgb(175, 58, 3),
        FastModeShimmer = Color.FromRgb(205, 98, 35),
        BriefLabelYou = Color.FromRgb(7, 102, 120),
        BriefLabelClaude = Color.FromRgb(175, 58, 3),
        LogoGradient = [Color.FromRgb(7, 102, 120), Color.FromRgb(143, 63, 113), Color.FromRgb(66, 123, 88)],
        RainbowRed = Color.FromRgb(157, 0, 6),
        RainbowOrange = Color.FromRgb(175, 58, 3),
        RainbowYellow = Color.FromRgb(181, 118, 20),
        RainbowGreen = Color.FromRgb(66, 123, 88),
        RainbowBlue = Color.FromRgb(7, 102, 120),
        RainbowIndigo = Color.FromRgb(143, 63, 113),
        RainbowViolet = Color.FromRgb(102, 92, 84),
    };
}
