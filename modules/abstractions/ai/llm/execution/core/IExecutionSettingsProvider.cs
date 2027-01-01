namespace JoinCode.Abstractions.LLM;

public interface IExecutionSettingsProvider {
    /// <summary>获取或设置努力级别。</summary>
    EffortLevel EffortLevel { get; set; }
    /// <summary>
    /// 企业托管策略锁定的推理力度 — 非空时只读（/effort 拒绝修改，setter 忽略写入）；
    /// 默认未锁定返回 null，供不关心托管策略的实现方保持兼容。
    /// </summary>
    EffortLevel? LockedEffortLevel => null;
    /// <summary>获取或设置回复详略程度（--verbosity 经 JCC_VERBOSITY 注入，受 CliTuningParams 开关门控）。</summary>
    VerbosityLevel? Verbosity { get; set; }
    /// <summary>获取或设置推理摘要详略（--reasoning-summary 经 JCC_REASONING_SUMMARY 注入，受 CliTuningParams / CliTuningSummary 门控）。</summary>
    ReasoningSummaryMode? ReasoningSummary { get; set; }
    /// <summary>
    /// 思考模式开关 — 从 settings.json 的 alwaysThinkingEnabled 懈加载,映射到 ChatOptions.ThinkingEnabled
    /// </summary>
    bool ThinkingEnabled { get; set; }
    /// <summary>获取是否启用快速模式。</summary>
    bool FastMode { get; }
    /// <summary>获取快速模型标识。</summary>
    string? FastModelId { get; }
    /// <summary>获取或设置采样温度。</summary>
    float? Temperature { get; set; }
    /// <summary>获取或设置最大 Token 数。</summary>
    int? MaxTokens { get; set; }
}
