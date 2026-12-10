namespace Infrastructure.Utils.Resilience;

/// <summary>
/// 退避策略 — 重试间隔的计算方式
/// </summary>
public enum BackoffStrategy {
    /// <summary>固定间隔 — 每次重试等待 BaseDelay</summary>
    [EnumValue("fixed")]
    Fixed,
    /// <summary>线性退避 — 第 n 次重试等待 BaseDelay * n</summary>
    [EnumValue("linear")]
    Linear,
    /// <summary>指数退避 — 第 n 次重试等待 BaseDelay * 2^(n-1)</summary>
    [EnumValue("exponential")]
    Exponential,
    /// <summary>指数退避加抖动 — 在指数退避基础上叠加随机抖动因子（0.75~1.25），避免惊群</summary>
    [EnumValue("exponential_with_jitter")]
    ExponentialWithJitter
}
