namespace NativeTui.Core.Repl;

/// <summary>
/// 超宽终端主对话列布局（TASK419，对齐 Codex tui.max_conversation_width）— 纯函数：
/// 给定终端列数、限宽参数、是否存在可见工作区分栏，返回主列矩形（左偏移 <see cref="XOffset"/>、
/// 列宽 <see cref="Width"/>）与是否触发居中限宽 <see cref="Centered"/>。
/// 不触发时 <see cref="XOffset"/>=0、<see cref="Width"/>=columns，与旧全宽布局逐字节等价。
/// </summary>
public readonly record struct ConversationColumnLayout
{
    /// <summary>主对话列最大显示列数（参数 Layout.MaxConversationWidth；0 = 关闭保持全宽；yml 默认 120）。</summary>
    public static readonly int MaxConversationWidth = TuiParams.GetInt("Layout.MaxConversationWidth");

    /// <summary>主列左偏移（cell 列；0 = 贴屏左缘，旧全宽语义）。</summary>
    public int XOffset { get; }

    /// <summary>主列可用列宽（触发限宽时 = 限宽值；否则 = 终端列数）。</summary>
    public int Width { get; }

    /// <summary>是否触发居中限宽（false = 主列贴左全宽，旧布局零变化）。</summary>
    public bool Centered { get; }

    private ConversationColumnLayout(int xOffset, int width, bool centered)
    {
        XOffset = xOffset;
        Width = width;
        Centered = centered;
    }

    /// <summary>解析主列矩形（显式传入限宽值 — 便于无终端单测覆盖 0 关闭 / 边界列数等分支）。</summary>
    /// <param name="columns">终端（或主列子屏）列数。</param>
    /// <param name="maxWidth">限宽参数（&lt;= 0 = 关闭保持全宽）。</param>
    /// <param name="hasWorkspacePane">是否存在可见工作区分栏 — 分栏时主列已被工作区面板压缩，不再二次居中。</param>
    public static ConversationColumnLayout Resolve(int columns, int maxWidth, bool hasWorkspacePane)
    {
        var safeColumns = Math.Max(0, columns);
        if (maxWidth <= 0 || hasWorkspacePane || safeColumns <= maxWidth)
        {
            return new ConversationColumnLayout(0, safeColumns, false);
        }

        // 水平居中：左偏移 = floor((columns - maxWidth) / 2)；奇数余量归右侧（左侧少 1 列），
        // 整数除法向下取整天然满足该规则。
        var offset = (safeColumns - maxWidth) / 2;
        return new ConversationColumnLayout(offset, maxWidth, true);
    }

    /// <summary>解析主列矩形（取已预留参数 <see cref="MaxConversationWidth"/> 与当前视图分栏状态）。</summary>
    public static ConversationColumnLayout Resolve(int columns, bool hasWorkspacePane) =>
        Resolve(columns, MaxConversationWidth, hasWorkspacePane);
}
