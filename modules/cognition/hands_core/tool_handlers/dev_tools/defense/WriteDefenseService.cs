namespace Tools.Handlers;

/// <summary>
/// 写入防御服务 — 薄编排层，注入 7 个独立 node，适配 node 泛型结果到 <see cref="ToolResult"/> + 诊断。
/// 一切皆为 node/插件（ADR 0104）：每个 node 是独立公共对象，可被任意工具注入使用。
/// 本服务职责：① 注入 node ② 将 node 的 string? error 包装为 ToolResult + 诊断 ③ 按 profile 消费点执行操作对应的防御链。
/// <para>
/// DSG062 P1-1 / TASK317：步骤执行顺序由 profile 消费点 <c>write-defense-chain</c> 决定，
/// 每个操作包含哪些步骤由 <c>resources/guard/write_defense.yml</c> 声明；调用方不再手写 <c>.Then(...)</c> 拼链。
/// </para>
/// </summary>
public sealed class WriteDefenseService {
    /// <summary>写入防御步骤链在 profile 中的消费点 ID（contract: guard）。</summary>
    public const string ConsumerId = "write-defense-chain";

    private static readonly string[] DefaultStepOrder = [
        "reject-unc-path",
        "reject-platform-path",
        "reject-notebook-edit",
        "reject-identical-strings",
        "resolve-sandbox",
        "swarm-boundary-guard",
        "check-team-mem-secrets",
        "guard-meta-memory",
        "validate-settings-edit",
        "validate-keyword-sections-edit",
        "validate-doctor-agent-edit",
        "require-read-before-write",
        "guard-stale-write",
        "backup-before-write",
    ];

    private readonly SecretGuardNode _secretGuard;
    private readonly FileBackupNode _backupNode;
    private readonly WriteNotifyNode _notifyNode;
    private readonly SandboxGuardNode _sandboxNode;
    private readonly FileStateGuardNode _stateNode;
    private readonly FormatValidatorNode _validatorNode;
    private readonly PlatformGuardNode _platformGuardNode;
    private readonly ITelemetryService? _telemetryService;
    private readonly IFileSystem _fs;
    private readonly Dictionary<string, StepEntry> _stepById;
    private readonly StepEntry[] _orderedSteps;
    private readonly Dictionary<WriteDefenseOperation, string[]> _operationStepIds;

    /// <summary>
    /// 构造写入防御服务
    /// </summary>
    /// <param name="secretGuard">团队密钥检测 node</param>
    /// <param name="backupNode">写前备份 node</param>
    /// <param name="notifyNode">写入通知 node</param>
    /// <param name="sandboxNode">沙箱守卫 node</param>
    /// <param name="stateNode">文件状态守卫 node</param>
    /// <param name="validatorNode">格式校验 node</param>
    /// <param name="telemetryService">可选遥测服务</param>
    /// <param name="profiles">Profile 管理器；顺序唯一来源，为 null 时用默认顺序（单测/旧装配兼容）</param>
    /// <param name="platformGuardNode">平台护栏 node；null 时按当前运行平台路由（单测/旧装配兼容）</param>
    /// <param name="fs">文件系统抽象（解析元记忆规范路径用；null 时退回当前进程工作目录）</param>
    public WriteDefenseService(
        SecretGuardNode secretGuard,
        FileBackupNode backupNode,
        WriteNotifyNode notifyNode,
        SandboxGuardNode sandboxNode,
        FileStateGuardNode stateNode,
        FormatValidatorNode validatorNode,
        ITelemetryService? telemetryService = null,
        JoinCode.Abstractions.Composition.IProfileManager? profiles = null,
        PlatformGuardNode? platformGuardNode = null,
        IFileSystem? fs = null) {
        _secretGuard = secretGuard ?? throw new ArgumentNullException(nameof(secretGuard));
        _backupNode = backupNode ?? throw new ArgumentNullException(nameof(backupNode));
        _notifyNode = notifyNode ?? throw new ArgumentNullException(nameof(notifyNode));
        _sandboxNode = sandboxNode ?? throw new ArgumentNullException(nameof(sandboxNode));
        _stateNode = stateNode ?? throw new ArgumentNullException(nameof(stateNode));
        _validatorNode = validatorNode ?? throw new ArgumentNullException(nameof(validatorNode));
        _platformGuardNode = platformGuardNode ?? new PlatformGuardNode();
        _telemetryService = telemetryService;
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));

        _stepById = new Dictionary<string, StepEntry>(StringComparer.Ordinal) {
            ["reject-unc-path"] = new("reject-unc-path", RejectUncPath),
            ["reject-platform-path"] = new("reject-platform-path", RejectPlatformPath),
            ["reject-notebook-edit"] = new("reject-notebook-edit", RejectNotebookEdit),
            ["reject-identical-strings"] = new("reject-identical-strings", RejectIdenticalStrings),
            ["resolve-sandbox"] = new("resolve-sandbox", ResolveSandboxAsync),
            ["swarm-boundary-guard"] = new("swarm-boundary-guard", GuardSwarmBoundary),
            ["check-team-mem-secrets"] = new("check-team-mem-secrets", CheckTeamMemSecrets),
            ["guard-meta-memory"] = new("guard-meta-memory", GuardMetaMemory),
            ["validate-settings-edit"] = new("validate-settings-edit", ValidateSettingsEditAsync),
            ["validate-keyword-sections-edit"] = new("validate-keyword-sections-edit", ValidateKeywordSectionsEdit),
            ["validate-doctor-agent-edit"] = new("validate-doctor-agent-edit", ValidateDoctorAgentEdit),
            ["require-read-before-write"] = new("require-read-before-write", RequireReadBeforeWrite),
            ["guard-stale-write"] = new("guard-stale-write", GuardStaleWriteAsync),
            ["backup-before-write"] = new("backup-before-write", BackupBeforeWriteAsync),
        };
        _orderedSteps = OrderChain(_stepById, profiles);
        _operationStepIds = BuildOperationStepIds(_orderedSteps, _stepById);
    }

    /// <summary>
    /// 开始构建写入防御链。返回 <see cref="WriteDefense"/> 构建器，链式追加防御步骤。
    /// </summary>
    /// <param name="filePath">原始文件路径</param>
    /// <param name="contentToCheck">待检测内容（密钥检测用；null 跳过）</param>
    /// <param name="operation">操作类型（遥测）</param>
    /// <param name="operationLabel">操作标签（"writing"/"editing"，诊断用）</param>
    /// <param name="oldString">FileEdit 的 old_string（settings 预模拟用，其他传 null）</param>
    /// <param name="newString">FileEdit 的 new_string（settings 预模拟用，其他传 null）</param>
    /// <param name="replaceAll">FileEdit 的 replace_all（settings 预模拟用）</param>
    /// <returns>写入防御链构建器</returns>
    public WriteDefense Begin(
        string filePath,
        string? contentToCheck,
        FileOperationType operation,
        string operationLabel,
        string? oldString = null,
        string? newString = null,
        bool replaceAll = false)
        => WriteDefense.Begin(filePath, contentToCheck, operation, operationLabel, oldString, newString, replaceAll);

    /// <summary>
    /// 按操作类型 + profile 顺序执行完整写入防御链（调用方不再手拼 <c>.Then(...)</c>）。
    /// </summary>
    /// <param name="operation">写入防御操作类型（决定步骤集合）。</param>
    /// <param name="filePath">原始文件路径。</param>
    /// <param name="contentToCheck">待检测内容（null 跳过密钥检测）。</param>
    /// <param name="telemetryOperation">遥测用文件操作类型。</param>
    /// <param name="operationLabel">操作标签（诊断用）。</param>
    /// <param name="oldString">旧字符串（FileEdit settings 预模拟用）。</param>
    /// <param name="newString">新字符串（FileEdit settings 预模拟用）。</param>
    /// <param name="replaceAll">是否替换全部（FileEdit settings 预模拟用）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>防御链执行结果（含拒绝步骤与轨迹）。</returns>
    public async ValueTask<WriteDefenseOutcome> ExecuteChainAsync(
        WriteDefenseOperation operation,
        string filePath,
        string? contentToCheck,
        FileOperationType telemetryOperation,
        string operationLabel,
        string? oldString = null,
        string? newString = null,
        bool replaceAll = false,
        CancellationToken ct = default) {
        if (!_operationStepIds.TryGetValue(operation, out var stepIds))
            throw new InvalidOperationException($"写入防御链没有操作 '{operation}' 的步骤配置。");

        var chain = Begin(filePath, contentToCheck, telemetryOperation, operationLabel, oldString, newString, replaceAll);
        foreach (var stepId in stepIds)
            chain = chain.Then(StepId.From(stepId), _stepById[stepId].Run);
        return await chain.ExecuteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 取指定操作在当前 profile 顺序下的步骤 id 列表 — 供测试与诊断断言使用。
    /// </summary>
    /// <param name="operation">写入防御操作类型。</param>
    /// <returns>步骤 id 列表（按执行顺序）。</returns>
    internal IReadOnlyList<string> GetChainStepIds(WriteDefenseOperation operation) =>
        _operationStepIds.TryGetValue(operation, out var stepIds)
            ? stepIds
            : throw new InvalidOperationException($"写入防御链没有操作 '{operation}' 的步骤配置。");

    /// <summary>
    /// 按节点 ID 取防御步骤 — 供节点工厂暴露，让每个步骤在 <c>--dump-nodes</c> 里可见。
    /// </summary>
    /// <param name="nodeId">节点 ID（kebab-case）。</param>
    /// <returns>该节点的步骤委托。</returns>
    public WriteDefenseStepAsync StepOf(NodeId nodeId) {
        ArgumentException.ThrowIfNullOrEmpty(nodeId.Value);
        return _stepById.TryGetValue(nodeId.Value, out var entry)
            ? entry.Run
            : throw new InvalidOperationException(
                $"Write 防御链没有节点 '{nodeId}'。已注册: {string.Join(", ", _stepById.Keys.Order(StringComparer.Ordinal))}。");
    }

    private static StepEntry[] OrderChain(
        Dictionary<string, StepEntry> stepById,
        JoinCode.Abstractions.Composition.IProfileManager? profiles) {
        if (profiles is not null
            && profiles.Current.Consumers.TryGetValue(ConsumerId, out var consumer)
            && consumer.Nodes.Count > 0) {
            var declared = new HashSet<string>(consumer.Nodes.Select(static n => n.Id), StringComparer.Ordinal);
            var missing = stepById.Keys
                .Where(id => !declared.Contains(id))
                .Order(StringComparer.Ordinal)
                .ToArray();
            if (missing.Length > 0) {
                throw new InvalidOperationException(
                    $"写入防御链 profile 消费点 '{ConsumerId}' 缺少必需步骤: {string.Join(", ", missing)}。" +
                    $"已声明: {string.Join(", ", declared.Order(StringComparer.Ordinal))}。");
            }
        }

        var items = DefaultStepOrder.Select(id => stepById[id]).ToArray();
        var ordered = JoinCode.Abstractions.Composition.NodeChainOrder.Order(
            items,
            profiles,
            ConsumerId,
            static entry => JoinCode.Abstractions.Composition.NodeChainOrder.KebabToPascal(entry.Id),
            static _ => 0,
            "Write 防御步骤");
        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteLine(
            $"[ORDER] {ConsumerId}: {string.Join(" > ", ordered.Select(static entry => entry.Id))}");
        return ordered;
    }

    private static Dictionary<WriteDefenseOperation, string[]> BuildOperationStepIds(
        StepEntry[] orderedSteps,
        Dictionary<string, StepEntry> stepById) {
        var rules = WriteDefenseRules.Default;
        var orderIndex = new Dictionary<string, int>(orderedSteps.Length, StringComparer.Ordinal);
        for (var i = 0; i < orderedSteps.Length; i++)
            orderIndex[orderedSteps[i].Id] = i;

        var result = new Dictionary<WriteDefenseOperation, string[]>();
        foreach (var operation in WriteDefenseRules.AllOperations) {
            var key = WriteDefenseRules.KeyOf(operation);
            if (!rules.Operations.TryGetValue(key, out var configuredSteps) || configuredSteps.Count == 0) {
                throw new InvalidOperationException(
                    $"写入防御规则缺少操作 '{key}' 的步骤配置（fail-closed）。");
            }

            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var stepId in configuredSteps) {
                if (!stepById.ContainsKey(stepId)) {
                    throw new InvalidOperationException(
                        $"写入防御规则操作 '{key}' 引用了未注册步骤 '{stepId}'。已注册: {string.Join(", ", stepById.Keys.Order(StringComparer.Ordinal))}。");
                }
                if (!unique.Add(stepId)) {
                    throw new InvalidOperationException(
                        $"写入防御规则操作 '{key}' 含重复步骤 '{stepId}'。");
                }
            }

            var orderedIds = orderedSteps
                .Where(step => unique.Contains(step.Id))
                .Select(static step => step.Id)
                .ToArray();
            if (orderedIds.Length != unique.Count) {
                throw new InvalidOperationException(
                    $"写入防御规则操作 '{key}' 的步骤未全部出现在 profile 排序结果中。");
            }
            result.Add(operation, orderedIds);
        }
        return result;
    }

    private sealed record StepEntry(string Id, WriteDefenseStepAsync Run);

    // ════════════════════════════════════════════════════════════════════
    //  通用防御步骤（所有写入/编辑工具共用）— 委托各 node，适配 ToolResult
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// UNC 路径拒绝 — 拒绝以 \\ 或 // 开头的路径，防 NTLM 凭据泄露。
    /// 对齐 TS: FileWriteTool.ts L182 / FileEditTool.ts L179。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> RejectUncPath(WriteDefenseContext ctx, CancellationToken ct) {
        if (!PathGuardNode.IsUncPath(ctx.OriginalPath))
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildUncPathWriteRejectedDiagnostic();
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 平台路径护栏 — 委托 <see cref="PlatformGuardNode"/>，按运行平台拒绝设备命名空间/保留设备名/原始设备/受保护系统路径。
    /// <para>只用于结构化写入/编辑/删除目标路径（如 \\.\PhysicalDrive0、nul、/dev/sda、C:\Windows\...）。</para>
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> RejectPlatformPath(WriteDefenseContext ctx, CancellationToken ct) {
        var finding = _platformGuardNode.EvaluatePath(ctx.OriginalPath);
        if (finding is null)
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = ToolDiagnostic.Create(
            finding.DiagnosticCode,
            finding.Message,
            [
                new DiagnosticDetail("filePath", ctx.OriginalPath),
                new DiagnosticDetail("platform", finding.Platform.ToDisplayName()),
                new DiagnosticDetail("rule", finding.RuleId),
            ],
            finding.Suggestions.ToArray());
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 沙箱路径解析 — 委托 SandboxGuardNode，越界构建拒绝诊断。
    /// 解析结果写入 ctx.ResolvedPath 供后续步骤使用。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public async ValueTask<ToolResult?> ResolveSandboxAsync(WriteDefenseContext ctx, CancellationToken ct) {
        try {
            ctx.ResolvedPath = await _sandboxNode.ResolvePathAsync(ctx.OriginalPath, ct).ConfigureAwait(false);
            return null;
        } catch (UnauthorizedAccessException ex) {
            var diag = ToolDiagnostic.Create(
                "SandboxViolation",
                $"路径越出沙箱范围: {ex.Message}",
                [new DiagnosticDetail("filePath", ctx.OriginalPath), new DiagnosticDetail("reason", "OutsideSandbox")],
                ["使用沙箱范围内的路径。"]);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
    }

    /// <summary>
    /// 蜂群写边界守卫 — 当前代理为蜜蜂时，按 worktree/工作区根归一化目标路径，
    /// 落在 <c>forbidden_paths</c> 或不在 <c>allowed_paths</c> 内即拒绝（DSG080）。
    /// 非蜜蜂或总开关关闭时直接放行。
    /// </summary>
    /// <param name="ctx">写入防御上下文（需已执行 resolve-sandbox）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> GuardSwarmBoundary(WriteDefenseContext ctx, CancellationToken ct) {
        if (!JccFeatureFlags.SwarmFormationEnabled)
            return ValueTask.FromResult<ToolResult?>(null);
        var sub = JoinCode.Abstractions.Interfaces.SubAgentContext.Current;
        var swarm = sub?.SwarmContext;
        if (swarm is null)
            return ValueTask.FromResult<ToolResult?>(null);

        var root = sub?.WorktreePath ?? sub?.CwdOverride ?? _fs.GetCurrentDirectory();
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(ctx.ResolvedPath)).Replace('\\', '/');
        var escaped = relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative);
        var allowed = swarm.Boundaries.AllowedPaths;
        var forbidden = swarm.Boundaries.ForbiddenPaths;
        if (!escaped && JoinCode.Abstractions.Models.Goal.SwarmPathMatcher.IsPathAllowed(relative, allowed, forbidden))
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = ToolDiagnostic.Create(
            "SwarmBoundaryDenied",
            $"[BOUNDARY_DENIED] 写入路径越出蜂群节点边界: {relative}（allowed_paths={string.Join(",", allowed)}; forbidden_paths={string.Join(",", forbidden)}）。不要重试或绕过，请把该未完成项与原因写入最终结果，由蜂群汇总 DeferredScopeReport 回抛主代理。",
            [
                new DiagnosticDetail("path", relative),
                new DiagnosticDetail("swarmId", swarm.SwarmId.Value),
                new DiagnosticDetail("nodeId", swarm.NodeId),
                new DiagnosticDetail("allowedPaths", string.Join(",", allowed)),
                new DiagnosticDetail("forbiddenPaths", string.Join(",", forbidden)),
            ],
            ["仅修改 allowed_paths 内的文件。", "遇拒绝不要重试或绕过，在最终结果报告未完成项。"]);
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 团队密钥检测 — 委托 SecretGuardNode，检测到密钥构建拒绝诊断。
    /// ctx.ContentToCheck 为 null 时跳过（如纯删除行不引入新内容）。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> CheckTeamMemSecrets(WriteDefenseContext ctx, CancellationToken ct) {
        if (!_secretGuard.TryGetSecretViolation(ctx.ResolvedPath, ctx.ContentToCheck, out var secretError))
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildTeamMemSecretRejectedDiagnostic(secretError);
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 元记忆写入防绕过 — 固定预算元记忆文件（<c>.jcc/MEMORY.md</c>）只允许 <c>memory_meta_write</c> 整篇覆盖，
    /// 通用 file_write / file_edit / 补丁类工具一律拒绝（开关：MetaMemory + MetaMemoryWriteGuard）。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；非元记忆路径或开关关闭时返回 null</returns>
    public ValueTask<ToolResult?> GuardMetaMemory(WriteDefenseContext ctx, CancellationToken ct) {
        if (!JccFeatureFlags.MetaMemoryEnabled || !JccFeatureFlags.MetaMemoryWriteGuardEnabled)
            return ValueTask.FromResult<ToolResult?>(null);

        var workingDirectory = _fs.GetCurrentDirectory();
        var topicLayers = JccFeatureFlags.MetaMemoryTopicLayersEnabled;
        var guarded = topicLayers
            ? MetaMemoryContract.IsGuardedMetaMemoryPath(ctx.ResolvedPath, workingDirectory)
            : MetaMemoryContract.IsMetaMemoryPath(ctx.ResolvedPath, workingDirectory);
        if (!guarded)
            return ValueTask.FromResult<ToolResult?>(null);

        var maxChars = MetaMemoryContract.GetMaxChars();
        string message;
        string[] suggestions;
        if (topicLayers) {
            var relPath = Path.GetRelativePath(workingDirectory, ctx.ResolvedPath).Replace('\\', '/');
            if (MetaMemoryContract.IsMetaMemoryPath(ctx.ResolvedPath, workingDirectory)) {
                message = $"主题分层已启用：旧扁平元记忆文件 {relPath} 不再接受通用文件工具写入；请改用 {MemoryToolNameEnumConstants.MemoryTopicWrite} 写入主题（.jcc/memory/<slug>.md，索引自动重建，硬上限 {maxChars} 字符）。";
                suggestions = [$"调用 {MemoryToolNameEnumConstants.MemoryTopicWrite} 传入 slug/title/summary/content。"];
            } else {
                message = $"项目记忆文件 {relPath} 只能通过 {MemoryToolNameEnumConstants.MemoryTopicWrite}（写主题并重建索引）或 {MemoryToolNameEnumConstants.MemoryTopicArchive}（归档）维护；通用文件工具禁止改写 .jcc/memory/ 下的记忆文件（索引硬上限 {maxChars} 字符）。";
                suggestions = [$"用 {MemoryToolNameEnumConstants.MemoryTopicWrite} 更新主题，或用 {MemoryToolNameEnumConstants.MemoryTopicArchive} 归档。"];
            }
        } else {
            var displayPath = MetaMemoryContract.GetDisplayPath();
            var writeTool = MemoryToolNameEnumConstants.MemoryMetaWrite;
            message = $"元记忆文件 {displayPath} 只能通过 {writeTool} 工具整篇覆盖写入（固定预算 {maxChars} 字符，超限拒绝）；通用文件工具禁止改写该路径。";
            suggestions = [$"调用 {writeTool} 并传入完整替换内容（Unicode ≤ {maxChars} 字符）。"];
        }
        var diag = ToolDiagnostic.Create(
            "MetaMemoryWriteRejected",
            message,
            [new DiagnosticDetail("filePath", ctx.ResolvedPath), new DiagnosticDetail("reason", "MetaMemoryWriteGuard")],
            suggestions);

        RecordFileMetrics(ctx.Operation, FileOperationResult.Rejected);
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 写前读校验 — 委托 FileStateGuardNode，未读构建拒绝诊断。
    /// CLI 无状态模式下跳过校验。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> RequireReadBeforeWrite(WriteDefenseContext ctx, CancellationToken ct) {
        if (_stateNode.HasBeenRead(ctx.ResolvedPath))
            return ValueTask.FromResult<ToolResult?>(null);

        RecordFileMetrics(ctx.Operation, FileOperationResult.Rejected);
        var diag = BuildFileNotReadBeforeWriteDiagnostic();
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 脏写保护 — 委托 FileStateGuardNode，检测到外部修改构建拒绝诊断。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public async ValueTask<ToolResult?> GuardStaleWriteAsync(WriteDefenseContext ctx, CancellationToken ct) {
        var stale = await _stateNode.CheckStaleWriteAsync(ctx.ResolvedPath, ct).ConfigureAwait(false);
        if (stale is null)
            return null;

        RecordFileMetrics(ctx.Operation, FileOperationResult.Stale);
        // DSG072：脏写（已读后被外部修改）上报运行时事件；未读不报，避免噪声
        if (!stale.IsNotRead)
            EnvironmentEventRouter.Default.ReportFileStaleWrite(ctx.ResolvedPath, stale.LastWriteMs, stale.ReadTimestampMs);
        // IsNotRead: 无读记录（LRU 淘汰）用"未读"诊断；否则用"脏写"诊断
        var diag = stale.IsNotRead
            ? BuildFileNotReadBeforeWriteDiagnostic()
            : BuildFileModifiedSinceReadDiagnostic(ctx.OperationLabel, ctx.ResolvedPath, stale.LastWriteMs, stale.ReadTimestampMs);
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    /// <summary>
    /// 写前备份 — 委托 FileBackupNode。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public async ValueTask<ToolResult?> BackupBeforeWriteAsync(WriteDefenseContext ctx, CancellationToken ct) {
        await _backupNode.BackupAsync(ctx.ResolvedPath, ct).ConfigureAwait(false);
        return null;
    }

    // ════════════════════════════════════════════════════════════════════
    //  FileEdit 独有防御步骤（按需进链）
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Notebook 文件编辑拒绝 — .ipynb 文件必须用 NotebookEdit 工具编辑。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> RejectNotebookEdit(WriteDefenseContext ctx, CancellationToken ct) {
        if (!PathGuardNode.IsNotebookPath(ctx.ResolvedPath))
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildNotebookEditRejectedDiagnostic();
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// old_string 与 new_string 相同拒绝 — 无变化无需编辑。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> RejectIdenticalStrings(WriteDefenseContext ctx, CancellationToken ct) {
        if (ctx.OldString is null || ctx.NewString is null || ctx.OldString != ctx.NewString)
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildIdenticalStringsDiagnostic();
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// settings 文件编辑校验 — 委托 FormatValidatorNode。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public async ValueTask<ToolResult?> ValidateSettingsEditAsync(WriteDefenseContext ctx, CancellationToken ct) {
        if (ctx.OldString is null || ctx.NewString is null)
            return null; // 非 FileEdit 工具无 old/new_string，跳过

        var settingsError = await _validatorNode.ValidateSettingsEditAsync(
            ctx.ResolvedPath, ctx.OldString, ctx.NewString, ctx.ReplaceAll, ct).ConfigureAwait(false);
        if (settingsError is null)
            return null;

        RecordFileMetrics(ctx.Operation, FileOperationResult.Rejected);
        var diag = BuildSettingsEditRejectedDiagnostic(settingsError);
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    /// <summary>
    /// keyword-sections.yml 编辑权限校验 — 委托 FormatValidatorNode。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> ValidateKeywordSectionsEdit(WriteDefenseContext ctx, CancellationToken ct) {
        if (!_validatorNode.TryGetKeywordSectionsEditViolation(ctx.ResolvedPath, out _))
            return ValueTask.FromResult<ToolResult?>(null);

        RecordFileMetrics(ctx.Operation, FileOperationResult.Rejected);
        var diag = BuildKeywordSectionsEditRejectedDiagnostic();
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// doctor Agent 编辑路径校验 — 委托 FormatValidatorNode。
    /// </summary>
    /// <param name="ctx">写入防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> ValidateDoctorAgentEdit(WriteDefenseContext ctx, CancellationToken ct) {
        if (!_validatorNode.TryGetDoctorAgentEditViolation(ctx.ResolvedPath, out _))
            return ValueTask.FromResult<ToolResult?>(null);

        RecordFileMetrics(ctx.Operation, FileOperationResult.Rejected);
        var diag = BuildDoctorAgentEditRejectedDiagnostic();
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    // ════════════════════════════════════════════════════════════════════
    //  写入后统一通知 — 委托 WriteNotifyNode
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 写入后统一通知 — 委托 WriteNotifyNode。
    /// 所有写入/编辑类工具在成功完成 I/O 后调用此方法。
    /// </summary>
    /// <param name="filePath">写入的文件路径（沙箱解析后）</param>
    /// <param name="content">写入内容（null 时由 LspFileSync 从磁盘读取）</param>
    /// <param name="operation">操作标签（"write"/"edit" 等）</param>
    /// <param name="opType">操作类型（遥测用）</param>
    public void NotifyWriteComplete(string filePath, string? content, string operation, FileOperationType opType)
        => _notifyNode.NotifyWriteComplete(filePath, content, operation, opType);

    // ════════════════════════════════════════════════════════════════════
    //  私有辅助
    // ════════════════════════════════════════════════════════════════════

    private void RecordFileMetrics(FileOperationType operation, FileOperationResult result)
        => ToolTelemetryHelper.RecordToolCount(_telemetryService, "file.operation.count",
            new Dictionary<string, string> { ["operation"] = operation.ToValue(), ["result"] = result.ToValue() });
}