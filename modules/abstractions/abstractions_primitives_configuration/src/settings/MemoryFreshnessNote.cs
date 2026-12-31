
namespace JoinCode.Abstractions.Configuration.Settings;

/// <summary>
/// 记忆新鲜度提示（ADR 0251 统一时效文案来源）
/// 按记忆文件最后写入时间（mtime）计算已过天数，提示 AI 记忆只是线索而非现状和法律，陈旧记忆可能影响当前工作。
/// </summary>
public static class MemoryFreshnessNote {
    /// <summary>
    /// 一天的毫秒数
    /// </summary>
    private const long MillisecondsPerDay = 86_400_000L;

    /// <summary>记忆时效提示天数门槛参数键。</summary>
    public const string MinAgeDaysParameterKey = "MemoryFreshness.MinAgeDays";

    /// <summary>
    /// 计算记忆年龄（天数）
    /// 向下取整，0=今天，1=昨天，2+=更早
    /// </summary>
    public static int MemoryAgeDays(long mtimeMs) {
        return MemoryAgeDays(mtimeMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    /// <summary>
    /// 按给定当前时刻（Unix 毫秒）计算记忆年龄天数 — 便于测试注入固定时刻。
    /// UTC 日历口径下按 UTC 日历日差计算，与“记录于 yyyy-MM-dd”标签同源（ADR 0268）；
    /// 关闭回退按经过 24 小时向下取整。
    /// </summary>
    public static int MemoryAgeDays(long mtimeMs, long nowMs) {
        if (!JccFeatureFlags.UtcFreshnessCalendarDaysEnabled) {
            var ageMs = nowMs - mtimeMs;
            return Math.Max(0, (int)(ageMs / MillisecondsPerDay));
        }

        var today = DateTimeOffset.FromUnixTimeMilliseconds(nowMs).UtcDateTime.Date;
        var recorded = DateTimeOffset.FromUnixTimeMilliseconds(mtimeMs).UtcDateTime.Date;
        return Math.Max(0, (int)(today - recorded).TotalDays);
    }

    /// <summary>
    /// 人类可读的年龄字符串
    /// </summary>
    public static string MemoryAge(long mtimeMs) {
        var days = MemoryAgeDays(mtimeMs);
        if (days == 0) return "today";
        if (days == 1) return "yesterday";
        return $"{days} days ago";
    }

    /// <summary>
    /// 纯文本过时警告（超过门槛天数的记忆）。
    /// </summary>
    public static string FreshnessText(long mtimeMs) {
        var days = MemoryAgeDays(mtimeMs);
        var minAgeDays = FeatureFlagCatalog.GetInt(MinAgeDaysParameterKey);
        if (days <= minAgeDays) return string.Empty;

        if (JccFeatureFlags.MemoryFreshnessEnabled && JccFeatureFlags.MemoryFreshnessPromptNoticeEnabled) {
            var recordedDate = DateTimeOffset.FromUnixTimeMilliseconds(mtimeMs)
                .ToUniversalTime()
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return $"[记忆时效提醒] 这份记忆记录于 {recordedDate}，距今已过 {days} 天。" +
                   "记忆只是当时写下的线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作。" +
                   "请以当前代码、配置、git 记录与实测为准核验后再据此行动，并按需更新或归档该记忆。";
        }

        return $"This memory is {days} days old. " +
               "Memories are point-in-time observations, not live state — " +
               "claims about code behavior or file:line citations may be outdated. " +
               "Verify against current code before asserting as fact.";
    }

    /// <summary>
    /// 包装在 system-reminder 标签中的过时提示，用于文件读取输出与每回合注入。
    /// </summary>
    public static string FreshnessNote(long mtimeMs) {
        var text = FreshnessText(mtimeMs);
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return $"<system-reminder>{text}</system-reminder>\n";
    }

    /// <summary>
    /// 查询期自动召回块的统一时效提醒；总开关关闭时返回空字符串。
    /// 召回条目来自内存索引、无可靠单条写入时间，故只给定性提醒不逐条标天数。
    /// </summary>
    public static string RecallNoticeText() {
        if (!JccFeatureFlags.MemoryFreshnessEnabled) return string.Empty;
        return JccFeatureFlags.MemoryFreshnessPromptNoticeEnabled
            ? "<system-reminder>[记忆时效提醒] 以上为历史检索线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作。请以当前代码、配置、git 记录与实测为准核验后再据此行动。</system-reminder>"
            : "<system-reminder>These recalled memories are point-in-time observations, not live state or rules. Verify against current code before acting.</system-reminder>";
    }

    /// <summary>
    /// 检查文件路径是否为记忆文件（覆盖项目元记忆/索引/主题/规则与用户记忆/rules/memdir）。
    /// </summary>
    public static bool IsMemoryFile(string filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) return false;

        var normalizedPath = Path.GetFullPath(filePath);
        var cwd = Path.GetFullPath(Environment.CurrentDirectory);
        var projectConfigDir = Path.Combine(cwd, AppDataConstants.Paths.ProjectConfigFolderName);
        if (string.Equals(normalizedPath, Path.Combine(projectConfigDir, "MEMORY.md"), StringComparison.OrdinalIgnoreCase))
            return true;
        if (IsUnder(normalizedPath, Path.Combine(projectConfigDir, "memory"))
            || IsUnder(normalizedPath, Path.Combine(projectConfigDir, "rules")))
            return true;

        var jccDir = AppDataConstants.Paths.JccDirectory;
        return IsUnder(normalizedPath, Path.Combine(jccDir, "memories"))
            || IsUnder(normalizedPath, Path.Combine(jccDir, "rules"))
            || IsUnder(normalizedPath, Path.Combine(jccDir, "memdir"));
    }

    private static bool IsUnder(string fullPath, string directory) {
        var dir = Path.GetFullPath(directory);
        return fullPath.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
