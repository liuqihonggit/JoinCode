namespace Core.Context;

/// <summary>
/// 内容替换服务实现，对齐 TS 工具结果预算与持久化机制
/// </summary>
public sealed partial class ContentReplacementService : ServiceEntity, IContentReplacementService {
    private readonly IToolResultFileService _fileService;
    private readonly ILogger<ContentReplacementService>? _logger;
    private readonly bool _enabled;
    private readonly int _maxToolResultsPerMessageChars;

    /// <summary>
    /// DI 自动解析构造函数 — IOptions&lt;QueryEngineConfig&gt; 可选
    /// 未注册时使用 ContentReplacementConfig 默认值（enabled=true, 200000 chars）
    /// </summary>
    public ContentReplacementService(
        IToolResultFileService fileService,
        IOptions<Configuration.QueryEngineConfig>? configOptions = null,
        ILogger<ContentReplacementService>? logger = null) {
        _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
        _logger = logger;

        var crConfig = configOptions?.Value?.ContentReplacement ?? new Configuration.ContentReplacementConfig();
        _enabled = crConfig.Enabled;
        _maxToolResultsPerMessageChars = crConfig.MaxToolResultsPerMessageChars;
    }

    /// <summary>
    /// 对齐 TS maybePersistLargeToolResult — 纯函数，不修改任何 state
    /// 仅检查内容大小和工具阈值，超限时持久化到磁盘并返回替换字符串
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="toolUseId">工具调用 ID</param>
    /// <param name="content">工具结果内容</param>
    /// <param name="sessionId">会话 ID</param>
    /// <returns>替换字符串；未超限或持久化失败时返回 null</returns>
    public async ValueTask<string?> MaybePersistLargeToolResult(
        string toolName,
        ToolUseId toolUseId,
        string content,
        SessionId sessionId) {
        // 对齐 TS isToolResultContentEmpty — 空结果替换为标记文本
        // inc-4586: 空 tool_result 在 prompt 尾部会导致某些模型发出停止序列
        if (string.IsNullOrWhiteSpace(content)) {
            return string.Format(ContentReplacementConstants.NoOutputTemplate, toolName);
        }

        // 对齐 TS getPersistenceThreshold — 工具级阈值
        var threshold = ContentReplacementConstants.GetPersistenceThreshold(toolName);

        // Infinity(-1) = 永不持久化（如 Read，防止 Read→file→Read 循环）
        if (threshold < 0)
            return null;

        if (content.Length <= threshold) {
            return null;
        }

        // 对齐 TS: maybePersistLargeToolResult 不检查 seenIds
        // seenIds 属于 budget 机制的状态，maybePersist 是独立的 per-tool 即时持久化
        // 两者独立运行，不应耦合

        // 对齐 TS: 持久化失败时返回 null（保留原始内容）
        PersistedToolResult? persisted = null;
        try {
            persisted = await _fileService.PersistToolResult(sessionId, toolUseId, content).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "Failed to persist tool result: Tool={ToolName}, Id={ToolUseId}", toolName, toolUseId);
            return null;
        }

        var replacement = ContentReplacementConstants.BuildPersistedOutputMessage(persisted);

        // 对齐 TS: maybePersistLargeToolResult 是纯函数，不修改 state
        // state 的修改仅由 ApplyToolResultBudget (enforceToolResultBudget) 负责
        // 调用方如需同步 state，应自行处理

        _logger?.LogDebug("Persisted large tool result: Tool={ToolName}, Id={ToolUseId}, Size={Size}, File={Filepath}",
            toolName, toolUseId, content.Length, persisted.Filepath);

        return replacement;
    }

    /// <summary>
    /// 对齐 TS applyToolResultBudget — 按消息分组执行预算检查，超限工具结果并发持久化并替换内容
    /// 副作用: 原地修改 state（SeenIds 与 Replacements）
    /// </summary>
    /// <param name="messages">原始消息列表</param>
    /// <param name="state">内容替换状态，原地修改</param>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="neverPersistTools">永不持久化的工具名集合（可选）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>处理后的消息列表与本次新产生的替换记录</returns>
    public async Task<JoinCode.Abstractions.Brain.Context.ContentReplacementOutcome> ApplyToolResultBudgetAsync(
        IReadOnlyList<ApiMessage> messages,
        ContentReplacementState state,
        SessionId sessionId,
        HashSet<string>? neverPersistTools = null,
        CancellationToken cancellationToken = default) {
        neverPersistTools ??= [];

        // 对齐 TS skipToolNames — 自动添加 Infinity 工具（如 Read）
        var effectiveNeverPersist = new HashSet<string>(neverPersistTools, StringComparer.Ordinal);
        foreach (var name in ContentReplacementConstants.GetNeverPersistToolNames()) effectiveNeverPersist.Add(name);

        var groups = CollectCandidatesByMessage(messages);
        var toolNameMap = effectiveNeverPersist.Count > 0 ? BuildToolNameMap(messages) : null;
        var replacementMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var newlyReplaced = new List<ContentReplacementRecord>();
        var budget = _maxToolResultsPerMessageChars;
        var toPersistAll = new List<(ToolCallId ToolCallId, string Content)>();
        foreach (var group in groups) {
            ProcessGroup(group, state, effectiveNeverPersist, toolNameMap, budget, replacementMap, toPersistAll);
        }

        if (toPersistAll.Count > 0) {
            var persistResults = await Task.WhenAll(
                toPersistAll.Select(c => PersistCandidateAsync(c, sessionId, state, replacementMap, cancellationToken)))
                .ConfigureAwait(false);
            foreach (var r in persistResults) {
                if (r.Success && r.Replacement is not null) {
                    newlyReplaced.Add(new ContentReplacementRecord {
                        Kind = ContentReplacementRecordKind.ToolResult,
                        ToolUseId = ToolUseId.From(r.ToolCallId.Value),
                        Replacement = r.Replacement,
                    });
                }
            }
        }

        if (replacementMap.Count == 0) {
            var needsReapply = messages.Any(m =>
                m.Role == MessageRole.Tool &&
                m.ExtractToolCallId() is { } id &&
                state.Replacements.ContainsKey(id.Value));
            if (!needsReapply)
                return new JoinCode.Abstractions.Brain.Context.ContentReplacementOutcome(messages, newlyReplaced);
        }

        var result = ReplaceMessageContents(messages, state, replacementMap);
        return new JoinCode.Abstractions.Brain.Context.ContentReplacementOutcome(result, newlyReplaced);
    }

    private async Task<(bool Success, ToolCallId ToolCallId, string? Replacement)> PersistCandidateAsync(
        (ToolCallId ToolCallId, string Content) c, SessionId sessionId,
        ContentReplacementState state, Dictionary<string, string> replacementMap, CancellationToken cancellationToken) {
        try {
            var persisted = await _fileService.PersistToolResultAsync(sessionId, ToolUseId.From(c.ToolCallId.Value), c.Content, cancellationToken).ConfigureAwait(false);
            var replacement = ContentReplacementConstants.BuildPersistedOutputMessage(persisted);
            // 对齐 TS: 标记 seen 与 replacements 同步，保证并发读者不会看到 X∈seenIds 但 X∉replacements
            state.Replacements[c.ToolCallId.Value] = replacement;
            state.SeenIds.TryAdd(c.ToolCallId.Value, 0);
            replacementMap[c.ToolCallId.Value] = replacement;
            _logger?.LogDebug("Budget-persisted tool result: Id={ToolUseId}, Size={Size}, File={Filepath}",
                c.ToolCallId, c.Content.Length, persisted.Filepath);
            return (Success: true, ToolCallId: c.ToolCallId, Replacement: replacement);
        } catch (Exception ex) {
            // 对齐 TS: 持久化失败时跳过，保留原始内容
            _logger?.LogWarning(ex, "Failed to budget-persist tool result: Id={ToolUseId}", c.ToolCallId);
            state.SeenIds.TryAdd(c.ToolCallId.Value, 0);
            return (Success: false, ToolCallId: c.ToolCallId, Replacement: null);
        }
    }

    private static List<ApiMessage> ReplaceMessageContents(
        IReadOnlyList<ApiMessage> messages, ContentReplacementState state, Dictionary<string, string> replacementMap) {
        var result = new List<ApiMessage>(messages.Count);
        foreach (var msg in messages) {
            var toolCallId = msg.ExtractToolCallId();
            if (msg.Role == MessageRole.Tool && toolCallId is not null && replacementMap.TryGetValue(toolCallId.Value, out var replacement)) {
                result.Add(new ApiMessage(MessageRole.Tool, replacement, msg.Metadata));
            } else if (msg.Role == MessageRole.Tool && toolCallId is not null && state.Replacements.TryGetValue(toolCallId.Value, out var existingReplacement)) {
                result.Add(new ApiMessage(MessageRole.Tool, existingReplacement, msg.Metadata));
            } else {
                result.Add(msg);
            }
        }
        return result;
    }

    /// <summary>
    /// 按 user message 分组 — 对齐 TS collectCandidatesByMessage
    /// assistant 消息创建组边界，连续的 user/tool 消息属于同一组
    /// seenAsstIds: 同一 assistant ID 的片段不创建新边界（abort/parallel-tools 场景）
    /// </summary>
    private static List<List<(int Index, ToolCallId ToolCallId, string Content, string ToolName)>> CollectCandidatesByMessage(
        IReadOnlyList<ApiMessage> messages) {
        var groups = new List<List<(int Index, ToolCallId ToolCallId, string Content, string ToolName)>>();
        var current = new List<(int Index, ToolCallId ToolCallId, string Content, string ToolName)>();

        // 对齐 TS seenAsstIds — 同一 assistant ID 重复出现时不创建新边界
        // 场景: abort/hook-stop 导致 [asst(X), user(trA), asst(X), user(trB)]
        // normalizeMessagesForAPI 会合并同 ID 片段，预算也必须视为同一组
        var seenAsstIds = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < messages.Count; i++) {
            var msg = messages[i];

            if (msg.Role == MessageRole.Assistant) {
                // 提取 assistant 消息 ID（从 ToolCalls[0].Id 或生成基于索引的 ID）
                var asstId = ExtractAssistantMessageId(msg, i);
                if (seenAsstIds.Contains(asstId)) {
                    // 同 ID 的 assistant 片段不创建新边界
                    continue;
                }
                // 新的 assistant 消息 → 刷新组
                if (current.Count > 0) {
                    groups.Add(current);
                    current = new();
                }
                seenAsstIds.Add(asstId);
                continue;
            }

            if (msg.Role != MessageRole.Tool) {
                // user/system 消息不创建边界
                continue;
            }

            var toolCallId = msg.ExtractToolCallId();
            if (toolCallId is null || string.IsNullOrEmpty(msg.Content)) {
                continue;
            }

            // 对齐 TS isContentAlreadyCompacted — 已被 persisted-output 替换的内容不再作为 candidate
            if (IsContentAlreadyCompacted(msg.Content))
                continue;

            // 对齐 TS hasImageBlock — 仅跳过包含图片的 tool result
            // TS: content.some(b => typeof b === 'object' && 'type' in b && b.type === 'image')
            // 不跳过含 tool_reference 等非图片类型的合法 budget candidate
            if (msg.ContentBlocks is not null && msg.ContentBlocks.Any(b => b.Type == ToolContentType.Image))
                continue;

            var toolName = msg.ExtractToolName() ?? string.Empty;
            current.Add((i, toolCallId, msg.Content, toolName));
        }

        if (current.Count > 0)
            groups.Add(current);

        return groups;
    }

    /// <summary>
    /// 提取 assistant 消息的唯一标识 — 对齐 TS message.message.id
    /// 优先使用 ToolCalls[0].Id，否则使用索引作为后备
    /// </summary>
    private static string ExtractAssistantMessageId(ApiMessage msg, int fallbackIndex) {
        foreach (var (id, _) in msg.ExtractToolCalls()) {
            if (!string.IsNullOrEmpty(id))
                return $"asst:{id}";
        }

        // 无 ToolCalls 的 assistant 消息（纯文本回复）使用索引
        return $"asst:idx:{fallbackIndex}";
    }

    /// <summary>
    /// 处理单个消息组 — 对齐 TS enforceToolResultBudget 对每组的处理
    /// 不执行持久化，仅收集需要持久化的候选到 toPersistAll
    /// </summary>
    private static void ProcessGroup(
        List<(int Index, ToolCallId ToolCallId, string Content, string ToolName)> candidates,
        ContentReplacementState state,
        HashSet<string> neverPersistTools,
        Dictionary<string, string>? toolNameMap,
        int budget,
        Dictionary<string, string> replacementMap,
        List<(ToolCallId ToolCallId, string Content)> toPersistAll) {
        // 三分区: mustReapply / frozen / fresh — 对齐 TS partitionByPriorDecision
        var frozenSize = 0;
        var fresh = new List<(ToolCallId ToolCallId, string Content, string ToolName, int Size)>();

        foreach (var c in candidates) {
            if (state.Replacements.TryGetValue(c.ToolCallId.Value, out var replacement)) {
                // mustReapply: 之前已被替换，必须重新应用相同字符串
                replacementMap[c.ToolCallId.Value] = replacement;
                frozenSize += replacement.Length;
            } else if (state.SeenIds.ContainsKey(c.ToolCallId.Value)) {
                // frozen: 之前已见但未替换，不可触碰
                frozenSize += c.Content.Length;
            } else {
                // fresh: 首次出现，可做决策
                fresh.Add((c.ToolCallId, c.Content, c.ToolName, c.Content.Length));
            }
        }

        if (fresh.Count == 0) {
            MarkAllSeen(candidates, state);
            return;
        }

        // 过滤 neverPersistTools — 对齐 TS skipToolNames
        var eligible = FilterEligibleCandidates(fresh, toolNameMap, neverPersistTools, state);

        var freshSize = eligible.Sum(f => f.Size);

        // 检查是否需要持久化 — 对齐 TS: frozenSize + freshSize > limit
        if (frozenSize + freshSize <= budget) {
            // 未超预算，所有 eligible 标记为 seen（frozen）
            MarkAllSeen(eligible.Select(f => f.ToolCallId.Value), state);
            return;
        }

        // 选择要持久化的结果 — 对齐 TS selectFreshToReplace: 按大小降序贪心选择
        var toPersist = SelectFreshToPersist(eligible, frozenSize + freshSize, budget);

        // 对齐 TS 原子性: 先标记非选中的 candidate 为 seen
        // 非选中 = 所有 candidates 中不在 toPersist 中的
        var selectedIds = new HashSet<string>(
            toPersist.Select(p => p.ToolCallId.Value), StringComparer.Ordinal);
        foreach (var c in candidates) {
            if (!selectedIds.Contains(c.ToolCallId.Value))
                state.SeenIds.TryAdd(c.ToolCallId.Value, 0);
        }

        // 收集需要持久化的候选 — 持久化由调用方并发执行
        // 对齐 TS: toPersist.push(...selected)
        toPersistAll.AddRange(toPersist);
    }

    private static void MarkAllSeen(IEnumerable<string> toolCallIds, ContentReplacementState state) {
        foreach (var id in toolCallIds)
            state.SeenIds.TryAdd(id, 0);
    }

    private static void MarkAllSeen(IEnumerable<(int Index, ToolCallId ToolCallId, string Content, string ToolName)> candidates, ContentReplacementState state) {
        foreach (var c in candidates)
            state.SeenIds.TryAdd(c.ToolCallId.Value, 0);
    }

    private static List<(ToolCallId ToolCallId, string Content, string ToolName, int Size)> FilterEligibleCandidates(
        List<(ToolCallId ToolCallId, string Content, string ToolName, int Size)> fresh,
        Dictionary<string, string>? toolNameMap,
        HashSet<string> neverPersistTools,
        ContentReplacementState state) {
        var eligible = new List<(ToolCallId ToolCallId, string Content, string ToolName, int Size)>();
        foreach (var f in fresh) {
            var effectiveToolName = f.ToolName;
            if (toolNameMap is not null && toolNameMap.TryGetValue(f.ToolCallId.Value, out var mappedName))
                effectiveToolName = mappedName;

            if (neverPersistTools.Contains(effectiveToolName)) {
                // 跳过的工具立即标记为 seen（frozen），不计入 freshSize
                state.SeenIds.TryAdd(f.ToolCallId.Value, 0);
                continue;
            }

            eligible.Add(f);
        }
        return eligible;
    }

    private static List<(ToolCallId ToolCallId, string Content)> SelectFreshToPersist(
        List<(ToolCallId ToolCallId, string Content, string ToolName, int Size)> eligible,
        int remaining,
        int budget) {
        var sorted = eligible.OrderByDescending(f => f.Size);
        var toPersist = new List<(ToolCallId ToolCallId, string Content)>();

        foreach (var f in sorted) {
            if (remaining <= budget) break;
            toPersist.Add((f.ToolCallId, f.Content));
            // 对齐 TS: 减去全量大小，不加预览大小
            // TS 注释: "previews are ~2K and results hitting this path are much larger,
            // so subtracting the full size is a close approximation for selection purposes"
            remaining -= f.Size;
        }
        return toPersist;
    }

    /// <summary>
    /// 构建 toolCallId → toolName 映射 — 对齐 TS buildToolNameMap
    /// 从 assistant 消息的 tool_use blocks 提取，而非 tool 消息的 Metadata
    /// tool_use 总在 tool_result 之前，所以到预算检查时名称已知
    /// 使用 ApiMessageExtensions.ExtractToolCalls 统一提取
    /// </summary>
    private static Dictionary<string, string> BuildToolNameMap(IReadOnlyList<ApiMessage> messages) {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var msg in messages) {
            if (msg.Role != MessageRole.Assistant)
                continue;

            foreach (var (id, name) in msg.ExtractToolCalls()) {
                map[id] = name;
            }
        }
        return map;
    }

    /// <summary>
    /// 从替换记录重建内容替换状态
    /// </summary>
    /// <param name="records">替换记录列表</param>
    /// <returns>重建后的状态</returns>
    public ContentReplacementState ReconstructState(IReadOnlyList<ContentReplacementRecord> records) {
        var state = new ContentReplacementState();
        foreach (var record in records) {
            // 对齐 TS: 仅处理 kind=ToolResult 的记录
            if (record.Kind != ContentReplacementRecordKind.ToolResult)
                continue;
            state.SeenIds.TryAdd(record.ToolUseId.Value, 0);
            state.Replacements[record.ToolUseId.Value] = record.Replacement;
        }
        return state;
    }

    /// <summary>
    /// 对齐 TS reconstructContentReplacementState — 从消息历史提取 candidate IDs，
    /// 从记录恢复 replacements，从 inheritedReplacements 继承缺失的替换
    /// </summary>
    /// <param name="messages">消息历史</param>
    /// <param name="records">替换记录列表</param>
    /// <param name="inheritedReplacements">继承的替换映射（可选）</param>
    /// <returns>重建后的状态</returns>
    public ContentReplacementState ReconstructState(
        IReadOnlyList<ApiMessage> messages,
        IReadOnlyList<ContentReplacementRecord> records,
        IReadOnlyDictionary<string, string>? inheritedReplacements = null) {
        var state = new ContentReplacementState();

        // 1. 从消息历史提取所有 candidate IDs — 对齐 TS collectCandidatesByMessage
        var groups = CollectCandidatesByMessage(messages);
        var candidateIds = new HashSet<string>(
            groups.SelectMany(g => g).Select(c => c.ToolCallId.Value),
            StringComparer.Ordinal);

        // 2. 将所有 candidate IDs 添加到 seenIds
        foreach (var id in candidateIds)
            state.SeenIds.TryAdd(id, 0);

        // 3. 从 records 恢复 replacements（仅当 kind=ToolResult 且 toolUseId 在 candidateIds 中）
        // 对齐 TS: r.kind === 'tool-result' && candidateIds.has(r.toolUseId)
        foreach (var record in records) {
            if (record.Kind == ContentReplacementRecordKind.ToolResult &&
                candidateIds.Contains(record.ToolUseId.Value)) {
                state.Replacements[record.ToolUseId.Value] = record.Replacement;
            }
        }

        // 4. 从 inheritedReplacements 继承（仅当 id 在 candidateIds 中且没有已有 replacement）
        if (inheritedReplacements is not null) {
            foreach (var kvp in inheritedReplacements) {
                if (candidateIds.Contains(kvp.Key) && !state.Replacements.ContainsKey(kvp.Key)) {
                    state.Replacements[kvp.Key] = kvp.Value;
                }
            }
        }

        return state;
    }

    /// <summary>
    /// 对齐 TS provisionContentReplacementState — 功能开关入口
    /// 功能开关关闭时返回 false（query 会跳过整个预算执行）
    /// 有初始消息时走重建路径（保证恢复会话时 prompt cache 一致性）
    /// 无初始消息时走新建路径
    /// </summary>
    /// <param name="state">新建或重建的状态</param>
    /// <param name="initialMessages">初始消息列表（可选）</param>
    /// <param name="initialContentReplacements">初始替换记录（可选）</param>
    /// <returns>功能开关启用返回 true</returns>
    public bool TryProvisionContentReplacementState(
        out ContentReplacementState? state,
        IReadOnlyList<ApiMessage>? initialMessages = null,
        IReadOnlyList<ContentReplacementRecord>? initialContentReplacements = null) {
        // 对齐 TS getFeatureValue_CACHED_MAY_BE_STALE('tengu_hawthorn_steeple', false)
        // C# 通过 ContentReplacementConfig.Enabled 配置，默认启用
        if (!_enabled) {
            state = null;
            return false;
        }

        state = initialMessages is { Count: > 0 }
            ? ReconstructState(initialMessages, initialContentReplacements ?? [])
            : new ContentReplacementState();
        return true;
    }

    /// <summary>
    /// 对齐 TS reconstructForSubagentResume — 子智能体恢复重建
    /// 传入父级 state 的 replacements 作为继承替换源
    /// 父级状态为 null 时直接返回 false（功能开关关闭）
    /// </summary>
    /// <param name="state">重建后的状态</param>
    /// <param name="parentState">父级内容替换状态（可选）</param>
    /// <param name="resumedMessages">恢复后的消息列表</param>
    /// <param name="sidechainRecords">子链替换记录</param>
    /// <returns>父级状态存在并重建成功返回 true</returns>
    public bool TryReconstructForSubagentResume(
        out ContentReplacementState? state,
        ContentReplacementState? parentState,
        IReadOnlyList<ApiMessage> resumedMessages,
        IReadOnlyList<ContentReplacementRecord> sidechainRecords) {
        if (parentState is null) {
            state = null;
            return false;
        }

        // 将父级 replacements 转为 IReadOnlyDictionary 传入 ReconstructState
        // 父级已有的替换决策会填充 sidechain 记录中没有覆盖到的条目
        state = ReconstructState(
            resumedMessages,
            sidechainRecords,
            parentState.Replacements);
        return true;
    }

    /// <summary>
    /// 对齐 TS isContentAlreadyCompacted — 检测内容是否已被 persisted-output 或截断标记替换
    /// 已替换的内容不应再作为 budget candidate，防止重复持久化
    /// 使用 StartsWith 而非 Contains — 对齐 TS 注释:
    /// "avoids false-positives when the tag appears anywhere else in the content"
    /// </summary>
    private static bool IsContentAlreadyCompacted(string content) {
        // 检测 <persisted-output> 标签 — MaybePersistLargeToolResult 的替换产物
        // TS: content.startsWith("<persisted-output>") — 只在开头匹配
        if (content.StartsWith(ContentReplacementConstants.PersistedOutputOpen, StringComparison.Ordinal))
            return true;

        // 检测截断标记 — ToolResultTruncator 的替换产物
        if (content.StartsWith(ContentReplacementConstants.TruncatedPrefix, StringComparison.Ordinal))
            return true;

        return false;
    }
}