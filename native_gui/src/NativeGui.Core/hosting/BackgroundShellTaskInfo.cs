namespace JoinCode.Gui.Hosting;

/// <summary>
/// Shell 后台进程任务快照 — 运行面板上「模型跑出去的命令还在机器上」的那一类（ADR 0172/0177）。
/// <para>
/// 与 <see cref="BackgroundToolTaskInfo"/> 分开：托管工具任务是引擎自己调度的工作单元，
/// shell 任务是一个真实子进程（可被系统回收、可被用户直接掐死），两者的生命周期来源不同。
/// </para>
/// <para>
/// 条目只存在于运行期：进程结束即从 <c>SessionToolMap</c> 注销，因此没有终态行可展示，
/// <see cref="State"/> 当前恒为 running —— 保留字段是为了与面板状态词表对齐。
/// </para>
/// </summary>
/// <param name="TaskId">面板与停止按钮的句柄（实例键；同命令并发时唯一）</param>
/// <param name="Command">命令描述（<c>bash:...</c>）</param>
/// <param name="ProcessId">子进程 PID</param>
/// <param name="State">状态词（running/completed/failed/killed，见 ToolTaskStatusWords）</param>
/// <param name="StartedAt">启动墙钟时刻（本地时区）</param>
/// <param name="ActiveElapsed">活跃运行时长（不含睡眠）</param>
/// <param name="Suspended">其中系统睡眠/挂起时长（仅展示，不计入活跃）</param>
public sealed record BackgroundShellTaskInfo(
    string TaskId,
    string Command,
    int ProcessId,
    string State,
    DateTime StartedAt,
    TimeSpan ActiveElapsed,
    TimeSpan Suspended) {
    /// <summary>所属会话 — null 表示未归因（历史调用点或无会话作用域启动）</summary>
    public string? SessionId { get; init; }
}
