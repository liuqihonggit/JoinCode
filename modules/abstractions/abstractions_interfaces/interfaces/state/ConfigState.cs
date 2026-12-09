namespace JoinCode.Abstractions.State;

/// <summary>
/// 配置状态
/// </summary>
public sealed record ConfigState {
    /// <summary>
    /// 是否启用调试日志
    /// </summary>
    public bool DebugLog { get; init; }

    /// <summary>
    /// 是否启用扩展思考
    /// 对齐 TS 版 AppState.thinkingEnabled
    /// </summary>
    public bool ThinkingEnabled { get; init; }

    /// <summary>
    /// 是否处于简洁模式
    /// </summary>
    public bool IsBriefMode { get; init; }

    /// <summary>
    /// 当前主题
    /// </summary>
    public string Theme { get; init; } = "default";

    /// <summary>
    /// 是否启用自动确认
    /// </summary>
    public bool AutoConfirm { get; init; }

    /// <summary>
    /// 最大令牌预算
    /// </summary>
    public long? MaxTokenBudget { get; init; }

    /// <summary>
    /// 已使用令牌数
    /// </summary>
    public long UsedTokens { get; init; }

    /// <summary>
    /// 配置项字典
    /// </summary>
    public ImmutableHamT<string, string> Settings { get; init; } = ImmutableHamT<string, string>.Empty;
}
