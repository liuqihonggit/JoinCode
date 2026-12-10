namespace JoinCode.Abstractions.Tools;

/// <summary>
/// fork 技能进度消息 — 对齐 TS SkillTool onProgress
/// 记录子智能体执行技能时的工具调用进度
/// TS 仅在消息包含 tool_use/tool_result 时触发 onProgress
/// </summary>
public sealed class SkillProgressMessage {
    /// <summary>
    /// 进度类型
    /// </summary>
    public required SkillProgressType Type { get; init; }

    /// <summary>
    /// 工具名称
    /// </summary>
    public string? ToolName { get; init; }

    /// <summary>
    /// 工具调用序号
    /// </summary>
    public int? ToolCallNumber { get; init; }

    /// <summary>
    /// 工具调用是否成功（仅 ToolCallEnd 时有意义）
    /// </summary>
    public bool ToolSucceeded { get; init; }
}
