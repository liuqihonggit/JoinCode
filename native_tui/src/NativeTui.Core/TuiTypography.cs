namespace NativeTui.Core;

/// <summary>
/// TUI 排版层级门面（TASK426 — 终端固定 cell 网格下的 Typographic Hierarchy）：
/// 终端不支持逐段改真实字号，因此用 SGR 粗体/暗淡/斜体/语义色/下划线 + 结构缩进与既有留白栅格
/// 建立「标题 &gt; 强调 &gt; 正文 &gt; 辅助 &gt; 提示」的轻重层次，所有规则可经 <c>Typography.*</c>
/// TuiParam 单独回退（master <c>Typography.Hierarchy=0</c> 时所有 helper 原样返回输入样式）。
/// <para>
/// 约束：只改 TextStyle 修饰/颜色与既有字符，不插入破坏可复制性的不可见字符、不用全角/组合字符伪造字号，
/// 不改动 CJK 宽度与折行几何；布局/高度仍由各渲染器的真实显示宽度计算。
/// </para>
/// </summary>
public static class TuiTypography
{
    /// <summary>排版层级总开关（Typography.Hierarchy，默认 1；0 = 所有 helper 原样返回旧样式）。</summary>
    public static bool HierarchyEnabled => TuiParams.GetInt("Typography.Hierarchy") == 1;

    /// <summary>展示标题强调（Typography.DisplayTitles，默认 1）：Banner 品牌名 / H1 使用品牌主色 + 粗体。</summary>
    public static bool DisplayTitlesEnabled => HierarchyEnabled && TuiParams.GetInt("Typography.DisplayTitles") == 1;

    /// <summary>Markdown 标题分级（Typography.HeadingScale，默认 1）：H1/H2/H3/H4+ 各自区分强弱与色相。</summary>
    public static bool HeadingScaleEnabled => HierarchyEnabled && TuiParams.GetInt("Typography.HeadingScale") == 1;

    /// <summary>粗体强调（Typography.BoldEmphasis，默认 1）：栏目名/工具名/表头/选中项/用户指针加粗。</summary>
    public static bool BoldEmphasisEnabled => HierarchyEnabled && TuiParams.GetInt("Typography.BoldEmphasis") == 1;

    /// <summary>次要信息压暗（Typography.DimSecondary，默认 1）：副标题/元数据/页脚提示/说明文字用 dim。</summary>
    public static bool DimSecondaryEnabled => HierarchyEnabled && TuiParams.GetInt("Typography.DimSecondary") == 1;

    /// <summary>斜体辅助（Typography.ItalicAccent，默认 1）：思考态/引用/占位提示/注释使用 italic（可与 dim 叠加）。</summary>
    public static bool ItalicAccentEnabled => HierarchyEnabled && TuiParams.GetInt("Typography.ItalicAccent") == 1;

    /// <summary>强调样式 — 在现有样式上叠 Bold（受 Typography.BoldEmphasis 控制）。</summary>
    public static TextStyle Strong(TextStyle style) =>
        BoldEmphasisEnabled ? style with { Bold = true } : style;

    /// <summary>次要样式 — 在现有样式上叠 Dim（受 Typography.DimSecondary 控制）。</summary>
    public static TextStyle Secondary(TextStyle style) =>
        DimSecondaryEnabled ? style with { Dim = true } : style;

    /// <summary>斜体样式 — 在现有样式上叠 Italic（受 Typography.ItalicAccent 控制）。</summary>
    public static TextStyle Italic(TextStyle style) =>
        ItalicAccentEnabled ? style with { Italic = true } : style;

    /// <summary>提示/辅助样式 — Dim + Italic（两开关各自独立受控）。</summary>
    public static TextStyle Hint(TextStyle style)
    {
        var result = Secondary(style);
        return ItalicAccentEnabled ? result with { Italic = true } : result;
    }

    /// <summary>展示标题样式 — 品牌主色 + Bold（受 Typography.DisplayTitles 控制；关闭时原样返回）。</summary>
    public static TextStyle Display(TextStyle style, Theme theme) =>
        DisplayTitlesEnabled ? style with { Bold = true, Foreground = theme.Claude } : style;

    /// <summary>展示标题颜色 — 开启时取品牌主色 Claude，关闭时保留原样式前景。</summary>
    public static Color DisplayAccent(Theme theme, Color fallback) =>
        DisplayTitlesEnabled ? theme.Claude : fallback;

    /// <summary>
    /// Markdown 标题样式映射（受 Typography.Hierarchy + Typography.HeadingScale 控制）：
    /// H1 = 品牌色 + Bold + Underline（最大强调）；H2 = Suggestion 色 + Bold；H3 = Bold；H4+ = Bold + Dim（层级衰减）。
    /// 关闭 HeadingScale 时原样返回（旧规则由 MarkdownLayout 既有 h1/h2+ flags 决定）。
    /// </summary>
    public static TextStyle Heading(TextStyle style, int level, Theme theme)
    {
        if (!HeadingScaleEnabled)
        {
            return style;
        }

        return level switch
        {
            <= 1 => style with { Bold = true, Underline = true, Foreground = DisplayTitlesEnabled ? theme.Claude : style.Foreground },
            2 => style with { Bold = true, Foreground = theme.Suggestion },
            3 => style with { Bold = true },
            _ => style with { Dim = true },
        };
    }

    /// <summary>
    /// Markdown 布局期标题 flags（受 HeadingScale 控制）：在既有 h1/h2+ flags 上追加等级语义位
    /// （Heading1..Heading4），供渲染期 <see cref="Heading"/> 区分级别；关闭时只返回旧 flags。
    /// 注意：一/二/三/四级语义位只描述级别，不改变既有 Bold/Italic/Underline 兼容位。
    /// </summary>
    public static MarkdownStyle HeadingFlags(MarkdownStyle baseFlags, int level)
    {
        if (!HeadingScaleEnabled)
        {
            return baseFlags;
        }

        return baseFlags | (level switch
        {
            <= 1 => MarkdownStyle.Heading1,
            2 => MarkdownStyle.Heading2,
            3 => MarkdownStyle.Heading3,
            _ => MarkdownStyle.Heading4,
        });
    }

    /// <summary>从 MarkdownStyle 语义位解析标题级别（0 = 非标题；1..4，4 代表 H4+）。</summary>
    public static int HeadingLevelOf(MarkdownStyle style)
    {
        if (style.HasFlag(MarkdownStyle.Heading1))
        {
            return 1;
        }

        if (style.HasFlag(MarkdownStyle.Heading2))
        {
            return 2;
        }

        if (style.HasFlag(MarkdownStyle.Heading3))
        {
            return 3;
        }

        return style.HasFlag(MarkdownStyle.Heading4) ? 4 : 0;
    }
}
