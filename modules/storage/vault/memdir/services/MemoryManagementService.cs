namespace Core.Memdir;

/// <summary>
/// 内存管理服务实现
/// </summary>
public sealed partial class MemoryManagementService : ServiceEntity, IMemoryManagementService {
    private readonly MemoryStore _memoryStore;
    private readonly TeamMemoryPathStore _teamPathStore;
    private readonly MemoryMgmtActor _mgmtActor;
    private readonly MemoryRelevanceScorer _relevanceScorer;
    private readonly ILogger<MemoryManagementService>? _logger;
    private readonly IClockService _clock;
    private readonly MemoryOptionalServices? _optional;

    /// <summary>
    /// 构造内存管理服务
    /// </summary>
    /// <param name="memoryStore">记忆存储</param>
    /// <param name="optional">可选的辅助服务集合</param>
    /// <param name="logger">可选的日志记录器</param>
    /// <param name="clock">可选的时钟服务,为 null 则使用系统时钟</param>
    /// <param name="persistencePipeline">可选的持久化管道</param>
    /// <param name="fs">可选的文件系统抽象</param>
    public MemoryManagementService(
        MemoryStore memoryStore,
        MemoryOptionalServices? optional = null,
        ILogger<MemoryManagementService>? logger = null,
        IClockService? clock = null,
        IPersistencePipeline? persistencePipeline = null,
        IFileSystem? fs = null) {
        _memoryStore = memoryStore ?? throw new ArgumentNullException(nameof(memoryStore));
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
        _relevanceScorer = new MemoryRelevanceScorer(_clock);
        _optional = optional;
        _teamPathStore = new TeamMemoryPathStore(persistencePipeline, fs, _logger);
        _mgmtActor = new MemoryMgmtActor(this, _logger);
    }

    #region Async Methods Implementation

    /// <inheritdoc />
    public async Task<string> AddMemoryAsync(string content, MemoryType type = MemoryType.User, string? title = null, List<string>? tags = null, string? source = null, CancellationToken ct = default) {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException(L.T(StringKey.VaultContentCannotBeEmptyThrow), nameof(content));

        ct.ThrowIfCancellationRequested();
        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);

        var entry = _memoryStore.AddMemory(content, type, title, tags, source);

        // MemoryScanner（/memory db、搜索、健康报告）读取的是按类型分目录的单条 JSON，
        // 只写 MemoryStore 聚合快照会出现「添加成功、列表却查不到」。这里补上扫描器可见的文件。
        if (_optional?.MemoryPaths is not null && _optional.FileOperationService is not null) {
            var filePath = _optional.MemoryPaths.GetMemoryFilePath(MemoryId.From(entry.Id), type);
            var json = RelaxedJsonSerializer.Serialize(entry, MemdirJsonContext.Default);
            var write = await _optional.FileOperationService.WriteFileAsync(filePath, json, ct).ConfigureAwait(false);
            if (!write.Success)
                throw new InvalidOperationException($"记忆已创建但写入失败: {write.ErrorMessage}");
        }

        _logger?.LogInformation(L.T(StringKey.VaultLogMemoryAdded), entry.Id, type);

        return entry.Id;
    }

    /// <inheritdoc />
    public async Task<MemoryScanResult> ScanMemoriesAsync(string query, string? category = null, int limit = 10, CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        return await _mgmtActor.ScanMemoriesAsync(query, category, limit, ct).ConfigureAwait(false);
    }

    internal async Task<MemoryScanResult> ScanMemoriesCoreAsync(string query, string? category, int limit, CancellationToken ct) {
        _logger?.LogInformation(L.T(StringKey.VaultLogScanMemory), query, category ?? L.T(StringKey.VaultAllCategory));
        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);

        // 将字符串 category 转换为 MemoryType
        var memoryType = MemoryTypeExtensions.FromValue(category);

        var results = await FetchCandidateMemoriesAsync(query, memoryType, limit, ct).ConfigureAwait(false);
        var scoredMemories = await ScoreMemoriesAsync(results, query, limit, ct).ConfigureAwait(false);

        // 使用 IMemoryTruncator 对长内容进行截断
        if (_optional?.MemoryTruncator != null) {
            scoredMemories = scoredMemories
                .Select(sm => sm with {
                    Memory = sm.Memory with {
                        Content = _optional.MemoryTruncator.SmartTruncate(sm.Memory.Content, query)
                    }
                })
                .ToList();
        }

        var scanResult = new MemoryScanResult {
            TotalMemories = results.Count,
            RelevantMemories = scoredMemories,
            ScanTime = _clock.GetUtcNow()
        };

        // 记录搜索历史
        await RecordScanHistoryAsync(query, scanResult, ct).ConfigureAwait(false);

        RecordMemoryMetrics("scan", scanResult.TotalMemories, scanResult.RelevantMemories.Count);

        return scanResult;
    }

    private async Task<List<MemoryEntry>> FetchCandidateMemoriesAsync(string query, MemoryType? memoryType, int limit, CancellationToken ct) {
        if (_optional?.MemoryScanner != null) {
            // 使用 IMemoryScanner 获取记忆
            var scanResults = memoryType.HasValue
                ? await _optional.MemoryScanner.ScanByTypeAsync(memoryType.Value, ct).ConfigureAwait(false)
                : await _optional.MemoryScanner.ScanAllAsync(ct).ConfigureAwait(false);
            return scanResults.ToList();
        }
        return _memoryStore.Search(query, memoryType, (int)Math.Min((long)limit * 2, int.MaxValue)).ToList();
    }

    private async Task<List<DetailedScoredMemory>> ScoreMemoriesAsync(
        List<MemoryEntry> results, string query, int limit, CancellationToken ct) {
        if (_optional?.RelevanceSelector != null) {
            // 使用 IMemoryRelevanceSelector 进行相关性选择
            var selectedMemories = await _optional.RelevanceSelector.SelectRelevantMemoriesAsync(
                results, query, limit, ct).ConfigureAwait(false);
            return selectedMemories
                .Select(sm => new DetailedScoredMemory {
                    Memory = sm.Memory,
                    RelevanceScore = sm.RelevanceScore,
                    MatchReason = _relevanceScorer.GetMatchReason(sm.Memory, query)
                })
                .ToList();
        }

        return results.Select(m => new DetailedScoredMemory {
            Memory = m,
            RelevanceScore = _relevanceScorer.CalculateAdvancedRelevanceScore(m, query),
            MatchReason = _relevanceScorer.GetMatchReason(m, query)
        })
        .OrderByDescending(m => m.RelevanceScore)
        .Take(limit)
        .ToList();
    }

    private async Task RecordScanHistoryAsync(string query, MemoryScanResult scanResult, CancellationToken ct) {
        if (_optional?.SearchHistoryService is null) return;
        try {
            var topIds = scanResult.RelevantMemories
                .Take(5)
                .Select(m => m.Memory.Id)
                .ToImmutableList();

            await _optional.SearchHistoryService.RecordSearchAsync(
                query, scanResult.TotalMemories, topIds, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, L.T(StringKey.VaultLogRecordSearchHistoryFailed), query);
        }
    }

    /// <inheritdoc />
    public async Task<List<MemoryAgeInfo>> GetMemoryAgeInfoAsync(CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        return await _mgmtActor.GetMemoryAgeInfoAsync(ct).ConfigureAwait(false);
    }

    internal async Task<List<MemoryAgeInfo>> GetMemoryAgeInfoCoreAsync(CancellationToken ct) {
        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        var stats = _memoryStore.GetStatistics();

        var memories = stats.RecentlyAdded
            .Concat(stats.MostAccessed)
            .DistinctBy(m => m.Id);

        if (_optional?.AgeCalculator != null) {
            // 使用 IMemoryAgeCalculator 计算老化信息
            return memories.Select(m => {
                var agedRelevance = _optional?.AgeCalculator.CalculateAgedRelevance(m);
                var shouldArchive = _optional?.AgeCalculator.ShouldArchive(m);
                return new MemoryAgeInfo {
                    MemoryId = MemoryId.From(m.Id),
                    CreatedAt = m.CreatedAt,
                    LastAccessedAt = m.LastAccessedAt,
                    AccessCount = m.AccessCount
                };
            })
            .ToList();
        }

        return memories.Select(m => new MemoryAgeInfo {
            MemoryId = MemoryId.From(m.Id),
            CreatedAt = m.CreatedAt,
            LastAccessedAt = m.LastAccessedAt,
            AccessCount = m.AccessCount
        })
        .ToList();
    }

    /// <inheritdoc />
    public async Task<MemoryHealthReport> GetHealthReportAsync(CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        var ageInfos = await GetMemoryAgeInfoAsync(ct).ConfigureAwait(false);

        if (ageInfos.Count == 0) {
            return new MemoryHealthReport();
        }

        var healthy = ageInfos.Count(a => a.HealthScore >= 50);
        var needsAttention = ageInfos.Count(a => a.HealthScore < 50 && a.HealthScore >= 20);
        var shouldArchive = ageInfos.Count(a => a.ShouldArchive);
        var shouldDelete = ageInfos.Count(a => a.ShouldDelete);

        // 计算年龄分布
        var ageDistribution = new Dictionary<string, int> {
            [L.T(StringKey.VaultAgeLess7Days)] = ageInfos.Count(a => a.AgeInDays < 7),
            [L.T(StringKey.VaultAge7To30Days)] = ageInfos.Count(a => a.AgeInDays >= 7 && a.AgeInDays < 30),
            [L.T(StringKey.VaultAge30To90Days)] = ageInfos.Count(a => a.AgeInDays >= 30 && a.AgeInDays < 90),
            [L.T(StringKey.VaultAgeMore90Days)] = ageInfos.Count(a => a.AgeInDays >= 90)
        };

        return new MemoryHealthReport {
            TotalMemories = ageInfos.Count,
            HealthyMemories = healthy,
            NeedsAttention = needsAttention,
            ShouldArchive = shouldArchive,
            ShouldDelete = shouldDelete,
            AverageHealthScore = ageInfos.Average(a => a.HealthScore),
            AgeDistribution = ageDistribution
        };
    }

    /// <inheritdoc />
    public async Task AddTeamMemoryPathAsync(TeamId teamId, string path, bool isShared = true, List<string>? allowedAgents = null, CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        await _mgmtActor.AddTeamMemoryPathAsync(teamId, path, isShared, allowedAgents, ct).ConfigureAwait(false);
    }

    internal Task AddTeamMemoryPathCoreAsync(TeamId teamId, string path, bool isShared, List<string>? allowedAgents, CancellationToken ct) {
        return _teamPathStore.AddTeamMemoryPathCoreAsync(teamId, path, isShared, allowedAgents, ct);
    }

    /// <inheritdoc />
    public async Task<List<TeamMemoryPath>> GetTeamMemoryPathsAsync(TeamId? teamId = null, CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        return await _mgmtActor.GetTeamMemoryPathsAsync(teamId, ct).ConfigureAwait(false);
    }

    internal Task<List<TeamMemoryPath>> GetTeamMemoryPathsCoreAsync(TeamId? teamId, CancellationToken ct) {
        return _teamPathStore.GetTeamMemoryPathsCoreAsync(teamId, ct);
    }

    /// <inheritdoc />
    public async Task<bool> RemoveTeamMemoryPathAsync(TeamId teamId, string path, CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        return await _mgmtActor.RemoveTeamMemoryPathAsync(teamId, path, ct).ConfigureAwait(false);
    }

    internal Task<bool> RemoveTeamMemoryPathCoreAsync(TeamId teamId, string path, CancellationToken ct) {
        return _teamPathStore.RemoveTeamMemoryPathCoreAsync(teamId, path, ct);
    }

    /// <inheritdoc />
    public async Task<MemoryScanResult> ScanTeamMemoriesAsync(TeamId teamId, string query, int limit = 10, CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        return await _mgmtActor.ScanTeamMemoriesAsync(teamId, query, limit, ct).ConfigureAwait(false);
    }

    internal async Task<MemoryScanResult> ScanTeamMemoriesCoreAsync(TeamId teamId, string query, int limit, CancellationToken ct) {
        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        var teamPaths = _teamPathStore.GetTeamMemoryPathsCore(teamId);

        if (teamPaths.Count == 0) {
            return new MemoryScanResult { TotalMemories = 0 };
        }

        var pathPrefixes = new HashSet<string>(teamPaths.Select(tp => tp.Path), StringComparer.OrdinalIgnoreCase);

        var filteredMemories = _memoryStore.Search(query, null, (int)Math.Min((long)limit * 2, int.MaxValue))
            .Where(m => pathPrefixes.Any(prefix => m.Source?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();

        List<DetailedScoredMemory> results;
        if (_optional?.RelevanceSelector != null) {
            // 使用 IMemoryRelevanceSelector 进行相关性选择
            var selectedMemories = await _optional.RelevanceSelector.SelectRelevantMemoriesAsync(
                filteredMemories, query, limit, ct).ConfigureAwait(false);
            results = selectedMemories
                .Select(sm => new DetailedScoredMemory {
                    Memory = sm.Memory,
                    RelevanceScore = sm.RelevanceScore,
                    MatchReason = L.T(StringKey.VaultTeamShared, teamId)
                })
                .ToList();
        } else {
            results = filteredMemories
                .Select(m => new DetailedScoredMemory {
                    Memory = m,
                    RelevanceScore = _relevanceScorer.CalculateAdvancedRelevanceScore(m, query),
                    MatchReason = L.T(StringKey.VaultTeamShared, teamId)
                })
                .OrderByDescending(m => m.RelevanceScore)
                .Take(limit)
                .ToList();
        }

        // 使用 IMemoryTruncator 对长内容进行截断
        if (_optional?.MemoryTruncator != null) {
            results = results
                .Select(sm => sm with {
                    Memory = sm.Memory with {
                        Content = _optional.MemoryTruncator.SmartTruncate(sm.Memory.Content, query)
                    }
                })
                .ToList();
        }

        return new MemoryScanResult {
            TotalMemories = results.Count,
            RelevantMemories = results,
            ScanTime = _clock.GetUtcNow()
        };
    }

    #endregion

    #region Sync Methods Implementation - Obsolete



    /// <inheritdoc />
    public async Task<MemoryCleanupResult> CleanupOldMemoriesAsync(
        int? archiveAfterDays = null,
        int? deleteAfterDays = null,
        CancellationToken ct = default) {
        var archiveDays = archiveAfterDays ?? 90;
        var deleteDays = deleteAfterDays ?? 180;

        if (archiveDays > deleteDays) {
            throw new ArgumentOutOfRangeException(
                nameof(archiveAfterDays),
                archiveDays,
                $"归档天数 ({archiveDays}) 不能大于删除天数 ({deleteDays})；归档必须先于删除，请调整参数使 archiveAfterDays <= deleteAfterDays。");
        }

        _logger?.LogInformation(L.T(StringKey.VaultLogStartCleanup),
            archiveDays, deleteDays);

        var ageInfos = await GetMemoryAgeInfoAsync(ct).ConfigureAwait(false);
        var result = new MemoryCleanupResult {
            CheckedCount = ageInfos.Count
        };

        foreach (var ageInfo in ageInfos) {
            ct.ThrowIfCancellationRequested();

            if (ageInfo.DaysSinceLastAccess > deleteDays && ageInfo.AccessCount < 2) {
                // 删除旧且很少访问的记忆
                _memoryStore.DeleteMemory(ageInfo.MemoryId.Value);
                result.DeletedCount++;
                result.ProcessedIds.Add(ageInfo.MemoryId.Value);
                _logger?.LogDebug(L.T(StringKey.VaultLogDeleteMemory), ageInfo.MemoryId);
            } else if (_optional?.AgeCalculator != null) {
                // 使用 IMemoryAgeCalculator 判断是否应该归档
                if (_memoryStore.TryGetMemory(ageInfo.MemoryId.Value, out var memory)
                    && _optional.AgeCalculator.ShouldArchive(memory)) {
                    await ArchiveMemoryAsync(ageInfo.MemoryId, ct).ConfigureAwait(false);
                    result.ArchivedCount++;
                    result.ProcessedIds.Add(ageInfo.MemoryId.Value);
                    _logger?.LogDebug(L.T(StringKey.VaultLogArchiveMemory), ageInfo.MemoryId);
                } else {
                    result.RetainedCount++;
                }
            } else if (ageInfo.DaysSinceLastAccess > archiveDays && ageInfo.AccessCount < 3) {
                // 归档较旧且访问较少的记忆
                await ArchiveMemoryAsync(ageInfo.MemoryId, ct).ConfigureAwait(false);
                result.ArchivedCount++;
                result.ProcessedIds.Add(ageInfo.MemoryId.Value);
                _logger?.LogDebug(L.T(StringKey.VaultLogArchiveMemory), ageInfo.MemoryId);
            } else {
                result.RetainedCount++;
            }
        }

        _logger?.LogInformation(L.T(StringKey.VaultLogCleanupComplete),
            result.CheckedCount, result.ArchivedCount, result.DeletedCount, result.RetainedCount);

        RecordMemoryMetrics("cleanup", result.CheckedCount, result.ArchivedCount + result.DeletedCount);

        return result;
    }

    /// <inheritdoc />
    public async Task<bool> ArchiveMemoryAsync(MemoryId memoryId, CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        return _memoryStore.ArchiveMemory(memoryId.Value);
    }

    /// <inheritdoc />
    public async Task<bool> RestoreMemoryAsync(MemoryId memoryId, CancellationToken ct = default) {
        ct.ThrowIfCancellationRequested();
        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        return _memoryStore.RestoreMemory(memoryId.Value);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemoryEntry>> SearchPastConversationsAsync(
        string query, int maxResults = 10, CancellationToken ct = default) {
        if (_optional?.SearchHistoryService is null) {
            _logger?.LogWarning(L.T(StringKey.VaultLogSearchHistoryNotRegistered));
            return Array.Empty<MemoryEntry>();
        }

        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        return await _optional.SearchHistoryService.SearchPastConversationsAsync(query, maxResults, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PastContextSection> BuildSearchingPastContextSectionAsync(
        string currentQuery, int maxMemories = 5, CancellationToken ct = default) {
        if (_optional?.SearchHistoryService is null) {
            _logger?.LogWarning(L.T(StringKey.VaultLogSearchHistoryNotRegisteredContext));
            return new PastContextSection {
                PromptText = string.Empty,
                ReferencedMemoryCount = 0
            };
        }

        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        return await _optional.SearchHistoryService.BuildSearchingPastContextSectionAsync(currentQuery, maxMemories, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<DailyLogEntry> AppendDailyLogEntryAsync(
        string content,
        DailyLogCategory category = DailyLogCategory.Action,
        MemoryId? relatedMemoryId = null,
        CancellationToken ct = default) {
        if (_optional?.DailyLogService is null) {
            _logger?.LogWarning(L.T(StringKey.VaultLogDailyLogNotRegistered));
            return new DailyLogEntry {
                Content = content,
                Category = category,
                RelatedMemoryId = relatedMemoryId
            };
        }

        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        return await _optional.DailyLogService.AppendEntryAsync(content, category, relatedMemoryId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> BuildDailyLogPromptAsync(int maxEntries = 20, CancellationToken ct = default) {
        if (_optional?.DailyLogService is null) {
            _logger?.LogWarning(L.T(StringKey.VaultLogDailyLogNotRegisteredPrompt));
            return string.Empty;
        }

        await _memoryStore.InitializeAsync(ct).ConfigureAwait(false);
        return await _optional.DailyLogService.BuildDailyLogPromptAsync(maxEntries, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<TeamSyncStatus> SyncTeamMemoryAsync(TeamId teamId, CancellationToken ct = default) {
        if (_optional?.TeamMemorySyncService is null) {
            _logger?.LogWarning(L.T(StringKey.VaultLogTeamSyncNotRegistered));
            return Task.FromResult(new TeamSyncStatus {
                TeamId = teamId,
                IsWatching = false,
                SyncedMemoryCount = 0
            });
        }

        return _optional.TeamMemorySyncService.SyncTeamMemoryAsync(teamId, ct);
    }

    /// <inheritdoc />
    public TeamSyncStatus? GetTeamSyncStatus(TeamId teamId) {
        return _optional?.TeamMemorySyncService?.GetSyncStatus(teamId);
    }

    #endregion

    #region Private Methods

    private void RecordMemoryMetrics(string operation, int totalCount, int relevantCount) {
        _optional?.TelemetryService?.RecordCount("memory.operation.count", new Dictionary<string, string> { ["operation"] = operation }, "count", "Memory operation count");
        _optional?.TelemetryService?.RecordHistogram("memory.operation.total", totalCount, new Dictionary<string, string> { ["operation"] = operation }, "count", "Memory operation total items");
    }

    #endregion

    /// <summary>
    /// 异步释放内存管理 Actor 资源。
    /// </summary>
    public override async ValueTask DisposeAsync() {
        await _mgmtActor.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
