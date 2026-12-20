namespace Infrastructure.Diagnostics;

/// <summary>运行时环境事件数值参数唯一读取入口（DSG072，全部来自 FeatureFlagCatalog）。</summary>
public static class RuntimeEventSettings {
    /// <summary>人工通知同类事件冷却分钟数。</summary>
    public static int NotifyCooldownMinutes => Math.Max(1, FeatureFlagCatalog.GetInt("RuntimeEvents.NotifyCooldownMinutes"));

    /// <summary>跨分支/worktree 重叠扫描按仓库节流秒数。</summary>
    public static int WorktreeScanIntervalSeconds => Math.Max(1, FeatureFlagCatalog.GetInt("RuntimeEvents.WorktreeScanIntervalSeconds"));

    /// <summary>参与重叠检查的最近本地分支上限。</summary>
    public static int WorktreeMaxBranches => Math.Clamp(FeatureFlagCatalog.GetInt("RuntimeEvents.WorktreeMaxBranches"), 1, 64);

    /// <summary>参与重叠检查的最近本地分支时间窗口天数。</summary>
    public static int RecentBranchDays => Math.Max(1, FeatureFlagCatalog.GetInt("RuntimeEvents.RecentBranchDays"));

    /// <summary>单个事件携带路径上限。</summary>
    public static int MaxPathsPerEvent => Math.Clamp(FeatureFlagCatalog.GetInt("RuntimeEvents.MaxPathsPerEvent"), 1, 100);

    /// <summary>注入 AI 的单条可忽略提示字符上限。</summary>
    public static int HintMaxChars => Math.Clamp(FeatureFlagCatalog.GetInt("RuntimeEvents.HintMaxChars"), 64, 4000);

    /// <summary>0 轮冲突探测同仓库结果缓存时间。</summary>
    public static TimeSpan BootstrapCacheTtl => FeatureFlagCatalog.GetTimeSpan("RuntimeEvents.BootstrapCacheTtlMs");

    /// <summary>0 轮冲突探测超时降级预算。</summary>
    public static TimeSpan BootstrapProbeTimeout => FeatureFlagCatalog.GetTimeSpan("RuntimeEvents.BootstrapProbeTimeoutMs");

    /// <summary>SMTP 发信超时上限（避免邮件服务器不可达时阻塞调用方）。</summary>
    public static TimeSpan SmtpTimeout => TimeSpan.FromMilliseconds(
        Math.Clamp(FeatureFlagCatalog.GetLong("RuntimeEvents.SmtpTimeoutMs"), 1000, 120000));

    /// <summary>环境事件日志/游标跨进程租约获取超时。</summary>
    public static TimeSpan InboxLockTimeout => TimeSpan.FromMilliseconds(
        Math.Clamp(FeatureFlagCatalog.GetLong("RuntimeEvents.InboxLockTimeoutMs"), 500, 60000));

    /// <summary>0 轮冲突探测结果缓存的最大仓库条目数。</summary>
    public static int BootstrapCacheEntries => Math.Max(4, FeatureFlagCatalog.GetInt("RuntimeEvents.BootstrapCacheEntries"));

    /// <summary>环境感知源已见事件 ID 去重集合容量。</summary>
    public static int MaxSeenEventIds => Math.Max(16, FeatureFlagCatalog.GetInt("RuntimeEvents.MaxSeenEventIds"));

    /// <summary>第 0 轮工具版本探测结果缓存时长（进程内按工具清单缓存）。</summary>
    public static TimeSpan RoundZeroProbeCacheTtl => TimeSpan.FromMilliseconds(
        Math.Clamp(FeatureFlagCatalog.GetLong("RuntimeEvents.RoundZeroProbeCacheTtlMs"), 1000, 86400000));
}