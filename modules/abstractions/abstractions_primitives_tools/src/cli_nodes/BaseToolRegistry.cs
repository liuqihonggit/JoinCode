namespace JoinCode.Abstractions.Tools;

/// <summary>基础工具在协议原生 tools 字段中的完整定义。</summary>
public sealed record BaseToolDefinition(string Name, string Description, ToolSchema Schema);

/// <summary>
/// 基础工具注册表 — 首轮请求 tools 字段的唯一来源。
/// 来源为 resources/tools/base.yaml 内嵌资源，取代 [McpToolDispatch] 特性 + 源码生成器。
/// </summary>
public sealed class BaseToolRegistry {
    private static readonly Lazy<BaseToolRegistry> s_default = new(LoadDefaultCore);

    private readonly FrozenDictionary<string, CliToolDescriptor> _byId;
    private readonly FrozenDictionary<string, CliToolDescriptor> _byIdIgnoreCase;

    /// <summary>全部基础工具（保持 YAML 中的声明顺序）。</summary>
    public IReadOnlyList<CliToolDescriptor> All { get; }

    /// <summary>基础工具数量 — 回归守卫断言其恒为 4。</summary>
    public int Count => All.Count;

    private BaseToolRegistry(BaseToolManifest manifest) {
        var duplicate = manifest.Tools
            .GroupBy(tool => tool.Id, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"base.yaml 存在重复工具 id '{duplicate.Key}'");

        All = manifest.Tools;
        _byId = manifest.Tools.ToFrozenDictionary(tool => tool.Id, StringComparer.Ordinal);
        _byIdIgnoreCase = manifest.Tools.ToFrozenDictionary(tool => tool.Id, StringComparer.OrdinalIgnoreCase);
    }

    public static BaseToolRegistry FromManifest(BaseToolManifest manifest) => new(manifest);

    /// <summary>内嵌资源加载（进程内只解析一次；对象不可变，可安全共享）。</summary>
    public static BaseToolRegistry LoadDefault() => s_default.Value;

    private static BaseToolRegistry LoadDefaultCore() =>
        FromManifest(NodeManifestLoader.LoadBaseFromResources());

    public CliToolDescriptor? Get(string id) => _byId.TryGetValue(id, out var descriptor) ? descriptor : null;

    /// <summary>按 id 大小写不敏感查找（CLI 入口名称归一化后的宽松匹配口径，与 <see cref="Get"/> 的严格口径区分）。</summary>
    public CliToolDescriptor? GetIgnoreCase(string id) =>
        _byIdIgnoreCase.TryGetValue(id, out var descriptor) ? descriptor : null;

    /// <summary>转换为可直送供应商 tools 字段的定义列表。</summary>
    /// <param name="policy">执行语义注册表；null 时用进程级共享实例（ADR 0220）。</param>
    /// <returns>基础工具定义 —— 描述尾部带执行位标签，模型据此判断"这次调用会不会把我卡住"。</returns>
    public IReadOnlyList<BaseToolDefinition> ToToolDefinitions(ToolExecutionPolicy? policy = null) {
        var resolved = policy ?? ToolExecutionPolicyDefaults.Current;
        return All.Select(tool => new BaseToolDefinition(
            tool.Name,
            Describe(tool, resolved),
            ToSchema(tool))).ToArray();
    }

    /// <summary>
    /// 基础工具描述的统一定语 —— 三个供应商的 CollectBaseTools 都走这里，
    /// 避免只有测试路径带执行位、真实请求仍然只发裸 Summary（ADR 0220）。
    /// </summary>
    /// <param name="descriptor">基础工具描述。</param>
    /// <param name="policy">执行语义注册表；null 时用进程级共享实例。</param>
    /// <returns>摘要 + 执行位后缀。</returns>
    public static string Describe(CliToolDescriptor descriptor, ToolExecutionPolicy? policy = null) {
        ArgumentNullException.ThrowIfNull(descriptor);
        var resolved = policy ?? ToolExecutionPolicyDefaults.Current;
        return ToolExecutionClassText.AppendToDescription(descriptor.Summary, resolved.ResolveByToolId(descriptor.Id));
    }

    private static ToolSchema ToSchema(CliToolDescriptor descriptor) =>
        new() {
            Properties = descriptor.Parameters.ToDictionary(
                parameter => parameter.Name,
                parameter => new ToolSchemaProperty {
                    Type = NormalizeType(parameter.Type),
                    Description = parameter.Description,
                    Default = parameter.Default,
                    Enum = SplitList(parameter.Enum)
                },
                StringComparer.Ordinal),
            Required = descriptor.Parameters
                .Where(parameter => parameter.Required)
                .Select(parameter => parameter.Name)
                .ToList()
        };

    private static string NormalizeType(string raw) => raw.ToLowerInvariant() switch {
        "int" or "integer" => "integer",
        "bool" or "boolean" => "boolean",
        "array" or "list" => "array",
        "number" or "float" or "double" => "number",
        _ => "string"
    };

    private static List<string>? SplitList(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? null
            : raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
}
