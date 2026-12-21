namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 跨层功能开关标识 — 每项的默认值与正/反环境变量集中由 <see cref="JccFeatureFlags"/> 维护。
/// <para>
/// 只登记「跨层」开关；TUI 显示层局部开关（鼠标追踪 / hover / 点击展开）属渲染宿主配置，
/// 由 NativeTui.Core 的 <c>TuiDisplayFlags</c> 自持，不进本枚举。
/// </para>
/// </summary>
public enum JccFeatureFlag {
    /// <summary>ReAct 循环感知状态（<c>JCC_PERCEPTION</c>，未设置=启用）。</summary>
    Perception,

    /// <summary>显式流程感知面：意图/OS/项目/Git/会话环境切换状态机（<c>JCC_SITUATION_PERCEPTION</c>，未设置=启用；ADR 0237）。</summary>
    SituationPerception,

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

    /// <summary>删除路径黑名单（<c>JCC_DELETION_PROTECT_SYSTEM_PATHS</c>，未设置=启用；系统盘/Windows/Program Files/用户敏感目录/.git/数据库文件）。</summary>
    DeletionProtectSystemPaths,

    /// <summary>删除优先移入隔离区（<c>JCC_DELETION_SOFT_DELETE</c>，未设置=启用；保留期后再物理清除）。</summary>
    DeletionSoftDelete,

    /// <summary>时长参数单位防错门卫（<c>JCC_DURATION_CONFIRM</c>，未设置=启用；秒/毫秒混淆超阈值时二阶段确认，ADR 0216）。</summary>
    DurationConfirm,

    /// <summary>工具调用生命周期状态机（<c>JCC_TOOL_LIFECYCLE_FSM</c>，未设置=启用；关闭回退旧版分支）。</summary>
    ToolLifecycle,

    /// <summary>所有业务工具后台启动（<c>JCC_ALL_BACKGROUND</c>，未设置=启用；控制面工具仍保持前台）。</summary>
    AllBackground,

    /// <summary>长任务每小时自检泵送（<c>JCC_LONG_TASK_PUMP</c>，未设置=启用）。</summary>
    LongTaskPump,

    /// <summary>后台任务健康看门狗（<c>JCC_TOOL_WATCHDOG</c>，未设置=启用）。</summary>
    ToolWatchdog,

    /// <summary>看门狗只读任务受限自动恢复（<c>JCC_WATCHDOG_AUTO_RECOVERY</c>，未设置=启用；ADR 0225）。</summary>
    ToolWatchdogAutoRecovery,
    /// <summary>启动时后台检查更新（<c>JCC_UPDATE_CHECK</c>，未设置=启用；间隔/自动替换见 settings 的 update 节点）。</summary>
    UpdateCheck,

    /// <summary>GitHub API 动态路由（<c>JCC_GITHUB_API_DYNAMIC_ROUTING</c>，未设置=启用；关闭回退单路由，ADR 0229）。</summary>
    GitHubApiDynamicRouting,

    /// <summary>GitHub API 延迟路由（<c>JCC_GITHUB_API_LATENCY_ROUTING</c>，未设置=启用；按实测延迟排序路由池，ADR 0230）。</summary>
    GitHubApiLatencyRouting,

    /// <summary>工具瞬态失败托管重试（<c>JCC_TOOL_TRANSIENT_RETRY</c>，未设置=启用；DSG066，关闭退回瞬态即终态）。</summary>
    ToolTransientRetry,

    /// <summary>CI 失败日志自动并行落盘（<c>JCC_GH_CI_FAILURE_LOGS</c>，未设置=启用；DSG066 P8）。</summary>
    GhCiFailureLogs,

    /// <summary>工具暴露 override 与首轮 CLI 列表生效（<c>JCC_TOOL_EXPOSURE_OVERRIDE</c>，未设置=启用；DSG068 D7 回退开关）。</summary>
    ToolExposureOverride,

    /// <summary>工具执行结构化 trace（<c>JCC_TOOL_TRACE</c>，未设置=启用；DSG071）。</summary>
    ToolTrace,

    /// <summary>环境事件惰性收件箱（<c>JCC_ENVIRONMENT_INBOX</c>，未设置=启用；DSG071）。</summary>
    EnvironmentInbox,

    /// <summary>Bot 首次提示词追加 personality 偏好段（<c>JCC_BOT_PERSONALITY</c>，未设置=启用；DSG071）。</summary>
    BotPersonality,

}

/// <summary>
/// JCC 功能开关门面 — 统一消费布尔型环境变量，禁止散落 ad-hoc <c>GetEnvironmentVariable</c> 判定。
/// <para>
/// 默认值/环境变量名/说明的唯一来源是 <c>resources/config/feature_flags/</c> 分域目录（ADR 0213）；
/// 本门面只做「枚举 → 目录项」的强类型映射，环境变量仍可覆盖。
/// 真值集合：<c>1/true/yes/on</c>；假值集合：<c>0/false/no/off</c>。
/// 未设置或无法识别时按 YAML 默认值处理（fail-safe：拼错开关名不会关掉防护）。
/// </para>
/// </summary>
public static class JccFeatureFlags {
    /// <summary>ReAct 循环感知状态启用（ADR 0217）。</summary>
    public static bool PerceptionEnabled => IsEnabled(JccFeatureFlag.Perception);

    /// <summary>显式流程感知面启用（ADR 0237；关闭不探测不注入）。</summary>
    public static bool SituationPerceptionEnabled => IsEnabled(JccFeatureFlag.SituationPerception);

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

    /// <summary>删除路径黑名单启用（默认启用，显式假值才关闭）。</summary>
    public static bool DeletionProtectSystemPathsEnabled => IsEnabled(JccFeatureFlag.DeletionProtectSystemPaths);

    /// <summary>删除优先移入隔离区启用（默认启用，显式假值才关闭）。</summary>
    public static bool DeletionSoftDeleteEnabled => IsEnabled(JccFeatureFlag.DeletionSoftDelete);

    /// <summary>时长参数单位防错门卫启用（默认启用，显式假值才关闭；ADR 0216）。</summary>
    public static bool DurationConfirmEnabled => IsEnabled(JccFeatureFlag.DurationConfirm);

    /// <summary>工具调用生命周期状态机启用（默认启用，显式假值才关闭；ADR 0220）。</summary>
    public static bool ToolLifecycleEnabled => IsEnabled(JccFeatureFlag.ToolLifecycle);

    /// <summary>所有业务工具后台启动启用（默认启用，显式假值才关闭；控制面除外，ADR 0221）。</summary>
    public static bool AllBackgroundEnabled => IsEnabled(JccFeatureFlag.AllBackground);

    /// <summary>长任务每小时自检泵送启用（默认启用，显式假值才关闭；ADR 0223）。</summary>
    public static bool LongTaskPumpEnabled => IsEnabled(JccFeatureFlag.LongTaskPump);

    /// <summary>后台任务健康看门狗启用（默认启用，显式假值才关闭；ADR 0224）。</summary>
    public static bool ToolWatchdogEnabled => IsEnabled(JccFeatureFlag.ToolWatchdog);

    /// <summary>看门狗只读任务受限自动恢复启用（默认启用，显式假值才关闭；ADR 0225）。</summary>
    public static bool ToolWatchdogAutoRecoveryEnabled => IsEnabled(JccFeatureFlag.ToolWatchdogAutoRecovery);
    /// <summary>启动时后台检查更新总开关启用（默认启用，显式假值才关闭；ADR 0226）。</summary>
    public static bool UpdateCheckEnabled => IsEnabled(JccFeatureFlag.UpdateCheck);

    /// <summary>GitHub API 动态路由启用（默认启用，显式假值才关闭；ADR 0229）。</summary>
    public static bool GitHubApiDynamicRoutingEnabled => IsEnabled(JccFeatureFlag.GitHubApiDynamicRouting);

    /// <summary>GitHub API 延迟路由启用（默认启用，显式假值才关闭；ADR 0230）。</summary>
    public static bool GitHubApiLatencyRoutingEnabled => IsEnabled(JccFeatureFlag.GitHubApiLatencyRouting);

    /// <summary>工具瞬态失败托管重试启用（默认启用，显式假值才关闭；DSG066）。</summary>
    public static bool ToolTransientRetryEnabled => IsEnabled(JccFeatureFlag.ToolTransientRetry);

    /// <summary>CI 失败日志自动并行落盘启用（默认启用，显式假值才关闭；DSG066 P8）。</summary>
    public static bool GhCiFailureLogsEnabled => IsEnabled(JccFeatureFlag.GhCiFailureLogs);

    /// <summary>工具暴露 override 与首轮 CLI 列表生效（默认启用；关闭按 tiers 默认值回退到恒 4，DSG068 D7）。</summary>
    public static bool ToolExposureOverrideEnabled => IsEnabled(JccFeatureFlag.ToolExposureOverride);

    /// <summary>工具执行结构化 trace 启用（默认启用；关闭不写新记录，DSG071）。</summary>
    public static bool ToolTraceEnabled => IsEnabled(JccFeatureFlag.ToolTrace);

    /// <summary>环境事件惰性收件箱启用（默认启用；关闭不记录，DSG071）。</summary>
    public static bool EnvironmentInboxEnabled => IsEnabled(JccFeatureFlag.EnvironmentInbox);

    /// <summary>Bot 首次提示词追加 personality 偏好段启用（默认启用；DSG071）。</summary>
    public static bool BotPersonalityEnabled => IsEnabled(JccFeatureFlag.BotPersonality);


    /// <summary>轮盘水位线默认阈值（与 RoundRobinScheduler.DefaultWaterlineThreshold 保持一致）。</summary>
    private static readonly int DefaultTeamWaterline = FeatureFlagCatalog.GetInt("JccFeatureFlags.DefaultTeamWaterline"); // yaml默认 3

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
    public static bool IsEnabled(JccFeatureFlag flag) {
        var key = flag.ToString();
        if (!FeatureFlagCatalog.Default.Flags.ContainsKey(key)) {
            throw new ArgumentOutOfRangeException(nameof(flag), flag,
                $"未在 resources/config/feature_flags/ 分域目录登记的功能开关 '{key}'");
        }
        return FeatureFlagCatalog.GetBool(key);
    }
}
