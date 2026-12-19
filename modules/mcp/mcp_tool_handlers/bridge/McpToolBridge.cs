
namespace McpBridge;

/// <summary>
/// MCP 工具桥接器 — 从 IToolRegistry 提取工具并按 ToolKind 分组为工具组
/// </summary>
public sealed class McpToolBridge {
    private readonly IToolRegistry _toolRegistry;

    /// <summary>
    /// 初始化 MCP 工具桥接器
    /// </summary>
    /// <param name="toolRegistry">工具注册表实例</param>
    public McpToolBridge(IToolRegistry toolRegistry) {
        _toolRegistry = toolRegistry ?? throw new ArgumentNullException(nameof(toolRegistry));
    }

    /// <summary>
    /// 从 IToolRegistry 提取所有工具，按 ToolKind 分组为 core_tools（System）和 mcp_tools（Mcp/Slash/OnError）
    /// 两阶段工具加载：核心工具发完整 schema，其余工具首次只发分组+名称（含 OnError）
    /// OnError 工具在 tool_groups 中有名称，工具失败时由 OnErrorToolInjectionMiddleware 强行注入完整 schema
    /// </summary>
    public async Task<IReadOnlyList<IToolGroup>> CreatePluginAsync(CancellationToken cancellationToken = default) {
        var allTools = await _toolRegistry.GetAllToolsAsync(cancellationToken).ConfigureAwait(false);
        var allToolInfos = await _toolRegistry.GetAllToolInfosAsync(cancellationToken).ConfigureAwait(false);
        var toolInfos = allToolInfos
            .GroupBy(info => info.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var visibleHandlers = allTools.Values;

        var coreFunctions = new List<IToolDef>();
        var mcpFunctions = new List<IToolDef>();

        foreach (var h in visibleHandlers) {
            var toolInfo = new ToolInfo {
                Name = h.Name,
                Description = h.Description,
                InputSchema = h.InputSchema
            };
            var resolution = ToolExecutionPolicyDefaults.Current.ResolveByToolId(h.Name);
            var executionLabel = toolInfos.TryGetValue(h.Name, out var info) ? info.ExecutionLabel : null;
            executionLabel ??= ToolExecutionClassText.ModelLabel(resolution);
            var retryLabel = info?.RetryLabel ?? ToolExecutionClassText.RetryLabel(resolution);
            var toolDef = new ToolDef(
                h.Name,
                ToolExecutionClassText.AppendLabelToDescription(h.Description, executionLabel, retryLabel),
                BuildParameters(toolInfo));

            if (h.Kind == ToolKind.System)
                coreFunctions.Add(toolDef);
            else
                mcpFunctions.Add(toolDef);
        }

        var groups = new List<IToolGroup>();
        if (coreFunctions.Count > 0)
            groups.Add(new ToolGroup(ToolGroupNameConstants.CoreTools, coreFunctions));
        if (mcpFunctions.Count > 0)
            groups.Add(new ToolGroup(ToolGroupNameConstants.McpTools, mcpFunctions));
        return groups;
    }

    internal static IReadOnlyList<IToolParam> BuildParameters(ToolInfo toolInfo) {
        var requiredSet = (toolInfo.InputSchema.Required ?? []).ToFrozenSet();

        return toolInfo.InputSchema.Properties
            .Select(kvp => {
                var description = kvp.Value.Description ?? string.Empty;
                if (kvp.Value.Enum is { Count: > 0 }) {
                    description = string.IsNullOrEmpty(description)
                        ? $"Allowed values: {string.Join(", ", kvp.Value.Enum)}"
                        : $"{description} Allowed values: {string.Join(", ", kvp.Value.Enum)}";
                }

                return new ToolParam(
                    kvp.Key,
                    description,
                    MapSchemaTypeToClrType(kvp.Value.Type),
                    requiredSet.Contains(kvp.Key));
            })
            .ToList();
    }

    internal static Type MapSchemaTypeToClrType(string schemaType) {
        return schemaType switch {
            "string" => typeof(string),
            "integer" => typeof(int),
            "number" => typeof(double),
            "boolean" => typeof(bool),
            "array" => typeof(string),
            "object" => typeof(string),
            _ => typeof(string)
        };
    }
}