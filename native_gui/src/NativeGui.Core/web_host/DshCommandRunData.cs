namespace JoinCode.Gui.WebHost;

/// <summary>
/// command/run 事件数据 — 宿主开始执行一条斜杠命令（DSH 前端折叠成对话流里的命令节点）。
/// <para>
/// 为什么必须是会话事件而不能只靠 RPC 返回值：前端契约规定被宿主接管的命令「只有成功/失败结果，
/// 由宿主把 lifecycle 写进会话流（command/run、command/done），结果渲染成持久流节点」，
/// 因此仅返回 RPC 结果时对话区什么都不显示（真机现象：/help 回车后界面无反应）。
/// </para>
/// </summary>
internal sealed class DshCommandRunData {
    /// <summary>本次执行的唯一标识（与 command/done 配对；前端按它折叠同一个节点）</summary>
    public string CommandId { get; set; } = "";

    /// <summary>命令名（不含斜杠，如 help）</summary>
    public string Name { get; set; } = "";

    /// <summary>命令行参数原文（无参数为 null）</summary>
    public string? Args { get; set; }
}
