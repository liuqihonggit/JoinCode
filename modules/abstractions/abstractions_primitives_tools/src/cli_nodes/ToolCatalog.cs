namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 统一工具目录中的一条记录 — canonical id / 所属分组 / 层级 / 执行方式 / 说明 / 别名。
/// <para>搜索工具（tool_search / mcp_search / jcc tool find）只读这一份目录，
/// 保证结果里的数量、名称、分组、内容与 CLI 节点及一级基础工具同源。</para>
/// </summary>
public sealed record ToolCatalogEntry {
    /// <summary>工具 canonical id（snake_case；也是 CLI 子命令名与一级工具名）。</summary>
    public required string Id { get; init; }

    /// <summary>所属分组：13 个 CLI 组之一，或一级工具的 <c>primary</c>。</summary>
    public required string Group { get; init; }

    /// <summary>工具层级（primary / secondary / plugin）。</summary>
    public ToolTier Tier { get; init; } = ToolTier.Secondary;

    /// <summary>执行方式（base / local / delegate / host）。</summary>
    public required string Mode { get; init; }

    /// <summary>工具说明 — 搜索匹配与结果展示的正文。</summary>
    public required string Summary { get; init; }

    /// <summary>调用别名（斜杠命令常见，如 add-dir ↔ add_dir）。</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];
}

/// <summary>
/// 统一工具目录 — 679 个工具（9 个一级基础工具 + 670 个 CLI）的搜索用索引。
/// <para>数据源为内嵌的 <c>resources/tools/tool_catalog.yaml</c>，由
/// <c>scripts/migrate_mcp_tools_to_cli_nodes.py --index-only</c> 从各 node.yaml 与 base.yaml 生成；
/// 禁止在 C# 里另写一份清单。</para>
/// </summary>
public sealed class ToolCatalog {
    private readonly FrozenDictionary<string, ToolCatalogEntry> _byId;
    private readonly FrozenDictionary<string, ToolCatalogEntry> _byAlias;

    /// <summary>全部工具条目（按生成器稳定顺序：primary 在前，其后按分组与 id 排序）。</summary>
    public IReadOnlyList<ToolCatalogEntry> All { get; }

    /// <summary>工具总数。</summary>
    public int Count => All.Count;

    private ToolCatalog(IReadOnlyList<ToolCatalogEntry> entries) {
        var duplicate = entries.GroupBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"tool_catalog.yaml 存在重复工具 id '{duplicate.Key}'");
        All = entries;
        _byId = entries.ToFrozenDictionary(entry => entry.Id, StringComparer.OrdinalIgnoreCase);
        var aliases = new Dictionary<string, ToolCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries) {
            foreach (var alias in entry.Aliases) {
                if (!string.IsNullOrWhiteSpace(alias) && !_byId.ContainsKey(alias))
                    aliases[alias] = entry;
            }
        }
        _byAlias = aliases.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>从内嵌资源加载默认工具目录（AOT 兼容）。</summary>
    public static ToolCatalog LoadDefault() {
        var assembly = typeof(ToolCatalog).Assembly;
        const string resourceName = "JoinCode.CliNodes.tool_catalog.yaml";
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"未找到内嵌资源 '{resourceName}'，请检查 csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return FromText(reader.ReadToEnd(), resourceName);
    }

    /// <summary>从 YAML 文本加载（测试与生成期对账用）。</summary>
    public static ToolCatalog FromText(string yaml, string source = "<text>") =>
        new(NodeYamlParser.ParseToolCatalog(yaml, source));

    /// <summary>按 canonical id 或别名查找工具；找不到返回 null。</summary>
    public ToolCatalogEntry? Get(string name) {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _byId.TryGetValue(name, out var entry) || _byAlias.TryGetValue(name.TrimStart('/'), out entry)
            ? entry
            : null;
    }
}