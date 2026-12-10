namespace JoinCode.Abstractions.Tools;

/// <summary>
/// fork 技能进度类型 — 对齐 TS SkillTool Progress.type
/// </summary>
public enum SkillProgressType {
    /// <summary>工具调用开始 — 对齐 TS tool_use</summary>
    [EnumValue("tool_call_start")] ToolCallStart,
    /// <summary>工具调用结束 — 对齐 TS tool_result</summary>
    [EnumValue("tool_call_end")] ToolCallEnd,
}
