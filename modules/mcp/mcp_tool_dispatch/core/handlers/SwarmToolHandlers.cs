namespace McpToolDispatch;

/// <summary>
/// 蜂群控制工具处理器 — 7 个 <c>swarm_*</c> 工具全部只投递 <see cref="ISwarmService"/> 邮箱并立即返回，
/// 不等待蜂群执行完成（DSG080）；仅主代理可用，总开关关闭或蜜蜂调用一律 fail-closed。
/// </summary>
[McpToolDispatch(ToolCategory.Goal)]
public sealed class SwarmToolHandlers {
    private readonly ISwarmService _swarmService;

    /// <summary>初始化蜂群工具处理器。</summary>
    /// <param name="swarmService">蜂群服务。</param>
    public SwarmToolHandlers(ISwarmService swarmService) {
        _swarmService = swarmService ?? throw new ArgumentNullException(nameof(swarmService));
    }

    /// <summary>提交单个蜂群 — 主代理直接给出 nodes DAG，非阻塞返回 swarm_id。</summary>
    [McpTool(SystemToolNameEnumConstants.SwarmSpawn,
        "Submit one swarm (non-blocking). You provide the complete 1-6 node DAG in nodes[] (id, objective, verification, depends_on, optional variant/model/allowed_paths); the swarm performs deterministic DAG validation and returns swarm_id immediately. Boundaries must include allowed_paths for write (code) bees. Do not poll or await completion; terminal events arrive asynchronously. Shadow mode only validates and persists without spawning.",
        "goal")]
    public async Task<ToolResult> SpawnSwarmAsync(
        [McpToolParameter("Batch number; swarms in the same batch must have disjoint allowed_paths", Required = false)] int batch = 1,
        [McpToolParameter("Independently verifiable scope items for this swarm (non-empty)", Required = true)] string[]? scope_items = null,
        [McpToolParameter("Write boundaries object: {allowed_paths:[...], forbidden_paths:[...], project?, docs?}", Required = true)] Dictionary<string, JsonElement>? boundaries = null,
        [McpToolParameter("Per-item verifiable acceptance items (at least 1)", Required = true)] string[]? acceptance_items = null,
        [McpToolParameter("Explicitly out-of-scope items", Required = false)] string[]? out_of_scope = null,
        [McpToolParameter("Global constraints", Required = false)] string[]? constraints = null,
        [McpToolParameter("Previous swarm ids/batch artifacts this swarm depends on", Required = false)] string[]? depends_on = null,
        [McpToolParameter("Default model for the swarm (optional)", Required = false)] string? model = null,
        [McpToolParameter("Default executor variant: code/search/explore/verification (default code)", Required = false)] string? variant = null,
        [McpToolParameter("1-6 bee nodes given by you: [{id, objective, verification, depends_on?, variant?, model?, allowed_paths?, constraints?}]", Required = true)] List<SwarmNodeInput>? nodes = null,
        CancellationToken cancellationToken = default) {
        if (Guard("swarm_spawn") is { } denied) return denied;
        var spec = new AtomicTaskSpec {
            Batch = batch,
            ScopeItems = [.. scope_items ?? []],
            Boundaries = ParseBoundaries(boundaries),
            AcceptanceItems = [.. acceptance_items ?? []],
            OutOfScope = [.. out_of_scope ?? []],
            Constraints = [.. constraints ?? []],
            DependsOn = [.. depends_on ?? []],
            Model = NullIfBlank(model),
            Variant = NullIfBlank(variant),
            Nodes = ToNodes(nodes)
        };
        var result = await _swarmService.SubmitAsync(spec, CurrentSessionId(), cancellationToken).ConfigureAwait(false);
        return FormatSubmit(result);
    }

    /// <summary>按批提交多个蜂群 — 同批 allowed_paths 相交会整批拒绝。</summary>
    [McpTool(SystemToolNameEnumConstants.SwarmBatch,
        "Submit multiple swarms as one batch (non-blocking). Each spec has the same shape as swarm_spawn: batch, scope_items, boundaries, acceptance_items, out_of_scope, constraints, depends_on, model, variant, nodes. Swarms in the same batch with overlapping allowed_paths are rejected together. Returns per-swarm accepted/swarm_id/state immediately; terminal events arrive asynchronously.",
        "goal")]
    public async Task<ToolResult> BatchSwarmsAsync(
        [McpToolParameter("Swarms to submit; each item: {batch, scope_items, boundaries, acceptance_items, out_of_scope?, constraints?, depends_on?, model?, variant?, nodes[]}", Required = true)] List<SwarmSpecInput>? specs = null,
        CancellationToken cancellationToken = default) {
        if (Guard("swarm_batch") is { } denied) return denied;
        if (specs is null || specs.Count == 0)
            return Error("specs 不能为空：swarm_batch 至少提供 1 个 AtomicTaskSpec。");
        var converted = specs.Select(ToSpec).ToList();
        var results = await _swarmService.SubmitBatchAsync(converted, CurrentSessionId(), cancellationToken).ConfigureAwait(false);
        var text = new StringBuilder();
        text.AppendLine($"accepted_count={results.Count(r => r.Accepted)}/{results.Count}");
        for (var i = 0; i < results.Count; i++) {
            var r = results[i];
            text.AppendLine($"- [{i}] accepted={Bool(r.Accepted)} swarm_id={r.SwarmId.Value} state={r.State} shadow={Bool(r.Shadow)} message={r.Message}");
        }
        return results.Any(r => r.Accepted)
            ? ToolResultBuilder.Success().WithText(text.ToString().TrimEnd()).Build()
            : ToolResultBuilder.Error().WithText(text.ToString().TrimEnd()).Build();
    }

    /// <summary>列出当前会话的蜂群记录。</summary>
    [McpTool(SystemToolNameEnumConstants.SwarmList,
        "List swarm records for the current session with state, batch, shadow flag and node progress. Read-only; use swarm_status for full node details and swarm_wait to pump events.",
        "goal")]
    public async Task<ToolResult> ListSwarmsAsync(CancellationToken cancellationToken = default) {
        if (Guard("swarm_list") is { } denied) return denied;
        var records = await _swarmService.ListAsync(CurrentSessionId(), cancellationToken).ConfigureAwait(false);
        if (records.Count == 0) return ToolResultBuilder.Success().WithText("No swarm records in current session.").Build();
        var text = new StringBuilder();
        text.AppendLine($"swarms={records.Count}");
        foreach (var record in records) {
            var active = record.Nodes.Where(n => n.Status != SwarmBeeState.Replaced).ToList();
            var done = active.Count(n => n.Status == SwarmBeeState.Completed);
            text.AppendLine($"- swarm_id={record.SwarmId.Value} batch={record.Batch} state={record.State} shadow={Bool(record.Shadow)} nodes={done}/{active.Count} changed_files={record.ChangedFiles.Count}");
        }
        return ToolResultBuilder.Success().WithText(text.ToString().TrimEnd()).Build();
    }

    /// <summary>查询单个蜂群状态与节点明细。</summary>
    [McpTool(SystemToolNameEnumConstants.SwarmStatus,
        "Get one swarm's status with nodes (status, variant, agent_id, error, changed_files) and deferred report if any. Read-only; never invent swarm_id or node ids.",
        "goal")]
    public async Task<ToolResult> SwarmStatusAsync(
        [McpToolParameter("Swarm id returned by swarm_spawn/swarm_batch", Required = true)] string swarm_id,
        CancellationToken cancellationToken = default) {
        if (Guard("swarm_status") is { } denied) return denied;
        if (!SwarmId.TryParse(swarm_id, out var swarmId))
            return Error("swarm_id 不能为空；先用 swarm_list 核对 swarm_id。");
        var record = await _swarmService.GetAsync(swarmId, cancellationToken).ConfigureAwait(false);
        if (record is null) return Error($"未找到蜂群 {swarmId.Value}；先用 swarm_list 核对 swarm_id。");
        return ToolResultBuilder.Success().WithText(FormatRecord(record)).Build();
    }

    /// <summary>单泵等待蜂群事件（有界返回）。</summary>
    [McpTool(SystemToolNameEnumConstants.SwarmWait,
        "Pump pending swarm events once with a bounded timeout (max 30000 ms); returns events or pending=true. Optionally filter events by bee (node id). Does not block until completion; do not poll in a loop.",
        "goal")]
    public async Task<ToolResult> WaitSwarmAsync(
        [McpToolParameter("Swarm id to filter (optional)", Required = false)] string? swarm_id = null,
        [McpToolParameter("Bee node id to filter events (optional)", Required = false)] string? bee = null,
        [McpToolParameter("Max wait milliseconds, 0-30000 (default 0)", Required = false)] int timeout_ms = 0,
        CancellationToken cancellationToken = default) {
        if (Guard("swarm_wait") is { } denied) return denied;
        IReadOnlyList<SwarmId>? filter = null;
        if (!string.IsNullOrWhiteSpace(swarm_id)) {
            if (!SwarmId.TryParse(swarm_id, out var parsed))
                return Error("swarm_id 非法；先用 swarm_list 核对 swarm_id。");
            filter = [parsed];
        }
        BeeNodeId? beeNodeId = string.IsNullOrWhiteSpace(bee) ? null : BeeNodeId.From(bee);
        var result = await _swarmService.WaitAsync(CurrentSessionId(), filter, timeout_ms, cancellationToken, beeNodeId).ConfigureAwait(false);
        var events = result.Events;
        var text = new StringBuilder();
        text.AppendLine($"pending={Bool(result.Pending)} events={events.Count}");
        foreach (var ev in events) {
            var report = ev.Report is null
                ? string.Empty
                : $" report(deferred={ev.Report.DeferredItems.Count},reason={Truncate(ev.Report.Reason, 200)})";
            text.AppendLine($"- seq={ev.Sequence} kind={ev.Kind} swarm_id={ev.SwarmId.Value} node={ev.NodeId?.Value ?? "-"} summary={Truncate(ev.Summary, 300)}{report}");
        }
        return ToolResultBuilder.Success().WithText(text.ToString().TrimEnd()).Build();
    }

    /// <summary>控制蜂群节点（status/stop/restart/block/unblock/interrupt/replace）。</summary>
    [McpTool(SystemToolNameEnumConstants.SwarmControl,
        "Control bees of one swarm (non-blocking mailbox call). Actions: status/stop/restart/block/unblock/interrupt/replace/deliver_verification. Select nodes by node_ids, or all=true with optional except=[...]. Use interrupt to fetch partial output of an off-track bee, then replace to spawn a new bee in the same boundary (injecting failure reason and previous snapshot). Use deliver_verification with output/success/commands to feed main-agent build/test results back to running verification bees (or omit node_ids to target all verification bees). Read return status first; never invent node ids.",
        "goal")]
    public async Task<ToolResult> ControlSwarmAsync(
        [McpToolParameter("Target swarm id", Required = true)] string swarm_id,
        [McpToolParameter("Control action", Required = true, EnumValues = new[] { "status", "stop", "restart", "block", "unblock", "interrupt", "replace", "deliver_verification" })] string action,
        [McpToolParameter("Node ids to act on", Required = false)] string[]? node_ids = null,
        [McpToolParameter("Select all nodes", Required = false)] bool all = false,
        [McpToolParameter("Node ids excluded when all=true", Required = false)] string[]? except = null,
        [McpToolParameter("Reason for stop/restart/block/interrupt/replace", Required = false)] string? reason = null,
        [McpToolParameter("Main-agent build/test output for deliver_verification", Required = false)] string? output = null,
        [McpToolParameter("Whether build/test succeeded for deliver_verification", Required = false)] bool success = true,
        [McpToolParameter("Commands executed by main agent for deliver_verification", Required = false)] string? commands = null,
        CancellationToken cancellationToken = default) {
        if (Guard("swarm_control") is { } denied) return denied;
        if (!SwarmId.TryParse(swarm_id, out var swarmId))
            return Error("swarm_id 不能为空；先用 swarm_list 核对 swarm_id。");
        var result = await _swarmService.ControlAsync(swarmId, new SwarmControlRequest {
            Action = action,
            NodeIds = [.. node_ids ?? []],
            All = all,
            Except = [.. except ?? []],
            Reason = reason,
            Output = output,
            Success = success,
            Commands = commands
        }, cancellationToken).ConfigureAwait(false);
        var affected = result.AffectedNodeIds.Count > 0 ? $" affected={string.Join(",", result.AffectedNodeIds)}" : string.Empty;
        return result.Success
            ? ToolResultBuilder.Success().WithText($"success=true{affected} message={result.Message}").Build()
            : ToolResultBuilder.Error().WithText($"success=false{affected} message={result.Message}").Build();
    }

    /// <summary>标记删除蜂群并后台取消、回收 worktree、归档。</summary>
    [McpTool(SystemToolNameEnumConstants.SwarmDelete,
        "Delete/stop a swarm (non-blocking): marks Deleting, cancels bees in background, reclaims worktrees and archives. Other swarms in the same batch are unaffected.",
        "goal")]
    public async Task<ToolResult> DeleteSwarmAsync(
        [McpToolParameter("Swarm id to delete", Required = true)] string swarm_id,
        CancellationToken cancellationToken = default) {
        if (Guard("swarm_delete") is { } denied) return denied;
        if (!SwarmId.TryParse(swarm_id, out var swarmId))
            return Error("swarm_id 不能为空；先用 swarm_list 核对 swarm_id。");
        var deleted = await _swarmService.DeleteAsync(swarmId, cancellationToken).ConfigureAwait(false);
        return deleted
            ? ToolResultBuilder.Success().WithText($"deleted=true swarm_id={swarmId.Value}").Build()
            : ToolResultBuilder.Error().WithText($"deleted=false swarm_id={swarmId.Value}：未找到或无法删除该蜂群。").Build();
    }

    private ToolResult? Guard(string toolName) {
        if (!JccFeatureFlags.SwarmFormationEnabled)
            return Error($"[SWARM_DISABLED] 蜂群编队总开关 SwarmFormation 未开启，工具 {toolName} fail-closed。");
        if (JccFeatureFlags.SwarmFormationRoleIsolationEnabled && SubAgentContext.Current?.IsSwarmBee == true)
            return Error($"[TOOL_NOT_PERMITTED] tool={toolName} 仅主代理可用，蜂群蜜蜂不得调用。");
        return null;
    }

    private static ToolResult FormatSubmit(SwarmSubmitResult result) {
        if (!result.Accepted)
            return Error($"[SWARM_REJECTED] accepted=false message={result.Message}");
        var text = new StringBuilder();
        text.AppendLine("accepted=true");
        text.AppendLine($"swarm_id={result.SwarmId.Value}");
        text.AppendLine($"state={result.State}");
        text.AppendLine($"shadow={Bool(result.Shadow)}");
        text.AppendLine($"message={result.Message}");
        if (result.Shadow) text.AppendLine("shadow_note=影子模式只校验并落记录，未启动蜜蜂；不要等待执行。");
        return ToolResultBuilder.Success().WithText(text.ToString().TrimEnd()).Build();
    }

    private static string FormatRecord(SwarmRecord record) {
        var text = new StringBuilder();
        text.AppendLine($"swarm_id={record.SwarmId.Value} batch={record.Batch} state={record.State} shadow={Bool(record.Shadow)}");
        text.AppendLine($"scope_items={string.Join("; ", record.Spec.ScopeItems)}");
        text.AppendLine($"acceptance_items={string.Join("; ", record.Spec.AcceptanceItems)}");
        text.AppendLine($"changed_files={string.Join(",", record.ChangedFiles)} verification_deliveries={record.VerificationDeliveries.Count}");
        foreach (var node in record.Nodes) {
            var error = string.IsNullOrWhiteSpace(node.Error) ? string.Empty : $" error={Truncate(node.Error, 200)}";
            var files = node.ChangedFiles.Count > 0 ? $" files={string.Join(",", node.ChangedFiles)}" : string.Empty;
            var output = string.IsNullOrWhiteSpace(node.Output) ? string.Empty : $" output={Truncate(node.Output, 200)}";
            text.AppendLine($"- node={node.NodeId} status={node.Status} variant={node.Variant} attempt={node.Attempt} agent={node.AgentId?.Value ?? "-"}{error}{files}{output}");
        }
        if (record.VerificationDeliveries.Count > 0) {
            var last = record.VerificationDeliveries[^1];
            text.AppendLine($"verification_delivery.latest=success={Bool(last.Success)} commands={last.Commands ?? "-"} output={Truncate(last.Output, 200)}");
        }
        if (record.Report is { } report) {
            text.AppendLine($"report.reason={Truncate(report.Reason, 300)}");
            text.AppendLine($"report.deferred={report.DeferredItems.Count} completed={report.CompletedItems.Count}");
            text.AppendLine($"report.boundary_suggestion={report.BoundarySuggestion}");
        }
        return text.ToString().TrimEnd();
    }

    private static AtomicTaskSpec ToSpec(SwarmSpecInput input) => new() {
        Batch = input.Batch,
        ScopeItems = [.. input.ScopeItems ?? []],
        Boundaries = ToBoundaries(input.Boundaries),
        AcceptanceItems = [.. input.AcceptanceItems ?? []],
        OutOfScope = [.. input.OutOfScope ?? []],
        Constraints = [.. input.Constraints ?? []],
        DependsOn = [.. input.DependsOn ?? []],
        Model = NullIfBlank(input.Model),
        Variant = NullIfBlank(input.Variant),
        Nodes = ToNodes(input.Nodes)
    };

    private static SwarmBoundaries ToBoundaries(SwarmBoundariesInput? input) => new() {
        AllowedPaths = [.. input?.AllowedPaths ?? []],
        ForbiddenPaths = [.. input?.ForbiddenPaths ?? []],
        Project = NullIfBlank(input?.Project),
        Docs = input?.Docs
    };

    private static SwarmBoundaries ParseBoundaries(Dictionary<string, JsonElement>? map) {
        if (map is null || map.Count == 0) return new SwarmBoundaries();
        var allowed = new List<string>();
        var forbidden = new List<string>();
        string? project = null;
        string? docs = null;
        foreach (var (key, value) in map) {
            switch (key) {
                case "allowed_paths":
                case "allowedPaths":
                    allowed.AddRange(ReadStringArray(value));
                    break;
                case "forbidden_paths":
                case "forbiddenPaths":
                    forbidden.AddRange(ReadStringArray(value));
                    break;
                case "project":
                    project = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                    break;
                case "docs":
                    docs = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                    break;
            }
        }
        return new SwarmBoundaries { AllowedPaths = allowed, ForbiddenPaths = forbidden, Project = project, Docs = docs };
    }

    private static IEnumerable<string> ReadStringArray(JsonElement value) {
        if (value.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in value.EnumerateArray()) {
            var text = item.ValueKind == JsonValueKind.String ? item.GetString() : item.GetRawText();
            if (!string.IsNullOrWhiteSpace(text)) yield return text.Trim();
        }
    }

    private static List<BeeNodeSpec> ToNodes(List<SwarmNodeInput>? nodes) =>
        (nodes ?? []).Select(n => new BeeNodeSpec {
            Id = n.Id ?? string.Empty,
            Objective = n.Objective ?? string.Empty,
            Verification = n.Verification ?? string.Empty,
            DependsOn = [.. n.DependsOn ?? []],
            Variant = NullIfBlank(n.Variant),
            Model = NullIfBlank(n.Model),
            AllowedPaths = [.. n.AllowedPaths ?? []],
            Constraints = [.. n.Constraints ?? []]
        }).ToList();

    private static SessionId CurrentSessionId() =>
        SubAgentContext.Current?.SessionId ?? SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);

    private static string Bool(bool value) => value ? "true" : "false";

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string? text, int max) {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= max ? text : text[..max] + "…";
    }

    private static ToolResult Error(string message) => ToolResultBuilder.Error().WithText(message).Build();
}