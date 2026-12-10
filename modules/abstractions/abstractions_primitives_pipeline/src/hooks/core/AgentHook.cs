namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// 代理验证钩子
/// </summary>
public sealed record AgentHook : HookCommand {
    public override string Type => HookTypeEnumConstants.Agent;

    /// <summary>
    /// 验证提示（使用 $ARGUMENTS 占位符）
    /// </summary>
    public required string Prompt { get; init; }

    /// <summary>
    /// 使用的模型（默认使用小型快速模型）
    /// </summary>
    public string? Model { get; init; }

    public override string GetDisplayText() {
        return StatusMessage ?? $"[Agent] {Prompt[..Math.Min(Prompt.Length, 40)]}";
    }

    public override bool IsEqualTo(HookCommand other) {
        if (other is not AgentHook agent) return false;
        if (!base.IsEqualTo(other)) return false;

        return Prompt == agent.Prompt;
    }
}
