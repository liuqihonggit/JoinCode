namespace JoinCode.Abstractions.Models.Skill;

/// <summary>
/// 技能执行模式 — 对齐 TS PromptCommand.context
/// </summary>
public enum SkillExecutionMode {
    [EnumValue("inline")] Inline,
    [EnumValue("fork")] Fork
}
