namespace Core.Configuration;

/// <summary>
/// 企业托管策略投影 — 把 managed-settings（policySettings）里的
/// <c>customHeadersHelper</c>（Claude Code 2.1.341）与 <c>lockedEffortLevel</c>（2.1.340）落到运行配置。
/// <para>合并后的 <c>SettingsJson</c> 已丢失来源，因此这里只消费独立的 policy 快照：
/// 普通用户/项目/flag 来源写这两个键不生效，对齐基准「仅在 managed settings 中生效」。</para>
/// <para>门控：总开关 <see cref="JccFeatureFlags.ManagedPolicySettingsEnabled"/> 关闭时完全保持旧行为；
/// 子开关 <see cref="JccFeatureFlags.ManagedCustomHeadersEnabled"/> /
/// <see cref="JccFeatureFlags.ManagedLockedEffortEnabled"/> 分别灰度请求头注入与推理力度锁定。</para>
/// </summary>
public static class ManagedPolicyResolver {
    /// <summary>把企业管理策略投影到工作流配置 — 无策略或开关关闭时保持原配置字段为空。</summary>
    /// <param name="config">已合并用户/项目/本地/flag 的配置。</param>
    /// <param name="policySettings">managed-settings 的独立快照（null = 无策略文件）。</param>
    /// <returns>投影后的配置。</returns>
    public static WorkflowConfig Apply(WorkflowConfig config, SettingsJson? policySettings) {
        ArgumentNullException.ThrowIfNull(config);

        var master = JccFeatureFlags.ManagedPolicySettingsEnabled;
        var headersEnabled = master && JccFeatureFlags.ManagedCustomHeadersEnabled;
        var lockedEffortEnabled = master && JccFeatureFlags.ManagedLockedEffortEnabled;
        var helper = ResolveManagedCustomHeadersHelper(policySettings);
        var lockedEffort = lockedEffortEnabled
            ? NormalizeEffort(policySettings?.Current?.LockedEffortLevel)
            : null;

        Diag.WriteLine($"[MANAGED-POLICY] enabled={master} headersEnabled={headersEnabled} lockedEffortEnabled={lockedEffortEnabled} headersHelper={helper is not null} lockedEffort={lockedEffort ?? "none"}");

        if (helper is null && lockedEffort is null) {
            return config;
        }

        return config with {
            Provider = helper is null ? config.Provider : config.Provider with { CustomHeadersHelper = helper },
            LockedEffortLevel = lockedEffort,
        };
    }

    /// <summary>解析受门控的托管动态请求头命令（null = 总开关/子开关关闭或未配置）。</summary>
    /// <param name="policySettings">managed-settings 的独立快照（null = 无策略文件）。</param>
    /// <returns>已启用的 helper 命令；否则 null。</returns>
    public static string? ResolveManagedCustomHeadersHelper(SettingsJson? policySettings) {
        if (!JccFeatureFlags.ManagedPolicySettingsEnabled || !JccFeatureFlags.ManagedCustomHeadersEnabled) {
            return null;
        }

        return Normalize(policySettings?.Current?.CustomHeadersHelper);
    }

    private static string? Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeEffort(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return null;
        }

        var parsed = JoinCode.Abstractions.LLM.EffortLevelHelper.ParseEffortLevel(value.Trim());
        return parsed?.ToValue();
    }
}
