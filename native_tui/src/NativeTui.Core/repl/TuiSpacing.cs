namespace NativeTui.Core.Repl;

/// <summary>
/// TUI 间距 token 门面（TASK422 — 留白/呼吸感专项）：把散落在各渲染器里的贴边硬编码收敛为统一栅格。
/// 全部 token 走 <c>native_tui/resources/tui_params.yml</c> 的 <c>Spacing.*</c> 参数，读取属性（非缓存字段），
/// 运行期环境变量覆盖即时生效；值为 0 时各消费点回退旧的全出血布局。越界值一律钳制到安全区间。
/// <para>
/// 栅格约定：主对话列左右各留 <see cref="PageGutterX"/> 列（<see cref="EffectivePageGutterX"/> 窄屏自动退化）；
/// 输入框/补全列表/对话框/页脚等所有 chrome 与消息区共用同一主列矩形，左缘对齐在同一竖线。
/// </para>
/// </summary>
public static class TuiSpacing
{
    /// <summary>主对话列左右留白列数（Spacing.PageGutterX，默认 2；0 = 旧全出血布局）。</summary>
    public static int PageGutterX => Zoomed(TuiParams.GetInt("Spacing.PageGutterX"), 0, 8);

    /// <summary>消息项之间的额外空行数（Spacing.BlockGap，默认 1；0 = 旧紧贴节奏）。</summary>
    public static int BlockGap => Zoomed(TuiParams.GetInt("Spacing.BlockGap"), 0, 4);

    /// <summary>启动 banner 底部留白行数（Spacing.BannerBottomGap，默认 1；0 = 旧高度）。</summary>
    public static int BannerBottomGap => Zoomed(TuiParams.GetInt("Spacing.BannerBottomGap"), 0, 4);

    /// <summary>输入框内部左右 padding 列数（Spacing.InputPaddingX，默认 1；圆角档另加边框侧列 1）。</summary>
    public static int InputPaddingX => Zoomed(TuiParams.GetInt("Spacing.InputPaddingX"), 0, 6);

    /// <summary>输入框上下各新增的留白行数（Spacing.InputGapY，默认 1；0 = 旧紧贴布局）。</summary>
    public static int InputGapY => Zoomed(TuiParams.GetInt("Spacing.InputGapY"), 0, 4);

    /// <summary>补全列表内部左右 padding 列数（Spacing.SuggestionPaddingX，默认 1）。</summary>
    public static int SuggestionPaddingX => Zoomed(TuiParams.GetInt("Spacing.SuggestionPaddingX"), 0, 6);

    /// <summary>补全列表上下 padding 行数（Spacing.SuggestionPaddingY，默认 1）。</summary>
    public static int SuggestionPaddingY => Zoomed(TuiParams.GetInt("Spacing.SuggestionPaddingY"), 0, 4);

    /// <summary>选择器/对话框内部左右 padding 列数（Spacing.DialogPaddingX，默认 1）。</summary>
    public static int DialogPaddingX => Zoomed(TuiParams.GetInt("Spacing.DialogPaddingX"), 0, 6);

    /// <summary>Markdown 顶层块间空行数（Spacing.MarkdownBlockGap，默认 1 = 既有空 1 行）。</summary>
    public static int MarkdownBlockGap => Zoomed(TuiParams.GetInt("Spacing.MarkdownBlockGap"), 0, 4);

    /// <summary>按终端列数解析生效的主列左右留白（窄屏退化：&lt;24 列归零；&lt;60 列最多 1 列）。</summary>
    /// <param name="columns">终端（或主列子屏）列数。</param>
    /// <returns>实际生效的左右留白列数。</returns>
    public static int EffectivePageGutterX(int columns)
    {
        var gutter = PageGutterX;
        if (columns < 24)
        {
            return 0;
        }

        return columns < 60 ? Math.Min(gutter, 1) : gutter;
    }

    /// <summary>页脚/操作条相对主列左缘的额外内缩（主列已含 gutter 时补足到屏幕左缘 2 列，保持既有视觉锚点）。</summary>
    public static int FooterInsetFromColumn => Math.Max(0, 2 - PageGutterX);

    /// <summary>叠加 Ctrl+滚轮界面密度档位偏移（TASK426 — TuiZoom.DensityOffset；标准档 0 时逐字节等价）。</summary>
    private static int Zoomed(int value, int min, int max) => Clamp(value + TuiZoom.DensityOffset, min, max);

    private static int Clamp(int value, int min, int max) => Math.Clamp(value, min, max);
}
