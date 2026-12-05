namespace NativeTui.Core.Repl;

/// <summary>
/// transcript 冻结快照 — 对齐基准 REPL.tsx handleEnterTranscript（4237-4243：进入 transcript
/// 时冻结 messagesLength + streamingToolUsesLength，handleExitTranscript 4246-4248 退出清空恢复
/// live）。本地收敛为冻结消息全文行集合 + 流式长度；数据经注入提供器在进入时一次性拍摄，
/// 由 TranscriptController 防御拷贝隔离 live 原地变更（基准依赖 React 不可变更新的等价物）。
/// TASK175 — 增加行种类并行序列：文本仍是搜索/导出/重折的唯一依据（<see cref="Lines"/> 不拆包），
/// 种类只供渲染分区着色；{@link Kinds} 与 {@link Lines} 等长，缺失（旧构造）按 Plain 降级。
/// </summary>
/// <param name="Lines">冻结的消息全文行（进入时拍摄，transcript 会话内不变）。</param>
/// <param name="StreamingLength">冻结的流式内容长度（0 = 无流式内容）。</param>
/// <param name="Kinds">行种类（与 Lines 等长；null = 全部 Plain，兼容纯文本构造点）。</param>
public sealed record TranscriptSnapshot(
    IReadOnlyList<string> Lines,
    int StreamingLength,
    IReadOnlyList<TranscriptLineKind>? Kinds = null)
{
    /// <summary>内容总行数（滚动 clamp 上界）。</summary>
    public int LineCount => Lines.Count;

    /// <summary>带种类的快照工厂 — 文本与种类一次拆包，保证等长不变量（生产路径唯一入口）。</summary>
    public static TranscriptSnapshot FromLines(IReadOnlyList<TranscriptLine> lines, int streamingLength) =>
        new(
            lines.Select(static line => line.Text).ToArray(),
            streamingLength,
            lines.Select(static line => line.Kind).ToArray());

    /// <summary>指定行的种类（越界或未携带种类 = Plain — 渲染永不因缺种类抛异常）。</summary>
    public TranscriptLineKind KindAt(int index) =>
        Kinds is { } kinds && (uint)index < (uint)kinds.Count ? kinds[index] : TranscriptLineKind.Plain;

    /// <summary>值相等 — 行序列内容逐一相等 + 流式长度 + 种类序列（Lines 集合属性默认引用相等，
    /// 快照值语义需内容比较；两个同内容快照判等）。</summary>
    public bool Equals(TranscriptSnapshot? other) =>
        other is not null
        && StreamingLength == other.StreamingLength
        && Lines.SequenceEqual(other.Lines)
        && KindsEqual(Kinds, other.Kinds);

    /// <summary>种类序列值比较（null 与空等价 — 都是"无种类"语义，避免同一快照因空数组形态判不等）。</summary>
    private static bool KindsEqual(IReadOnlyList<TranscriptLineKind>? left, IReadOnlyList<TranscriptLineKind>? right)
    {
        if (left is null || right is null)
        {
            return (left?.Count ?? 0) == (right?.Count ?? 0);
        }

        return left.SequenceEqual(right);
    }

    /// <summary>值哈希（与 Equals 配套 — 长度 + 流式长度组合）。</summary>
    public override int GetHashCode() => HashCode.Combine(Lines.Count, StreamingLength);
}
