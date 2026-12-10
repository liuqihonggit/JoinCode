namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// 回调钩子（内部使用）
/// </summary>
public sealed record CallbackHook : HookCommand {
    public override string Type => HookTypeEnumConstants.Callback;

    private Func<HookInput, CancellationToken, Task<HookResult>>? _callback;

    /// <summary>
    /// 回调函数
    /// </summary>
    [JsonIgnore]
    public Func<HookInput, CancellationToken, Task<HookResult>> Callback {
        get => _callback ?? throw new InvalidOperationException("[CallbackHook] Callback 必须由构造方赋值");
        init => _callback = value;
    }

    /// <summary>
    /// 是否为内部钩子（排除在指标外）
    /// </summary>
    public bool Internal { get; init; }

    public override string GetDisplayText() {
        return StatusMessage ?? "[Callback]";
    }

    public override bool IsEqualTo(HookCommand other) {
        // 回调钩子无法比较
        return false;
    }
}
