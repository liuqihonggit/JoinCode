namespace JoinCode.Abstractions.Attributes;

/// <summary>
/// 提示词 Section 注入条件标志
/// </summary>
[Flags]
public enum PromptSectionInject {
    None = 0,
    Keyword = 1,
    AgentMode = 2,
    CoordinatorMode = 4
}

/// <summary>
/// 提示词 Section 特性 — 标记在 static class 上，声明 Section 的注入行为。
/// 触发关键词与正则只存在于 <c>resources/prompts/sections/**/*.yml</c> 的 <c>triggers</c> 块，
/// 由源码生成器读取后生成枚举/正则；此处不再重复声明。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class PromptSectionAttribute : Attribute {
    /// <summary>
    /// Section 名称（用于 SystemPromptSection.Create 的 name 参数）；必须与对应 yml 的 name 一致。
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// 注入条件：Keyword=关键词触发, AgentMode=Agent模式自动注入, CoordinatorMode=协调器模式自动注入
    /// 可组合：Keyword | AgentMode
    /// </summary>
    public PromptSectionInject InjectOn { get; init; } = PromptSectionInject.None;

    /// <summary>
    /// 是否为动态 Section（每轮重新计算），默认 false（缓存）
    /// </summary>
    public bool IsDynamic { get; init; }
}