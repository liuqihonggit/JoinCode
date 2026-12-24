namespace NativeTui.Core.Repl;

/// <summary>后台查询缓冲槽 — 按 queryId 归集未渲染事件与完成态（从 ReplShell 提取的独立顶层类）。</summary>
internal sealed class BackgroundQuery(QueryId queryId)
{
    /// <summary>查询身份。</summary>
    public QueryId QueryId { get; } = queryId;

    /// <summary>待补投事件（转后台之后到达、尚未渲染）。</summary>
    public List<BridgeEvent> Pending { get; } = [];

    /// <summary>是否已到终态（turn_completed/turn_interrupted 已入缓冲）。</summary>
    public bool Completed { get; set; }
}
