namespace JoinCode.Abstractions.Models.Skill;

public sealed class RetryConfig {
    /// <summary>获取最大重试次数。</summary>
    [JsonPropertyName("max_attempts")]
    public int MaxAttempts { get; init; } = 3;

    /// <summary>获取重试延迟(毫秒)。</summary>
    [JsonPropertyName("delay_ms")]
    public int DelayMs { get; init; } = 1000;

    /// <summary>获取是否启用指数退避。</summary>
    [JsonPropertyName("exponential_backoff")]
    public bool ExponentialBackoff { get; init; } = false;
}
