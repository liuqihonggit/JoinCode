namespace JoinCode.Gui.WebHost;

/// <summary>
/// 一轮改动的持久事件载荷（<c>workspace/changes</c>）：前端只校验 <c>turn ≥ 1</c>，
/// 收到后按事件 seq 调 <c>GET /api/changes.summary</c> 读摘要（TASK066 C7）。
/// </summary>
internal sealed class DshWorkspaceChangesData {
    /// <summary>轮次号</summary>
    public int Turn { get; set; }
}
