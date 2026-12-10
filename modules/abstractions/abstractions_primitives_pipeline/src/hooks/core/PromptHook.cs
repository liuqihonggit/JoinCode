namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// LLM 提示钩子
/// </summary>
public sealed record PromptHook : HookCommand {
    public override string Type => HookTypeEnumConstants.Prompt;

    /// <summary>
    /// 提示内容（使用 $ARGUMENTS 占位符）
    /// </summary>
    public required string Prompt { get; init; }

    /// <summary>
    /// 使用的模型（如 "test-model"）
    /// </summary>
    public string? Model { get; init; }

    public override string GetDisplayText() {
        return StatusMessage ?? Prompt[..Math.Min(Prompt.Length, 50)];
    }

    public override bool IsEqualTo(HookCommand other) {
        if (other is not PromptHook prompt) return false;
        if (!base.IsEqualTo(other)) return false;

        return Prompt == prompt.Prompt;
    }
}
