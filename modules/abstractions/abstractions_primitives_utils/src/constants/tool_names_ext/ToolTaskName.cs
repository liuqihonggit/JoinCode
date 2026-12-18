namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 后台工具任务句柄面（ADR 0173 P5b）—— 查看/取消/列举被托管到后台的工具调用。
/// <para>与 <c>TaskToolName</c>（待办任务）和 <c>ShellToolName.ShellBackground*</c>（进程）刻意分开：
/// 这里管理的是"一次工具调用"，身份是 <c>tooltask-*</c>，不是 todo，也不是 pid。</para>
/// </summary>
public enum ToolTaskName {
    [EnumValue("tool_task_output")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    Output,

    [EnumValue("tool_task_wait")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    Wait,

    [EnumValue("tool_task_cancel")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    Cancel,

    [EnumValue("tool_task_list")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    List,
}
