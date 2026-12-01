namespace Core.Prompts.Sections;

/// <summary>
/// 用户委托模式 — 当用户表示离开/委托时注入，授权 Agent 自主决策不再追问
/// 关键词触发：睡觉/离开/你看着办/不要问了/你直接做完/你全权负责
/// </summary>
[PromptSection(Name = "user_delegation", Keywords = new[] { "睡觉", "离开", "走了", "看着办", "不要问", "别问", "直接做", "全权", "不用等", "自己处理", "回来再", "先忙", "忙去了", "sleep", "away", "you decide", "交给你", "你决定" }, InjectOn = PromptSectionInject.Keyword)]
public static class UserDelegationSection {
    /// <summary>
    /// 用户委托自主决策规则提示词
    /// </summary>
    public static string GetContent() => SectionResources.Content("user_delegation");

    /// <summary>
    /// 创建用户委托提示词部分
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("user_delegation", GetContent);
}