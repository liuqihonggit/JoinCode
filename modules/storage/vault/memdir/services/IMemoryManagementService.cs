namespace Core.Memdir;

/// <summary>
/// 内存管理服务接口
/// </summary>
public interface IMemoryManagementService : IAsyncDisposable {
    #region Async Methods (Recommended)

    /// <summary>
    /// 异步添加记忆到存储
    /// </summary>
    Task<string> AddMemoryAsync(string content, MemoryType type = MemoryType.User, string? title = null, List<string>? tags = null, string? source = null, CancellationToken ct = default);

    /// <summary>
    /// 异步扫描内存，查找相关记忆
    /// </summary>
    Task<MemoryScanResult> ScanMemoriesAsync(string query, string? category = null, int limit = 10, CancellationToken ct = default);

    /// <summary>
    /// 异步获取记忆年龄信息
    /// </summary>
    Task<List<MemoryAgeInfo>> GetMemoryAgeInfoAsync(CancellationToken ct = default);

    /// <summary>
    /// 异步获取内存健康报告
    /// </summary>
    Task<MemoryHealthReport> GetHealthReportAsync(CancellationToken ct = default);

    /// <summary>
    /// 异步添加团队内存路径
    /// </summary>
    Task AddTeamMemoryPathAsync(TeamId teamId, string path, bool isShared = true, List<string>? allowedAgents = null, CancellationToken ct = default);

    /// <summary>
    /// 异步获取团队内存路径
    /// </summary>
    Task<List<TeamMemoryPath>> GetTeamMemoryPathsAsync(TeamId? teamId = null, CancellationToken ct = default);

    /// <summary>
    /// 异步移除团队内存路径
    /// </summary>
    Task<bool> RemoveTeamMemoryPathAsync(TeamId teamId, string path, CancellationToken ct = default);

    /// <summary>
    /// 异步扫描团队共享记忆
    /// </summary>
    Task<MemoryScanResult> ScanTeamMemoriesAsync(TeamId teamId, string query, int limit = 10, CancellationToken ct = default);

    /// <summary>
    /// 执行内存老化清理
    /// </summary>
    Task<MemoryCleanupResult> CleanupOldMemoriesAsync(
        int? archiveAfterDays = null,
        int? deleteAfterDays = null,
        CancellationToken ct = default);

    /// <summary>
    /// 归档记忆
    /// </summary>
    Task<bool> ArchiveMemoryAsync(MemoryId memoryId, CancellationToken ct = default);

    /// <summary>
    /// 恢复归档的记忆
    /// </summary>
    Task<bool> RestoreMemoryAsync(MemoryId memoryId, CancellationToken ct = default);

    /// <summary>
    /// 异步搜索过往对话记忆
    /// </summary>
    Task<IReadOnlyList<MemoryEntry>> SearchPastConversationsAsync(string query, int maxResults = 10, CancellationToken ct = default);

    /// <summary>
    /// 异步构建过往上下文提示文本
    /// </summary>
    Task<PastContextSection> BuildSearchingPastContextSectionAsync(string currentQuery, int maxMemories = 5, CancellationToken ct = default);

    /// <summary>
    /// 异步追加助手日志条目
    /// </summary>
    Task<DailyLogEntry> AppendDailyLogEntryAsync(
        string content,
        DailyLogCategory category = DailyLogCategory.Action,
        MemoryId? relatedMemoryId = null,
        CancellationToken ct = default);

    /// <summary>
    /// 异步构建今日日志提示文本
    /// </summary>
    Task<string> BuildDailyLogPromptAsync(int maxEntries = 20, CancellationToken ct = default);

    /// <summary>
    /// 异步同步团队共享记忆
    /// </summary>
    Task<TeamSyncStatus> SyncTeamMemoryAsync(TeamId teamId, CancellationToken ct = default);

    /// <summary>
    /// 获取团队同步状态
    /// </summary>
    TeamSyncStatus? GetTeamSyncStatus(TeamId teamId);

    #endregion
}
