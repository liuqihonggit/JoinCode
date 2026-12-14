namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 执行工具治理定义 — ADR 0213。
/// <para>
/// 描述一条执行通道的删除能力与防护归属；与工具发现、执行语义、参数权限三张表正交。
/// </para>
/// </summary>
public sealed record ExecutionToolDefinition {
    /// <summary>运行时工具名（与 <c>[McpTool]</c> 的 EnumValue 一致）。</summary>
    public required string Id { get; init; }

    /// <summary>工具类别（shell/powershell/code_execution/file/...）。</summary>
    public required string Category { get; init; }

    /// <summary>执行通道（process/in-process/gui/browser/remote）。</summary>
    public required string Channel { get; init; }

    /// <summary>是否具备直接或间接删除文件的能力。</summary>
    public bool DeletionCapable { get; init; }

    /// <summary>删除防护归属：shell-pipeline/dedicated-tool/static-scan/code-scan/sandbox/remote-policy/process-policy/desktop-policy/plan-policy/none。</summary>
    public required string DeletionGuard { get; init; }

    /// <summary>默认权限语义（allow/ask/deny）。</summary>
    public required string DefaultPermission { get; init; }

    /// <summary>是否绕过 shell 管道（true 时必须由自身防护补偿）。</summary>
    public bool BypassShellPipeline { get; init; }

    /// <summary>执行删除时是否要求 pwsh 7.4+（PowerShell 5.1 直接拒绝）。</summary>
    public bool RequiresPwsh7ForDeletion { get; init; }

    /// <summary>说明（必须写明补偿措施或边界）。</summary>
    public required string Description { get; init; }
}

/// <summary>
/// 执行工具治理注册表 — 从内嵌 <c>resources/tools/execution_tools.yaml</c> 读取（ADR 0213）。
/// <para>解析失败即抛错（fail-closed）；<c>deletion_capable=true</c> 且 <c>deletion_guard=none</c> 直接判非法。</para>
/// </summary>
public static class ExecutionToolRegistry {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.CliNodes.execution_tools.yaml";

    private static readonly Lazy<ExecutionToolRegistryData> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认注册表。</summary>
    public static ExecutionToolRegistryData Default => SharedLazy.Value;

    /// <summary>解析 YAML 文本（便于单测；纯内存，不读资源）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>解析结果。</returns>
    public static ExecutionToolRegistryData Parse(string yaml, string source) {
        var root = ParseRoot(yaml, source);
        var schemaVersion = ReadScalar(root, "schema_version") ?? "1";
        if (schemaVersion != "1") {
            throw Fail(source, root, $"schema_version 只支持 '1'，实际为 '{schemaVersion}'");
        }

        var toolsNode = ReadSequence(root, "tools", source);
        var tools = new Dictionary<string, ExecutionToolDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in toolsNode) {
            if (node is not YamlMappingNode map) {
                throw Fail(source, node, "'tools' 的元素必须是映射");
            }
            ValidateKeys(map, source, AllowedToolKeys);
            var id = RequireScalar(map, "id", source);
            var category = RequireScalar(map, "category", source);
            var channel = RequireScalar(map, "channel", source);
            var deletionCapable = ReadBool(map, "deletion_capable", source, false);
            var deletionGuard = RequireScalar(map, "deletion_guard", source);
            if (deletionCapable && deletionGuard.Equals("none", StringComparison.OrdinalIgnoreCase)) {
                throw Fail(source, map, $"工具 '{id}' 声明 deletion_capable=true，但 deletion_guard=none（不允许裸奔通道）");
            }
            if (!AllowedGuards.Contains(deletionGuard)) {
                throw Fail(source, map, $"工具 '{id}' 的 deletion_guard '{deletionGuard}' 不是合法值");
            }
            var definition = new ExecutionToolDefinition {
                Id = id,
                Category = category,
                Channel = channel,
                DeletionCapable = deletionCapable,
                DeletionGuard = deletionGuard,
                DefaultPermission = RequireScalar(map, "default_permission", source),
                BypassShellPipeline = ReadBool(map, "bypass_shell_pipeline", source, false),
                RequiresPwsh7ForDeletion = ReadBool(map, "requires_pwsh7_for_deletion", source, false),
                Description = RequireScalar(map, "description", source),
            };
            if (!tools.TryAdd(id, definition)) {
                throw Fail(source, map, $"执行工具 '{id}' 重复登记");
            }
        }

        if (tools.Count == 0) {
            throw Fail(source, root, "'tools' 不允许为空");
        }
        return new ExecutionToolRegistryData(tools.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    private static ExecutionToolRegistryData Load() {
        var assembly = typeof(ExecutionToolRegistry).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[EXECUTION-TOOL-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Primitives.Tools.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    private static readonly FrozenSet<string> AllowedToolKeys = new[] {
        "id", "category", "channel", "deletion_capable", "deletion_guard",
        "default_permission", "bypass_shell_pipeline", "requires_pwsh7_for_deletion", "description",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> AllowedGuards = new[] {
        "shell-pipeline", "dedicated-tool", "static-scan", "code-scan",
        "sandbox", "remote-policy", "process-policy", "desktop-policy", "plan-policy", "none",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static void ValidateKeys(YamlMappingNode map, string source, FrozenSet<string> allowed) {
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode key || string.IsNullOrWhiteSpace(key.Value)) {
                throw Fail(source, pair.Key, "字段名必须是非空标量");
            }
            if (!allowed.Contains(key.Value)) {
                throw Fail(source, pair.Key, $"未知字段 '{key.Value}'（协议外字段直接判非法）");
            }
        }
    }

    private static YamlMappingNode ParseRoot(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml ?? string.Empty));
        } catch (YamlException ex) {
            throw Fail(source, null, $"YAML 语法错误: {ex.Message}");
        }
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) {
            throw Fail(source, null, "根节点必须是映射");
        }
        return root;
    }

    private static string? ReadScalar(YamlMappingNode map, string key) {
        if (!map.Children.TryGetValue(new YamlScalarNode(key), out var node) || node is not YamlScalarNode scalar) {
            return null;
        }
        return string.IsNullOrWhiteSpace(scalar.Value) ? null : scalar.Value;
    }

    private static string RequireScalar(YamlMappingNode map, string key, string source) =>
        ReadScalar(map, key) ?? throw Fail(source, map, $"缺少必填字段 '{key}'");

    private static bool ReadBool(YamlMappingNode map, string key, string source, bool fallback) {
        var raw = ReadScalar(map, key);
        if (raw is null) return fallback;
        return raw.Trim().ToLowerInvariant() switch {
            "true" or "1" or "yes" or "on" => true,
            "false" or "0" or "no" or "off" => false,
            _ => throw Fail(source, map, $"字段 '{key}' 必须是布尔值，实际为 '{raw}'"),
        };
    }

    private static IList<YamlNode> ReadSequence(YamlMappingNode map, string key, string source) {
        if (!map.Children.TryGetValue(new YamlScalarNode(key), out var node) || node is not YamlSequenceNode sequence) {
            throw Fail(source, map, $"缺少必填序列 '{key}'");
        }
        return sequence.Children;
    }

    private static InvalidOperationException Fail(string source, YamlNode? node, string message) {
        var location = node?.Start.ToString() ?? "?";
        return new InvalidOperationException($"[EXECUTION-TOOL-CONFIG] {source}:{location}: {message}");
    }
}

/// <summary>执行工具注册表数据（不可变）。</summary>
public sealed class ExecutionToolRegistryData {
    /// <summary>创建数据快照。</summary>
    /// <param name="tools">工具名 → 定义。</param>
    public ExecutionToolRegistryData(FrozenDictionary<string, ExecutionToolDefinition> tools) {
        Tools = tools;
    }

    /// <summary>全部执行工具（大小写不敏感）。</summary>
    public FrozenDictionary<string, ExecutionToolDefinition> Tools { get; }

    /// <summary>按工具名取定义。</summary>
    /// <param name="toolId">工具名。</param>
    /// <returns>定义；未登记返回 null。</returns>
    public ExecutionToolDefinition? TryGet(string toolId) =>
        Tools.TryGetValue(toolId, out var definition) ? definition : null;

    /// <summary>工具是否具备删除能力。</summary>
    /// <param name="toolId">工具名。</param>
    /// <returns>具备返回 true；未登记返回 false。</returns>
    public bool IsDeletionCapable(string toolId) => TryGet(toolId)?.DeletionCapable == true;

    /// <summary>删除防护归属；未登记返回 null。</summary>
    /// <param name="toolId">工具名。</param>
    /// <returns>防护归属。</returns>
    public string? GetDeletionGuard(string toolId) => TryGet(toolId)?.DeletionGuard;
}