namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// 函数回调钩子（仅会话级，不可持久化）
/// </summary>
public sealed record FunctionHook : HookCommand {
    public override string Type => HookTypeEnumConstants.Function;

    /// <summary>
    /// 唯一ID（用于移除）
    /// </summary>
    public required string Id { get; init; }

    private Func<HookInput, CancellationToken, Task<HookResult>>? _callback;

    /// <summary>
    /// 回调函数
    /// </summary>
    [JsonIgnore]
    public Func<HookInput, CancellationToken, Task<HookResult>> Callback {
        get => _callback ?? throw new InvalidOperationException("[FunctionHook] Callback 必须由构造方赋值");
        init => _callback = value;
    }

    /// <summary>
    /// 错误消息（回调返回 false 时显示）
    /// </summary>
    public string? ErrorMessage { get; init; }

    public override string GetDisplayText() {
        return StatusMessage ?? $"[Function] {Id}";
    }

    public override bool IsEqualTo(HookCommand other) {
        // 函数钩子无法比较（没有稳定标识符）
        return false;
    }
}
