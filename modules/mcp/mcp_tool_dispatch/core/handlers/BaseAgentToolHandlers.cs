namespace McpToolDispatch;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal sealed partial class BaseAgentToolJsonContext : JsonSerializerContext;

/// <summary>
/// 静态基础工具处理器（ADR 0267）— `exec` / `todo` / `compact_context` / `swarm` / `find_tools` 全部在宿主进程内运行；
/// 入参名与 <c>resources/tools/base.yaml</c> 逐项一致，协议 schema 取本类方法签名。
/// </summary>
[McpToolDispatch(ToolCategory.Context)]
public sealed class BaseAgentToolHandlers {
    private readonly IServiceProvider _services;

    /// <summary>初始化静态基础工具处理器。</summary>
    /// <param name="services">宿主服务提供者（按调用惰性解析宿主注册表/队列/蜂群，避免注册期循环依赖）。</param>
    public BaseAgentToolHandlers(IServiceProvider services) {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    /// <summary>宿主内执行器：只调度 in_process 工具与宿主代理的外部 MCP 工具，拒绝独立进程工具。</summary>
    /// <param name="tool">宿主内工具 id 或 mcp__server__tool。</param>
    /// <param name="args">JSON 对象字符串，默认 {}。</param>
    /// <param name="ct">取消令牌。</param>
    [McpTool("exec", "Host-only executor: run an in_process host tool or a host-proxied external MCP tool by id. Never spawns a new process and rejects process-placement tools (use bash for those).", "host")]
    public async Task<ToolResult> ExecAsync(
        [McpToolParameter("In-process host tool id or external MCP tool name (mcp__server__tool)", Required = true)] string tool,
        [McpToolParameter("JSON object string passed as tool arguments (default {})", Required = false)] string? args = null,
        CancellationToken ct = default) {
        var toolId = (tool ?? string.Empty).Trim();
        if (toolId.Length == 0)
            return Error("tool 不能为空：请用 exec --tool <id> --args '<json>'。");
        if (string.Equals(toolId, "exec", StringComparison.Ordinal))
            return Error("exec 不能递归调用自身。");
        var registry = _services.GetService<IMcpToolRegistry>();
        if (registry is null)
            return Error("宿主 MCP 工具注册表不可用，exec 拒绝执行（fail-closed）。");

        var isMcp = toolId.StartsWith("mcp__", StringComparison.OrdinalIgnoreCase);
        if (!isMcp) {
            var denyReason = await ValidateHostExecTargetAsync(toolId, registry, ct).ConfigureAwait(false);
            if (denyReason is not null) return Error(denyReason);
        }

        var parsed = ParseArgs(args);
        if (parsed.Error is not null) return Error(parsed.Error);
        if (!ToolName.TryParse(toolId, out var toolName) || !await registry.ContainsToolAsync(toolName, ct).ConfigureAwait(false))
            return Error(isMcp
                ? $"外部 MCP 工具 '{toolId}' 当前未在宿主注册（可能尚未发现或已掉线）；用 find_tools --kind mcp 查看当前可用工具。"
                : $"宿主寄存器中没有工具 '{toolId}'。");
        return await registry.ExecuteToolAsync(toolName, parsed.Arguments, ct).ConfigureAwait(false);
    }

    /// <summary>按关键词查找工具并给出稳定调用语法（基础/独立进程/宿主内/门控/外部 MCP）。</summary>
    /// <param name="query">关键词；空串列出全部（受 limit 限制）。</param>
    /// <param name="kind">过滤类型 all/in_process/process/mcp/gated。</param>
    /// <param name="limit">最多返回条数。</param>
    /// <param name="ct">取消令牌。</param>
    [McpTool("find_tools", "Search available tools (base, process groups, in-process host tools, gated tools, external MCP tools). Returns placement, state_scope and exact call syntax.", "host")]
    public async Task<ToolResult> FindToolsAsync(
        [McpToolParameter("Keyword matched against id, summary, group and description; empty lists all up to limit", Required = true)] string query,
        [McpToolParameter("Filter: all, in_process, process, mcp, gated (default all)", Required = false)] string? kind = "all",
        [McpToolParameter("Maximum results (1-50, default 20)", Required = false)] int limit = 20,
        CancellationToken ct = default) {
        var keyword = (query ?? string.Empty).Trim();
        var filter = (kind ?? "all").Trim().ToLowerInvariant();
        if (filter is not ("all" or "in_process" or "process" or "mcp" or "gated"))
            return Error("kind 只能是 all / in_process / process / mcp / gated。");
        var manifest = ToolExposureManifest.LoadDefault();
        var registry = _services.GetService<IMcpToolRegistry>();
        var entries = new Dictionary<string, ToolSearchEntry>(StringComparer.Ordinal);
        foreach (var spec in manifest.Tools.Values) {
            var baseTool = BaseToolRegistry.LoadDefault().Get(spec.Id);
            var summary = baseTool?.Summary ?? spec.Summary ?? string.Empty;
            var searchText = $"{spec.Id} {spec.GroupId} {summary}".ToLowerInvariant();
            entries[spec.Id] = new ToolSearchEntry(spec.Id, spec.Placement, spec.StateScope, spec.GroupId ?? "primary",
                spec.Gate != ToolExposureGate.Always, summary, CallSyntax(spec), searchText);
        }
        foreach (var spec in manifest.DynamicTools)
            entries[spec.Id] = new ToolSearchEntry(spec.Id, spec.Placement, spec.StateScope, "dynamic",
                true, spec.Summary ?? string.Empty, CallSyntax(spec), $"{spec.Id} dynamic {spec.Summary}".ToLowerInvariant());
        if (registry is not null) {
            foreach (var name in await registry.GetAllToolsAsync(ct).ConfigureAwait(false)) {
                var toolKey = name.Key.Value;
                if (!toolKey.StartsWith("mcp__", StringComparison.OrdinalIgnoreCase) || entries.ContainsKey(toolKey)) continue;
                var desc = name.Value.Description ?? string.Empty;
                entries[toolKey] = new ToolSearchEntry(toolKey, ToolPlacement.Mcp, ToolStateScope.External, "mcp",
                    false, desc, $"exec --tool {toolKey} --args '{{...}}'", $"{toolKey} mcp {desc}".ToLowerInvariant());
            }
        }
        var matched = entries.Values
            .Where(entry => keyword.Length == 0 || entry.SearchText.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .Where(entry => filter switch {
                "in_process" => entry.Placement == ToolPlacement.InProcess,
                "process" => entry.Placement == ToolPlacement.Process,
                "mcp" => entry.Placement == ToolPlacement.Mcp,
                "gated" => entry.Gated,
                _ => true
            })
            .OrderBy(entry => entry.Id, StringComparer.Ordinal)
            .Take(Math.Clamp(limit, 1, 50))
            .ToArray();
        if (matched.Length == 0)
            return ToolResultBuilder.Success().WithText($"未找到匹配工具（query='{keyword}', kind={filter}）。").Build();
        var sb = new StringBuilder();
        sb.AppendLine($"tools={matched.Length} query='{keyword}' kind={filter}");
        foreach (var entry in matched) {
            sb.Append("- ").Append(entry.Id).Append(" [").Append(PlacementText(entry.Placement)).Append('/').Append(ScopeText(entry.StateScope)).Append("] (")
                .Append(entry.GroupId).Append(')');
            if (entry.Gated) sb.Append(" [gated:").Append(ToolExposureAccess.IsAvailableNow(entry.Id) ? "available" : "closed").Append(']');
            if (!string.IsNullOrWhiteSpace(entry.Summary)) sb.Append(" — ").Append(Truncate(entry.Summary, 160));
            sb.AppendLine();
            sb.Append("  call: ").AppendLine(entry.CallSyntax);
        }
        return ToolResultBuilder.Success().WithText(sb.ToString().TrimEnd()).Build();
    }

    /// <summary>读写当前会话 TODO 表（宿主 ITodoService，不启动新进程）。</summary>
    /// <param name="action">write 或 list；省略时提供 todos 即 write，否则 list。</param>
    /// <param name="todos">TODO 项列表（write 使用）。</param>
    /// <param name="status">list 按状态过滤。</param>
    /// <param name="priority">list 按优先级过滤。</param>
    /// <param name="include_completed">list 是否包含已完成项。</param>
    /// <param name="ct">取消令牌。</param>
    [McpTool("todo", "Read or write the current session todo list in the host process (action=write|list).", "host")]
    public async Task<ToolResult> TodoAsync(
        [McpToolParameter("write or list; omitted means write when todos is provided, otherwise list", Required = false)] string? action = null,
        [McpToolParameter("Todo items for write: [{id?, content, status: pending|in_progress|completed, activeForm, priority?, dependsOn?, ownedFiles?}]", Required = false)] List<TodoItemInput>? todos = null,
        [McpToolParameter("Filter by status for list", Required = false)] string? status = null,
        [McpToolParameter("Filter by priority for list", Required = false)] string? priority = null,
        [McpToolParameter("Include completed items for list (default false)", Required = false)] bool include_completed = false,
        CancellationToken ct = default) {
        var todoService = _services.GetService<ITodoService>();
        if (todoService is null) return Error("宿主 TODO 服务不可用。");
        var mode = string.IsNullOrWhiteSpace(action) ? (todos is { Count: > 0 } ? "write" : "list") : action.Trim().ToLowerInvariant();
        if (mode == "list") {
            var listed = await todoService.ListTodosAsync(status, priority, include_completed, ct).ConfigureAwait(false);
            if (!listed.Success) return Error(listed.ErrorMessage ?? "读取 TODO 失败");
            var sb = new StringBuilder();
            sb.AppendLine($"total={listed.TotalCount} pending={listed.PendingCount} completed={listed.CompletedCount}");
            foreach (var item in listed.Todos ?? [])
                sb.Append("- ").Append(item.Id).Append(" [").Append(item.Status).Append('/').Append(item.Priority).Append("] ").AppendLine(item.Content);
            return ToolResultBuilder.Success().WithText(sb.ToString().TrimEnd()).Build();
        }
        if (mode != "write") return Error("action 只能是 write 或 list。");
        if (todos is not { Count: > 0 }) return Error("write 需要提供非空 todos 列表。");
        var inputs = todos.Select(item => item with {
            Id = string.IsNullOrWhiteSpace(item.Id) ? $"todo_{Guid.NewGuid():N}" : item.Id,
            Priority = string.IsNullOrWhiteSpace(item.Priority) ? "medium" : item.Priority
        }).ToList();
        var written = await todoService.WriteTodosAsync(inputs, ct).ConfigureAwait(false);
        if (!written.Success) return Error(written.ErrorMessage ?? "写入 TODO 失败");
        var allDone = inputs.All(item => string.Equals(item.Status, "completed", StringComparison.OrdinalIgnoreCase));
        if (allDone) await todoService.ClearTodosAsync(ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText(allDone
            ? "Todos written and all completed; list cleared."
            : $"Todos written: total={inputs.Count}, in_progress={inputs.Count(item => string.Equals(item.Status, "in_progress", StringComparison.OrdinalIgnoreCase))}.").Build();
    }

    /// <summary>主动请求压缩当前会话上下文（入队，回合末执行，不改写正在进行的工具调用历史）。</summary>
    /// <param name="instructions">可选压缩摘要指令。</param>
    /// <param name="ct">取消令牌。</param>
    [McpTool("compact_context", "Request context compaction for the current session. Queued in the host queue and executed at turn end so the active tool-call history stays paired.", "host")]
    public async Task<ToolResult> CompactContextAsync(
        [McpToolParameter("Optional custom compaction instructions", Required = false)] string? instructions = null,
        CancellationToken ct = default) {
        var queue = _services.GetService<IAiSlashInvokeQueue>();
        if (queue is null) return Error("宿主 AI 斜杠队列不可用，无法请求上下文压缩。");
        var sessionId = SubAgentContext.Current?.SessionId ?? SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);
        var result = await queue.EnqueueAsync(sessionId, "compact", instructions ?? string.Empty, ct).ConfigureAwait(false);
        return result.Accepted
            ? ToolResultBuilder.Success().WithText($"compact_request={result.State} session={sessionId.Value} message={result.Message}").Build()
            : Error($"compact_request={result.State} message={result.Message}");
    }

    /// <summary>蜂群编排：提交/列出/查询/等待，操作宿主 ISwarmService。</summary>
    /// <param name="action">spawn/list/status/wait，默认 spawn。</param>
    /// <param name="swarm_id">status/wait 时的蜂群 id。</param>
    /// <param name="batch">spawn 批号。</param>
    /// <param name="scope_items">spawn 范围项。</param>
    /// <param name="boundaries">spawn 写边界对象。</param>
    /// <param name="acceptance_items">spawn 验收项。</param>
    /// <param name="out_of_scope">spawn 不做项。</param>
    /// <param name="constraints">spawn 约束。</param>
    /// <param name="depends_on">spawn 依赖的蜂群 id。</param>
    /// <param name="model">spawn 默认模型。</param>
    /// <param name="variant">spawn 默认执行变体。</param>
    /// <param name="nodes">spawn 蜂群节点 DAG。</param>
    /// <param name="timeout_ms">wait 最大等待毫秒数。</param>
    /// <param name="ct">取消令牌。</param>
    [McpTool("swarm", "Host swarm orchestrator: action=spawn|list|status|wait against ISwarmService (non-blocking spawn, bounded wait).", "host")]
    public async Task<ToolResult> SwarmAsync(
        [McpToolParameter("spawn / list / status / wait (default spawn)", Required = false)] string? action = "spawn",
        [McpToolParameter("Swarm id for status/wait", Required = false)] string? swarm_id = null,
        [McpToolParameter("Batch number for spawn (default 1)", Required = false)] int batch = 1,
        [McpToolParameter("Scope items for spawn", Required = false)] string[]? scope_items = null,
        [McpToolParameter("Write boundaries object for spawn", Required = false)] Dictionary<string, JsonElement>? boundaries = null,
        [McpToolParameter("Acceptance items for spawn", Required = false)] string[]? acceptance_items = null,
        [McpToolParameter("Out-of-scope items for spawn", Required = false)] string[]? out_of_scope = null,
        [McpToolParameter("Constraints for spawn", Required = false)] string[]? constraints = null,
        [McpToolParameter("Previous swarm ids for spawn", Required = false)] string[]? depends_on = null,
        [McpToolParameter("Default model for spawn", Required = false)] string? model = null,
        [McpToolParameter("Default variant for spawn", Required = false)] string? variant = null,
        [McpToolParameter("Bee nodes DAG for spawn", Required = false)] List<SwarmNodeInput>? nodes = null,
        [McpToolParameter("Max wait milliseconds for wait (0-30000)", Required = false)] int timeout_ms = 0,
        CancellationToken ct = default) {
        var swarmService = _services.GetService<ISwarmService>();
        if (swarmService is null) return Error("宿主蜂群服务不可用。");
        var handlers = new SwarmToolHandlers(swarmService);
        var mode = (action ?? "spawn").Trim().ToLowerInvariant();
        return mode switch {
            "spawn" => await handlers.SpawnSwarmAsync(batch, scope_items, boundaries, acceptance_items, out_of_scope, constraints, depends_on, model, variant, nodes, ct).ConfigureAwait(false),
            "list" => await handlers.ListSwarmsAsync(ct).ConfigureAwait(false),
            "status" => await handlers.SwarmStatusAsync(swarm_id ?? string.Empty, ct).ConfigureAwait(false),
            "wait" => await handlers.WaitSwarmAsync(swarm_id, null, timeout_ms, ct).ConfigureAwait(false),
            _ => Error("action 只能是 spawn / list / status / wait。")
        };
    }

    private async Task<string?> ValidateHostExecTargetAsync(string toolId, IMcpToolRegistry registry, CancellationToken ct) {
        var spec = ToolExposureAccess.Find(ToolExposureManifest.LoadDefault(), toolId);
        if (spec is null) {
            if (!ToolName.TryParse(toolId, out var execToolName) || !await registry.ContainsToolAsync(execToolName, ct).ConfigureAwait(false))
                return $"未找到工具 '{toolId}'：先用 find_tools 查询工具 id 与调用方式。";
            return string.Equals(toolId, "bash", StringComparison.Ordinal)
                ? "bash 是独立进程/外执入口，不能用 exec 调用；请直接调用 bash 工具。"
                : $"工具 '{toolId}' 未在 tool_exposure.yaml 登记放置方式，exec 拒绝执行（fail-closed）。";
        }
        if (spec.Placement != ToolPlacement.InProcess) {
            var group = string.IsNullOrEmpty(spec.GroupId) ? "<组>" : spec.GroupId;
            var exe = spec.GroupId is { Length: > 0 } gid && gid != "primary" ? $"jcc-tool-{gid}" : "<独立 exe>";
            return $"工具 '{toolId}' 的 placement={PlacementText(spec.Placement)}（state_scope={ScopeText(spec.StateScope)}），exec 只调度 in_process/mcp；独立进程工具请用 bash 调用 {exe} {toolId}（分组 {group}）。";
        }
        return ToolExposureAccess.IsAvailableNow(toolId)
            ? null
            : $"工具 '{toolId}' 是门控工具，当前门控未打开或窗口已过期；请等待触发公告后再执行。";
    }

    private static (Dictionary<string, JsonElement> Arguments, string? Error) ParseArgs(string? args) {
        if (string.IsNullOrWhiteSpace(args)) return (new Dictionary<string, JsonElement>(StringComparer.Ordinal), null);
        try {
            var dict = RelaxedJsonSerializer.Deserialize<Dictionary<string, JsonElement>>(args, BaseAgentToolJsonContext.Default)
                ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            return (new Dictionary<string, JsonElement>(dict, StringComparer.Ordinal), null);
        } catch (JsonException ex) {
            return (new Dictionary<string, JsonElement>(), $"args 必须是 JSON 对象字符串: {ex.Message}");
        }
    }

    private static string CallSyntax(ToolExposureSpec spec) => spec.Placement switch {
        ToolPlacement.Process => $"bash -lc \"jcc-tool-{spec.GroupId} {spec.Id} --<参数> <值>\"",
        ToolPlacement.Mcp => $"exec --tool {spec.Id} --args '{{...}}'",
        _ => $"exec --tool {spec.Id} --args '{{...}}'"
    };

    private static string PlacementText(ToolPlacement placement) => placement switch {
        ToolPlacement.InProcess => "in_process",
        ToolPlacement.Process => "process",
        _ => "mcp"
    };

    private static string ScopeText(ToolStateScope scope) => scope switch {
        ToolStateScope.Session => "session",
        ToolStateScope.Workspace => "workspace",
        _ => "external"
    };

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private static ToolResult Error(string message) => ToolResultBuilder.Error().WithText(message).Build();

    private sealed record ToolSearchEntry(
        string Id,
        ToolPlacement Placement,
        ToolStateScope StateScope,
        string GroupId,
        bool Gated,
        string Summary,
        string CallSyntax,
        string SearchText);
}