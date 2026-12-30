namespace Core.Context;

/// <summary>
/// 工具规格存储 — 协议 <c>tools</c> 字段恒为 <c>base.yaml</c> 的 9 个静态基础工具（ADR 0267）。
/// <para>运行期没有延迟工具或已发现工具的写入口，保证请求前缀逐轮稳定。</para>
/// <para>由 ChatContextManager Actor Consumer 串行调用，方法无需线程安全。</para>
/// </summary>
internal sealed class ToolSpecStore : IToolSpecStore {
    /// <inheritdoc />
    public IReadOnlyList<ToolSpec> CurrentSpecs => [];
}
