namespace NativeTui.Core.Repl;

/// <summary>
/// 超宽终端主对话列布局（TASK419，对齐 Codex tui.max_conversation_width）— 纯函数：
/// 给定终端列数、限宽参数、是否存在可见工作区分栏，返回主列矩形（左偏移 <see cref="XOffset"/>、
/// 列宽 <see cref="Width"/>）与是否触发居中限宽 <see cref="Centered"/>。
/// 不触发限宽时 <see cref="XOffset"/>=0、<see cref="Width"/>=columns，与旧全宽布局逐字节等价。
/// TASK422：新增左右留白栅格（gutterX）— 主列内容左右各内缩留白列数（与页脚/输入框/消息共用同一矩形）；
/// gutterX=0 时与旧公式逐字节等价。窄屏退化由调用方传入 <see cref="TuiSpacing.EffectivePageGutterX"/> 决定。
/// </summary>
public readonly record struct ConversationColumnLayout
{
    /// <summary>主对话列最大显示列数（参数 Layout.MaxConversationWidth；0 = 关闭保持全宽；yml 默认 120）。</summary>
    public static readonly int MaxConversationWidth = TuiParams.GetInt("Layout.MaxConversationWidth");

    /// <summary>主列左偏移（cell 列；0 = 贴屏左缘，旧全宽语义）。</summary>
    public int XOffset { get; }

    /// <summary>主列可用列宽（触发限宽时 = 限宽值扣留白；否则 = 终端列数扣留白）。</summary>
    public int Width { get; }

    /// <summary>是否触发居中限宽（false = 主列贴左全宽，旧布局零变化）。</summary>
    public bool Centered { get; }

    private ConversationColumnLayout(int xOffset, int width, bool centered)
    {
        XOffset = xOffset;
        Width = width;
        Centered = centered;
    }

    /// <summary>解析主列矩形（显式传入限宽值 — 便于无终端单测覆盖 0 关闭 / 边界列数等分支；gutterX=0 旧口径）。</summary>
    /// <param name="columns">终端（或主列子屏）列数。</param>
    /// <param name="maxWidth">限宽参数（&lt;= 0 = 关闭保持全宽）。</param>
    /// <param name="hasWorkspacePane">是否存在可见工作区分栏 — 分栏时主列已被工作区面板压缩，不再二次居中。</param>
    public static ConversationColumnLayout Resolve(int columns, int maxWidth, bool hasWorkspacePane) =>
        Resolve(columns, maxWidth, hasWorkspacePane, gutterX: 0);

    /// <summary>解析主列矩形（TASK422 — 含左右留白栅格）：内容宽 = 限宽/全宽扣 2*gutterX，
    /// 居中偏移按内容宽在终端内居中（余量归右）；gutterX 钳制到不使内容宽小于 1 列。</summary>
    /// <param name="columns">终端（或主列子屏）列数。</param>
    /// <param name="maxWidth">限宽参数（&lt;= 0 = 关闭保持全宽）。</param>
    /// <param name="hasWorkspacePane">是否存在可见工作区分栏 — 分栏时主列已被工作区面板压缩，不再二次居中。</param>
    /// <param name="gutterX">左右留白列数（0 = 旧全出血口径）。</param>
    public static ConversationColumnLayout Resolve(int columns, int maxWidth, bool hasWorkspacePane, int gutterX)
    {
        var safeColumns = Math.Max(0, columns);
        if (safeColumns == 0)
        {
            return new ConversationColumnLayout(0, 0, false);
        }

        var gutter = Math.Clamp(gutterX, 0, Math.Max(0, (safeColumns - 1) / 2));
        if (maxWidth <= 0 || hasWorkspacePane || safeColumns <= maxWidth)
        {
            var fullWidth = Math.Max(1, safeColumns - 2 * gutter);
            return new ConversationColumnLayout(gutter, fullWidth, false);
        }

        var innerWidth = Math.Max(1, maxWidth - 2 * gutter);
        var offset = Math.Max(gutter, (safeColumns - innerWidth) / 2);
        return new ConversationColumnLayout(offset, innerWidth, true);
    }

    /// <summary>解析主列矩形（取已预留参数 <see cref="MaxConversationWidth"/>、当前视图分栏状态与
    /// TASK422 留白栅格 <see cref="TuiSpacing.EffectivePageGutterX"/>）。</summary>
    public static ConversationColumnLayout Resolve(int columns, bool hasWorkspacePane) =>
        Resolve(columns, MaxConversationWidth, hasWorkspacePane, TuiSpacing.EffectivePageGutterX(columns));
}
