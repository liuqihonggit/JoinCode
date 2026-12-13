namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 跨层功能开关标识 — 每项的默认值与正/反环境变量集中由 <see cref="JccFeatureFlags"/> 维护。
/// <para>
/// 只登记「跨层」开关；TUI 显示层局部开关（鼠标追踪 / hover / 点击展开）属渲染宿主配置，
/// 由 NativeTui.Core 的 <c>TuiDisplayFlags</c> 自持，不进本枚举。
/// </para>
/// </summary>
public enum JccFeatureFlag {
    /// <summary>D-ToT 确定性前置检查（<c>JCC_DTOT</c>，未设置=启用）。</summary>
    DToT,

    /// <summary>调试日志（<c>JCC_DEBUGLOG</c>，未设置=关闭）。</summary>
    DebugLog,

    /// <summary>后台等待目标身份与摘要分组（<c>JCC_BG_WAIT_TARGET</c>，未设置=启用）。</summary>
    BackgroundWaitTarget,

    /// <summary>后台通知断言/事实压实（<c>JCC_NOTIFY_COMPACT</c>，未设置=启用）。</summary>
    NotifyCompaction,

    /// <summary>编译单一入口：识别下沉 + 后台编译入队 + 同目标合并（<c>JCC_BUILD_SINGLE_ENTRY</c>，未设置=启用）。</summary>
    BuildSingleEntry,

    /// <summary>轮盘辩论发言模式总开关（<c>JCC_TEAM_ROUND_ROBIN</c>，未设置=关闭）。</summary>
    TeamRoundRobin,

    /// <summary>仓库大小写体检（<c>JCC_REPO_CASE_AUDIT</c>，未设置=启用；只读检测，显式 false 才关闭）。</summary>
    RepoCaseAudit,

    /// <summary>删除二阶段确认（<c>JCC_DELETION_CONFIRM</c>，未设置=启用；显式 false 才关闭，fail-safe）。</summary>
    DeletionConfirm,
}

/// <summary>
/// JCC 功能开关门面 — 统一消费布尔型环境变量，禁止散落 ad-hoc <c>GetEnvironmentVariable</c> 判定。
/// <para>
/// 真值集合：<c>1/true/yes/on</c>；假值集合：<c>0/false/no/off</c>。
/// 未设置时取开关默认值；无法识别的值按默认值处理（fail-open，避免因拼错开关名而禁用功能）。
/// </para>
/// </summary>
public static class JccFeatureFlags {
    /// <summary>D-ToT 前置检查启用。</summary>
    public static bool DToTEnabled => IsEnabled(JccFeatureFlag.DToT);

    /// <summary>调试日志启用。</summary>
    public static bool DebugLogEnabled => IsEnabled(JccFeatureFlag.DebugLog);

    /// <summary>后台等待目标身份与摘要分组启用（DSG058）。</summary>
    public static bool BackgroundWaitTargetEnabled => IsEnabled(JccFeatureFlag.BackgroundWaitTarget);

    /// <summary>后台通知断言/事实压实启用（DSG058）。</summary>
    public static bool NotifyCompactionEnabled => IsEnabled(JccFeatureFlag.NotifyCompaction);

    /// <summary>编译单一入口启用（DSG059）。</summary>
    public static bool BuildSingleEntryEnabled => IsEnabled(JccFeatureFlag.BuildSingleEntry);

    /// <summary>轮盘辩论发言模式总开关启用（DSG060；默认关闭）。</summary>
    public static bool TeamRoundRobinEnabled => IsEnabled(JccFeatureFlag.TeamRoundRobin);

    /// <summary>仓库大小写体检启用（默认启用，显式假值才关闭）。</summary>
    public static bool RepoCaseAuditEnabled => IsEnabled(JccFeatureFlag.RepoCaseAudit);

    /// <summary>删除二阶段确认启用（默认启用，显式假值才关闭；fail-safe）。</summary>
    public static bool DeletionConfirmEnabled => IsEnabled(JccFeatureFlag.DeletionConfirm);

    /// <summary>轮盘水位线默认阈值（与 RoundRobinScheduler.DefaultWaterlineThreshold 保持一致）。</summary>
    private const int DefaultTeamWaterline = 3;

    /// <summary>轮盘水位线阈值（<c>JCC_TEAM_WATERLINE</c>，默认 3）。</summary>
    public static int TeamWaterline {
        get {
            var raw = Environment.GetEnvironmentVariable(JccEnvVar.TeamWaterline.ToValue());
            return int.TryParse(raw, out var value) && value > 0 ? value : DefaultTeamWaterline;
        }
    }

    /// <summary>判定指定开关是否启用。</summary>
    /// <param name="flag">开关标识。</param>
    /// <returns>启用时返回 <see langword="true"/>。</returns>
    public static bool IsEnabled(JccFeatureFlag flag) => flag switch {
        // D-ToT：默认启用，显式假值才关闭（fail-open）
        JccFeatureFlag.DToT => !IsExplicitlyDisabled(Environment.GetEnvironmentVariable(JccEnvVar.DToTEnabled.ToValue())),
        // 调试日志：默认关闭，显式真值才开启
        JccFeatureFlag.DebugLog => IsExplicitlyEnabled(Environment.GetEnvironmentVariable(JccEnvVar.DebugLog.ToValue())),
        // 后台投影（DSG058）：默认启用，显式假值才关闭（灰度期由环境变量回滚）
        JccFeatureFlag.BackgroundWaitTarget => !IsExplicitlyDisabled(Environment.GetEnvironmentVariable(JccEnvVar.BackgroundWaitTarget.ToValue())),
        JccFeatureFlag.NotifyCompaction => !IsExplicitlyDisabled(Environment.GetEnvironmentVariable(JccEnvVar.NotifyCompaction.ToValue())),
        // 编译单一入口（DSG059）：默认启用，显式假值回到改造前（后台绕过 + 包装命令放行 + 不合并）
        JccFeatureFlag.BuildSingleEntry => !IsExplicitlyDisabled(Environment.GetEnvironmentVariable(JccEnvVar.BuildSingleEntry.ToValue())),
        // 轮盘辩论（DSG060）：默认关闭，显式真值才启用（保守灰度）
        JccFeatureFlag.TeamRoundRobin => IsExplicitlyEnabled(Environment.GetEnvironmentVariable(JccEnvVar.TeamRoundRobin.ToValue())),
        // 仓库大小写体检：默认启用，显式假值才关闭（只读检测，关闭不影响建仓主流程）
        JccFeatureFlag.RepoCaseAudit => !IsExplicitlyDisabled(Environment.GetEnvironmentVariable(JccEnvVar.RepoCaseAuditEnabled.ToValue())),
        // 删除二阶段确认：默认启用，显式假值才关闭（fail-safe：拼错开关名不会关掉防护）
        JccFeatureFlag.DeletionConfirm => !IsExplicitlyDisabled(Environment.GetEnvironmentVariable(JccEnvVar.DeletionConfirmEnabled.ToValue())),
        _ => throw new ArgumentOutOfRangeException(nameof(flag), flag, "未登记的功能开关"),
    };

    /// <summary>真值判定（1/true/yes/on）。</summary>
    private static bool IsExplicitlyEnabled(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && raw.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";

    /// <summary>假值判定（0/false/no/off）；未设置或无法识别返回 <see langword="false"/>。</summary>
    private static bool IsExplicitlyDisabled(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && raw.Trim().ToLowerInvariant() is "0" or "false" or "no" or "off";
}
