namespace Core.Query.DToT;

/// <summary>一次图运行的结果。</summary>
/// <param name="Terminal">终态。</param>
/// <param name="SuspendNodeId">Suspended 时停留的节点。</param>
/// <param name="OutputText">短路口显或 S3 追问文本。</param>
/// <param name="Snapshot">本次运行结束时的状态快照。</param>
internal sealed record DToTRunResult(
    DToTTerminal Terminal,
    string? SuspendNodeId,
    string? OutputText,
    DToTStateSnapshot Snapshot);
