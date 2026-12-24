namespace Core.Goal;


/// <summary>
/// 蜂群 DAG 规划器默认实现 — 调用 LLM 生成子目标计划并做确定性 DAG 校验。
/// </summary>
public sealed partial class GoalSwarmPlanner : IGoalSwarmPlanner {
    private readonly IChatClient _kernel;
    private readonly ILogger<GoalSwarmPlanner>? _logger;

    /// <summary>
    /// 构造蜂群规划器。
    /// </summary>
    /// <param name="kernel">聊天客户端</param>
    /// <param name="logger">可选日志记录器</param>
    public GoalSwarmPlanner(IChatClient kernel, ILogger<GoalSwarmPlanner>? logger = null) {
        _kernel = kernel;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<GoalSwarmPlan> PlanAsync(
        string objective,
        string? verification,
        IReadOnlyList<string> constraints,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(objective);
        ArgumentNullException.ThrowIfNull(constraints);

        var prompt = BuildPlannerPrompt(objective, verification, constraints);
        var chatHistory = new MessageList();
        chatHistory.AddSystemMessage(prompt);
        chatHistory.AddUserMessage("Decompose the root objective into a validated subgoal DAG.");

        var executionSettings = new ChatOptions {
            Temperature = 0.0f,
            MaxTokens = 1200
        };

        var chatService = _kernel.GetChatCompletionService();
        var results = await chatService.GetApiMessageContentsAsync(
            chatHistory,
            executionSettings,
            _kernel,
            cancellationToken).ConfigureAwait(false);

        var content = results.Count > 0 ? results[0].Content : null;
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("蜂群规划器返回空结果");

        var json = LlmJsonHelper.DeserializeWithReport(content, GoalJsonContext.Default.GoalSwarmPlanJson, out var report, _logger);
        if (json is null) {
            var detail = report.FormatForLlm();
            var suffix = string.IsNullOrEmpty(detail) ? string.Empty : $"（{detail}）";
            throw new InvalidOperationException($"蜂群规划器返回无法解析的计划 JSON{suffix}");
        }

        var plan = NormalizeAndValidate(json);
        _logger?.LogInformation("[GoalSwarmPlanner] 生成蜂群计划: {NodeCount} 个节点", plan.Nodes.Count);
        return plan;
    }

    private static string BuildPlannerPrompt(string objective, string? verification, IReadOnlyList<string> constraints) {
        var constraintsText = constraints.Count > 0
            ? string.Join("\n", constraints.Select(c => $"- {c}"))
            : "None";
        var verificationText = string.IsNullOrWhiteSpace(verification) ? "None specified" : verification;

        return """
            You are a goal swarm planner. Decompose the root objective into a DAG of independently verifiable subgoals.

            ROOT OBJECTIVE:
            @@OBJECTIVE@@

            OVERALL VERIFICATION:
            @@VERIFICATION@@

            GLOBAL CONSTRAINTS:
            @@CONSTRAINTS@@

            PLANNING RULES:
            - Output 2 to 6 nodes when the goal genuinely contains multiple deliverables or sequential stages; output 1 node if it is atomic.
            - Each node must have a concrete objective and a concrete verification method.
            - Use dependsOn only for real handoffs or ordering constraints; leave it empty for independent nodes that can run in parallel.
            - Node ids must be unique, short, ASCII kebab-case.
            - Every dependsOn entry must reference another node id in the same plan.
            - The graph must be acyclic.
            - Do not include meta nodes such as "plan" or "summarize"; only real work subgoals.
            - Constraints only list additional restrictions specific to that node; global constraints already apply.

            RESPONSE FORMAT:
            Output only a JSON object wrapped in ```json and ```:
            ```json
            {
              "nodes": [
                {
                  "id": "node-id",
                  "title": "Short title",
                  "objective": "Concrete subgoal to complete",
                  "verification": "Reproducible verification evidence",
                  "constraints": ["optional node-specific constraint"],
                  "dependsOn": ["upstream-node-id"]
                }
              ]
            }
            ```
            """.Replace("@@OBJECTIVE@@", objective, StringComparison.Ordinal)
               .Replace("@@VERIFICATION@@", verificationText, StringComparison.Ordinal)
               .Replace("@@CONSTRAINTS@@", constraintsText, StringComparison.Ordinal);
    }

    /// <summary>
    /// 规范化并校验规划结果 — 唯一 ID、非空目标、依赖存在且无环。
    /// </summary>
    /// <param name="json">LLM 返回的计划 DTO</param>
    /// <returns>校验后的计划</returns>
    internal static GoalSwarmPlan NormalizeAndValidate(GoalSwarmPlanJson json) {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Nodes is null || json.Nodes.Count == 0)
            throw new InvalidOperationException("蜂群计划必须至少包含一个子目标节点");

        var nodes = new List<GoalSwarmPlannedNode>(json.Nodes.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var raw in json.Nodes) {
            index++;
            var nodeId = string.IsNullOrWhiteSpace(raw.Id) ? $"node-{index}" : raw.Id.Trim();
            if (!ids.Add(nodeId))
                throw new InvalidOperationException($"蜂群计划存在重复节点 ID: {nodeId}");
            if (string.IsNullOrWhiteSpace(raw.Objective))
                throw new InvalidOperationException($"蜂群节点 {nodeId} 缺少 objective");

            var dependsOn = new List<string>();
            var seenDeps = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dep in raw.DependsOn) {
                if (string.IsNullOrWhiteSpace(dep)) continue;
                var trimmed = dep.Trim();
                if (seenDeps.Add(trimmed)) dependsOn.Add(trimmed);
            }

            nodes.Add(new GoalSwarmPlannedNode {
                NodeId = NodeId.From(nodeId),
                Title = string.IsNullOrWhiteSpace(raw.Title) ? nodeId : raw.Title.Trim(),
                Objective = raw.Objective.Trim(),
                Verification = string.IsNullOrWhiteSpace(raw.Verification) ? "提供可复现的验证证据" : raw.Verification.Trim(),
                Constraints = raw.Constraints.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).ToList(),
                DependsOn = dependsOn,
            });
        }

        ValidateDag(nodes, ids);
        return new GoalSwarmPlan { Nodes = nodes };
    }

    private static void ValidateDag(List<GoalSwarmPlannedNode> nodes, HashSet<string> ids) {
        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);
        var pending = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var node in nodes) {
            inDegree[node.NodeId.Value] = node.DependsOn.Count;
            foreach (var dep in node.DependsOn) {
                if (!ids.Contains(dep))
                    throw new InvalidOperationException($"蜂群节点 {node.NodeId} 依赖不存在的节点: {dep}");
                if (dep == node.NodeId.Value)
                    throw new InvalidOperationException($"蜂群节点 {node.NodeId} 不能依赖自身");
                if (!pending.TryGetValue(dep, out var children)) {
                    children = [];
                    pending[dep] = children;
                }
                children.Add(node.NodeId.Value);
            }
        }

        var queue = new Queue<string>(inDegree.Where(kv => kv.Value == 0).Select(kv => kv.Key));
        var visited = 0;
        while (queue.Count > 0) {
            var current = queue.Dequeue();
            visited++;
            if (!pending.TryGetValue(current, out var children)) continue;
            foreach (var child in children) {
                inDegree[child]--;
                if (inDegree[child] == 0) queue.Enqueue(child);
            }
        }

        if (visited != nodes.Count) {
            var cycleNodes = inDegree.Where(kv => kv.Value > 0).Select(kv => kv.Key);
            throw new InvalidOperationException($"蜂群计划存在循环依赖: {string.Join(", ", cycleNodes)}");
        }
    }
}

/// <summary>蜂群计划 JSON DTO — LLM 返回结构。</summary>
public sealed class GoalSwarmPlanJson {
    /// <summary>节点列表</summary>
    [JsonPropertyName("nodes")] public List<GoalSwarmNodeJson> Nodes { get; set; } = [];
}

/// <summary>蜂群计划节点 JSON DTO。</summary>
public sealed class GoalSwarmNodeJson {
    /// <summary>节点 ID</summary>
    [JsonPropertyName("id")] public string? Id { get; set; }
    /// <summary>节点标题</summary>
    [JsonPropertyName("title")] public string? Title { get; set; }
    /// <summary>子目标描述</summary>
    [JsonPropertyName("objective")] public string? Objective { get; set; }
    /// <summary>验证方式</summary>
    [JsonPropertyName("verification")] public string? Verification { get; set; }
    /// <summary>子目标约束</summary>
    [JsonPropertyName("constraints")] public List<string> Constraints { get; set; } = [];
    /// <summary>依赖节点 ID</summary>
    [JsonPropertyName("dependsOn")] public List<string> DependsOn { get; set; } = [];
}