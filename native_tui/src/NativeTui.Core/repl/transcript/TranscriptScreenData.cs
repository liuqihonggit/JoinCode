namespace NativeTui.Core.Repl;

/// <summary>
/// transcript 全屏渲染数据投影（S6 收敛 — ReplShell 每帧从 TranscriptController 投影）：
/// 冻结行窗口 + 滚动偏移 + 视口行数 + footer 数据（BuildFooter 产物）。
/// 纯数据 record — 渲染由 <see cref="TranscriptRenderer"/> 执行；ReplView.Transcript 挂载
/// 非 null 即切换全屏 transcript 渲染（PromptInput 卸载语义 — 基准 transcript 整屏模态）。
/// </summary>
/// <param name="Lines">冻结快照行（进入时拍摄 — 会话内不变）。</param>
/// <param name="ScrollOffset">滚动行偏移（0-based — 行窗口首行索引）。</param>
/// <param name="ViewportHeight">视口行数（终端行数扣除 footer 行）。</param>
/// <param name="Footer">transcript footer 数据（标题+提示 / 搜索栏+徽章）。</param>
/// <param name="Kinds">行种类（与 Lines 等长；null = 全部 Plain）。</param>
/// <param name="Matches">搜索命中区间（行号指向 Lines 索引；null/空 = 无高亮）。</param>
/// <param name="Selection">选择模式状态（TASK407 — 提供光标与选区叠加；null = 非选择模式/未开启）。</param>
public sealed record TranscriptScreenData(
    IReadOnlyList<string> Lines,
    int ScrollOffset,
    int ViewportHeight,
    TranscriptFooterState Footer,
    IReadOnlyList<TranscriptLineKind>? Kinds = null,
    IReadOnlyList<TranscriptMatch>? Matches = null,
    TranscriptSelection? Selection = null)
{
    /// <summary>内容总行数（窗口裁剪依据）。</summary>
    public int LineCount => Lines.Count;

    /// <summary>指定行的种类（越界或未携带种类 = Plain — 渲染永不因缺种类抛异常）。</summary>
    public TranscriptLineKind KindAt(int index) =>
        Kinds is { } kinds && (uint)index < (uint)kinds.Count ? kinds[index] : TranscriptLineKind.Plain;
}
