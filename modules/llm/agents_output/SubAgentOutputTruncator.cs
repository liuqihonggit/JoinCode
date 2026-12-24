namespace Core.Agents;

/// <summary>
/// 子智能体输出截断器 — L3 落盘指针兜底
/// <para>当子智能体输出超过主智能体剩余预算时，完整落盘到归档目录的 subagent/ 子目录（见 TrashDirectoryCatalog），只返回指针+概要（不半截）。</para>
/// <para>对齐 openCode Truncate.output，但去掉半截预览，只给指针，要看就 read 全文。</para>
/// </summary>
public sealed partial class SubAgentOutputTruncator : ServiceEntity {
    private static readonly int CharsPerToken = FeatureFlagCatalog.GetInt("SubAgentOutputTruncator.CharsPerToken"); // yaml默认 4
    private const string ArchiveLeaf = "subagent";
    /// <summary>归档文件名里的时间戳格式（UTC）— 清理按它判定归档时间</summary>
    private const string ArchiveTimestampFormat = "yyyyMMddHHmmssfff";
    /// <summary>归档文件名里时间戳的位数（与 <see cref="ArchiveTimestampFormat"/> 一致）— 清理只认本类写出的名字</summary>
    private const int ArchiveTimestampDigits = 17;

    private readonly ILogger<SubAgentOutputTruncator> _logger;
    private readonly IFileSystem _fs;
    private readonly string _archiveDir;
    private readonly int _retentionDays;

    /// <summary>
    /// 构造子智能体输出截断器
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="config">工作流配置，读 <c>subAgent.archive.retentionDays</c> 做归档清理（该节点当前无外部配置入口，取 <see cref="SubAgentConfig"/> 默认值 7 天）。<b>必需</b>：可空会让 DI 静默填 null，配置接线就白做</param>
    /// <param name="archiveDir">存档目录（可选，默认「归档目录/subagent」）</param>
    public SubAgentOutputTruncator(
        IFileSystem fs,
        ILogger<SubAgentOutputTruncator> logger,
        WorkflowConfig config,
        string? archiveDir = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _archiveDir = archiveDir ?? Path.Combine(_fs.GetCurrentDirectory(), TrashDirectoryCatalog.Name, ArchiveLeaf);
        _logger = logger;
        // 0 = 不清理（永久保留）；上限 3650 天避免配置写成天文数字后越过日历边界
        _retentionDays = Math.Clamp(config.SubAgent.Archive.RetentionDays, 0, 3650);
    }

    /// <summary>
    /// 截断子智能体输出。若在预算内原样返回；超预算则落盘并返回指针。
    /// </summary>
    /// <param name="agentId">子智能体标识</param>
    /// <param name="output">子智能体完整输出文本</param>
    /// <param name="remainingTokenBudget">主智能体剩余 token 预算</param>
    /// <param name="summary">一句话概要（可选），来自 L0 包装</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task<SubAgentOutputTruncationResult> TruncateAsync(
        AgentId agentId,
        string output,
        int remainingTokenBudget,
        string? summary = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrEmpty(output))
            return new SubAgentOutputTruncationResult(output, null, false);

        var outputTokens = EstimateTokens(output);
        if (outputTokens <= remainingTokenBudget)
            return new SubAgentOutputTruncationResult(output, null, false);

        var archivedPath = await ArchiveAsync(agentId, output, cancellationToken).ConfigureAwait(false);
        var lineCount = output.Count(c => c == '\n') + 1;
        var pointer = BuildPointer(agentId, lineCount, outputTokens, summary, archivedPath);
        return new SubAgentOutputTruncationResult(pointer, archivedPath, true);
    }

    /// <summary>
    /// 估算 token 数 — 对齐项目 CharsPerToken=4
    /// </summary>
    public static int EstimateTokens(string text) => text.Length / CharsPerToken;

    private static string BuildPointer(AgentId agentId, int lineCount, int tokenCount, string? summary, string path) {
        var summaryPart = string.IsNullOrWhiteSpace(summary) ? "" : $"，概要：{summary}";
        return $"[子智能体 {agentId} 报告 {lineCount}行/{tokenCount}token{summaryPart}。完整存档 {path}，read 查看]";
    }

    private async Task<string> ArchiveAsync(AgentId agentId, string output, CancellationToken cancellationToken) {
        if (!_fs.DirectoryExists(_archiveDir))
            _fs.CreateDirectory(_archiveDir);

        var safeId = SanitizeAgentId(agentId);
        var fileName = $"{safeId}_{DateTime.UtcNow.ToString(ArchiveTimestampFormat, CultureInfo.InvariantCulture)}.md";
        var fullPath = Path.Combine(_archiveDir, fileName);
        await _fs.WriteAllTextAsync(fullPath, output, cancellationToken).ConfigureAwait(false);
        PruneExpiredArchives();
        return fullPath;
    }

    /// <summary>
    /// 清理超过保留期的归档文件 —— 落盘时顺手剪，避免 <c>.xxx/subagent/</c> 无限累积。
    /// <para>按文件名里的归档时间判定，不看文件系统 mtime：备份/同步/检出会重写 mtime，
    /// 那会让老归档永远不过期；名字里的时间戳是本类写入时钉死的，唯一可信。</para>
    /// <para>尽力而为：清理失败只记 debug，绝不影响本次落盘（回合一结束文件就被删才是真故障）。</para>
    /// </summary>
    private void PruneExpiredArchives() {
        if (_retentionDays <= 0) return;

        try {
            var cutoff = DateTime.UtcNow.AddDays(-_retentionDays);
            foreach (var path in _fs.EnumerateFiles(_archiveDir, "*.md", SearchOption.TopDirectoryOnly)) {
                if (ParseArchiveTimestamp(Path.GetFileName(path)) is not { } archivedUtc) continue;
                if (archivedUtc >= cutoff) continue;
                _fs.DeleteFile(path);
            }
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "清理归档目录失败（已跳过，不影响落盘）：{Dir}", _archiveDir);
        }
    }

    /// <summary>
    /// 解析本类写出的归档文件名里的时间戳（<c>{agentId}_{yyyyMMddHHmmssfff}.md</c>）。
    /// <para>不是本类命名规范的文件返回 null —— 归档目录可被指向别处，绝不按扩展名误删别人的 <c>.md</c>。</para>
    /// </summary>
    private static DateTime? ParseArchiveTimestamp(string fileName) {
        if (!fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return null;

        var stem = fileName.AsSpan(0, fileName.Length - 3);
        var separator = stem.LastIndexOf('_');
        if (separator <= 0 || stem.Length - separator - 1 != ArchiveTimestampDigits) return null;

        var stamp = stem[(separator + 1)..];
        foreach (var c in stamp) {
            if (!char.IsAsciiDigit(c)) return null;
        }

        return DateTime.TryParseExact(
            stamp,
            ArchiveTimestampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var archivedUtc)
            ? archivedUtc
            : null;
    }

    /// <summary>文件名非法字符集（缓存避免每次调用 Path.GetInvalidFileNameChars + Array.IndexOf 的 O(n²) 开销）</summary>
    private static readonly FrozenSet<char> InvalidFileNameChars = FrozenSet.Create(Path.GetInvalidFileNameChars());

    private static string SanitizeAgentId(AgentId agentId) {
        var value = agentId.Value;
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
            sb.Append(InvalidFileNameChars.Contains(c) ? '_' : c);
        return sb.ToString();
    }
}