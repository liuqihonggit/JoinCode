namespace Core.Prompts.Sections;

/// <summary>
/// 目标驱动 Section — 把「先确认目标再动手」写成硬规则，而不是靠模型自觉。
/// <para>用户诉求常常混着愿望、猜测和指令。不先锁定目标就去执行，做出来的东西再精巧
/// 也可能不是用户要的。本段落要求每轮先反问目标；推断只能当候选，必须逐条确认；
/// 模糊目标要讲清利弊，让用户选一个可判定的解释。</para>
/// </summary>
[PromptSection(Name = "goal_driven")]
public static class GoalDrivenSection {
    /// <summary>获取目标驱动规则文本（正文见 resources/prompts/sections/domain/goal_driven.yml）。</summary>
    public static string? GetContent() => SectionResources.Content("goal_driven");

    /// <summary>创建缓存 Section 实例。</summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("goal_driven", GetContent);
}
