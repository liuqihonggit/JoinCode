namespace JoinCode.Abstractions.Configuration.Llm;

/// <summary>
/// CLI 模型参数环境覆盖（--effort / --verbosity / --reasoning-summary）— 受 CliTuningParams 开关族门控。
/// <para>关闭时一律返回 null，不消费环境变量；开启时读取对应 JCC_* 环境变量并解析为强类型值。</para>
/// </summary>
public static class CliModelParamEnv {
    /// <summary>读取 JCC_EFFORT_LEVEL 的推理力度覆盖；总开关关闭或值无效时返回 null。</summary>
    public static EffortLevel? ReadEffortOverride() {
        if (!JccFeatureFlags.CliTuningParamsEnabled) return null;
        return EffortLevelHelper.ParseEffortLevel(Environment.GetEnvironmentVariable(JccEnvVar.EffortLevel.ToValue()));
    }

    /// <summary>读取 JCC_VERBOSITY 的回复详略覆盖；总开关关闭或值无效时返回 null。</summary>
    public static VerbosityLevel? ReadVerbosityOverride() {
        if (!JccFeatureFlags.CliTuningParamsEnabled) return null;
        return VerbosityLevelHelper.Parse(Environment.GetEnvironmentVariable(JccEnvVar.Verbosity.ToValue()));
    }

    /// <summary>读取 JCC_REASONING_SUMMARY 的推理摘要覆盖；总开关或摘要子开关关闭、值无效时返回 null。</summary>
    public static ReasoningSummaryMode? ReadReasoningSummaryOverride() {
        if (!JccFeatureFlags.CliTuningParamsEnabled || !JccFeatureFlags.CliTuningSummaryEnabled) return null;
        return ReasoningSummaryHelper.Parse(Environment.GetEnvironmentVariable(JccEnvVar.ReasoningSummary.ToValue()));
    }
}
