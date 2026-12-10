namespace JoinCode.Abstractions.Models.Skill;

public enum SkillStepType {
    [EnumValue("tool")] Tool,
    [EnumValue("prompt")] Prompt,
    [EnumValue("condition")] Condition,
    [EnumValue("loop")] Loop,
    [EnumValue("parallel")] Parallel,
    [EnumValue("subskill")] SubSkill,
    [EnumValue("wait")] Wait
}
