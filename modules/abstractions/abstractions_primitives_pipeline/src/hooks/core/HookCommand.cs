namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// 钩子命令基类
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$hook_type")]
[JsonDerivedType(typeof(BashCommandHook), HookTypeEnumConstants.Command)]
[JsonDerivedType(typeof(PromptHook), HookTypeEnumConstants.Prompt)]
[JsonDerivedType(typeof(AgentHook), HookTypeEnumConstants.Agent)]
[JsonDerivedType(typeof(HttpHook), HookTypeEnumConstants.Http)]
[JsonDerivedType(typeof(FunctionHook), HookTypeEnumConstants.Function)]
public abstract record HookCommand {
    /// <summary>
    /// 钩子类型
    /// </summary>
    [JsonIgnore]
    public abstract string Type { get; }

    /// <summary>
    /// 条件过滤（权限规则语法，如 "Bash(git *)"）
    /// </summary>
    [JsonPropertyName("if")]
    public string? If { get; init; }

    /// <summary>
    /// 超时时间（秒）
    /// </summary>
    public int? Timeout { get; init; }

    /// <summary>
    /// 状态消息（显示在旋转器中）
    /// </summary>
    public string? StatusMessage { get; init; }

    /// <summary>
    /// 是否只执行一次后移除
    /// </summary>
    public bool? Once { get; init; }

    /// <summary>
    /// 执行失败时的处理方式（"block" = 失败即阻断本次工具执行；未设置时失败放行）
    /// </summary>
    [JsonPropertyName("onFailure")]
    public string? OnFailure { get; init; }

    /// <summary>
    /// 获取显示文本
    /// </summary>
    public virtual string GetDisplayText() {
        return StatusMessage ?? $"[{Type}]";
    }

    /// <summary>
    /// 检查两个钩子是否相等（比较内容和配置，不包括超时）
    /// </summary>
    public virtual bool IsEqualTo(HookCommand other) {
        if (Type != other.Type) return false;
        if ((If ?? "") != (other.If ?? "")) return false;
        return (OnFailure ?? "") == (other.OnFailure ?? "");
    }
}
