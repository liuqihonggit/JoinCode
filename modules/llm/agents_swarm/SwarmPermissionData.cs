namespace Core.Agents.Coordinator;

/// <summary>
/// Swarm 权限请求工具名单 — 从内嵌 <c>resources/llm/swarm_permission.yml</c> 读取。
/// <para>名单改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class SwarmPermissionData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Agents.Swarm.swarm_permission.yml";

    private static readonly Lazy<SwarmPermissionData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private SwarmPermissionData(FrozenSet<string> autoApprovedTools, FrozenSet<string> dangerousTools) {
        AutoApprovedTools = autoApprovedTools;
        DangerousTools = dangerousTools;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static SwarmPermissionData Default => SharedLazy.Value;

    /// <summary>自动批准的工具名集合。</summary>
    internal FrozenSet<string> AutoApprovedTools { get; }

    /// <summary>危险工具名集合。</summary>
    internal FrozenSet<string> DangerousTools { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static SwarmPermissionData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var autoApproved = ParseToolSet(root, "auto_approved_tools", source);
        var dangerous = ParseToolSet(root, "dangerous_tools", source);

        foreach (var tool in dangerous) {
            if (autoApproved.Contains(tool)) {
                throw SimpleYaml.Fail(source, root, $"工具 '{tool}' 同时出现在 auto_approved_tools 与 dangerous_tools");
            }
        }
        return new SwarmPermissionData(autoApproved, dangerous);
    }

    private static FrozenSet<string> ParseToolSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素不能为空");
            }
            if (!tools.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return tools.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static SwarmPermissionData Load() {
        var assembly = typeof(SwarmPermissionData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Agents.Swarm.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
