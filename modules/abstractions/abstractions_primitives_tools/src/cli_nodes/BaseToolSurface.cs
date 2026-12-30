namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 基础工具（base.yaml：首轮 tools 字段直接暴露的 read/write/edit/bash）的统一入口辅助 —
/// <c>jcc tool find</c> / <c>jcc tool help</c> / <c>jcc tool call</c> 对基础工具与 CLI 节点
/// 共用同一套搜索命中、帮助渲染与相近名建议规则。
/// <para>过去基础工具只在首轮 tools 字段与 <c>jcc tool base</c> 出现，CLI 发现通道（find/tree）与
/// 执行通道（call）都看不到它们：搜不到、调不了，连 base.yaml 的示例命令也会必然失败。
/// 本类把「基础工具也是工具目录一员」的规则收到一处，避免两条通道各自漂移。</para>
/// </summary>
public static class BaseToolSurface {
    /// <summary>按空白分词 AND 匹配基础工具（id / name / summary，大小写不敏感）；空查询返回全部。</summary>
    /// <param name="registry">基础工具注册表。</param>
    /// <param name="query">关键词（可空格分隔多个词）。</param>
    /// <returns>命中的基础工具（保持登记顺序）。</returns>
    public static IReadOnlyList<CliToolDescriptor> Find(BaseToolRegistry registry, string? query) {
        ArgumentNullException.ThrowIfNull(registry);
        var terms = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0) return registry.All;
        return registry.All.Where(tool => terms.All(term => Matches(tool, term))).ToArray();
    }

    /// <summary>按名称查基础工具（大小写不敏感）；不是基础工具返回 null。</summary>
    /// <param name="registry">基础工具注册表。</param>
    /// <param name="name">工具名（调用方已做节点名归一化）。</param>
    public static CliToolDescriptor? Resolve(BaseToolRegistry registry, string? name) {
        ArgumentNullException.ThrowIfNull(registry);
        if (string.IsNullOrWhiteSpace(name)) return null;
        return registry.GetIgnoreCase(name);
    }

    /// <summary>基础工具的可照抄调用前缀 — 工具名即命令名，无需分组。</summary>
    public static string Invocation(CliToolDescriptor tool) => $"jcc tool call {tool.Id}";

    /// <summary>从必填参数拼出最短可照抄调用示例；无必填参数时只给调用前缀。</summary>
    public static string ExampleInvocation(CliToolDescriptor tool) {
        var required = tool.Parameters
            .Where(parameter => parameter.Required)
            .Select(parameter => $"--{parameter.Name} <{parameter.Name}>")
            .ToArray();
        return required.Length == 0 ? Invocation(tool) : $"{Invocation(tool)} {string.Join(" ", required)}";
    }

    /// <summary>参数详情入口 — 缺参/错参报错里的「去哪看参数表」指向 jcc tool help，而不是 mcp_schema。</summary>
    public static string HelpCommand(CliToolDescriptor tool) => $"jcc tool help {tool.Id}";

    /// <summary>缺参报错的提示语 — 先给可照抄写法，再给参数详情入口（报错先浮顶）。</summary>
    public static string UsageHint(CliToolDescriptor tool) =>
        $"正确写法: {ExampleInvocation(tool)}；参数详情: {HelpCommand(tool)}";

    /// <summary>渲染 <c>jcc tool find</c> 的基础工具命中块（报错先浮顶：块首行即入口与调用方式）。</summary>
    public static string RenderFindHits(IReadOnlyList<CliToolDescriptor> hits) {
        if (hits.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        sb.AppendLine($"基础工具命中 {hits.Count} 个（首轮 tools 字段直接暴露，无需分组，直接 {Invocation(hits[0])} <参数>）:");
        foreach (var tool in hits) {
            sb.AppendLine($"  {tool.Id,-14} {tool.Summary}");
            sb.AppendLine($"        {ExampleInvocation(tool)}");
        }
        sb.AppendLine("  查看参数: jcc tool help <基础工具名>");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 相近名建议 — 基础工具排在最前并附「直接 jcc tool call &lt;名&gt;」提示，随后是分组节点与组内工具 id。
    /// <para>评分复用 <see cref="CliNodeRunner.Suggest"/>，与分组 exe 内「未知工具」提示同一套规则。</para>
    /// </summary>
    /// <param name="registry">基础工具注册表。</param>
    /// <param name="nodes">当前可见的分组节点。</param>
    /// <param name="input">用户/模型给出的错误名称。</param>
    /// <param name="max">最多返回条数。</param>
    public static IReadOnlyList<string> Suggest(
        BaseToolRegistry registry,
        IReadOnlyList<CliToolDescriptor> nodes,
        string input,
        int max = 3) {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(nodes);
        if (string.IsNullOrWhiteSpace(input) || max <= 0) return Array.Empty<string>();

        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in registry.All) AddCandidate(candidates, seen, tool.Id);
        var nodeById = new Dictionary<string, CliToolDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes) {
            nodeById.TryAdd(node.Id, node);
            AddCandidate(candidates, seen, node.Id);
            foreach (var entry in node.Tools)
                AddCandidate(candidates, seen, entry.Id);
        }
        return CliNodeRunner.Suggest(input, candidates)
            .Take(max)
            .Select(name => Describe(name, registry, nodes, nodeById))
            .ToArray();
    }

    private static void AddCandidate(List<string> candidates, HashSet<string> seen, string name) {
        if (seen.Add(name))
            candidates.Add(name);
    }

    private static string Describe(string name, BaseToolRegistry registry, IReadOnlyList<CliToolDescriptor> nodes, Dictionary<string, CliToolDescriptor> nodeById) {
        var baseTool = Resolve(registry, name);
        if (baseTool is not null)
            return $"{baseTool.Id}（基础工具，直接 {Invocation(baseTool)}）";
        if (nodeById.TryGetValue(name, out var group))
            return $"{group.Id}（分组，jcc tool help {group.Id} 查看组内工具）";
        var owner = nodes.FirstOrDefault(node => node.FindTool(name) is not null);
        return owner is null ? name : $"{name}（jcc tool call {owner.Id} {name}）";
    }

    private static bool Matches(CliToolDescriptor tool, string term) =>
        tool.Id.Contains(term, StringComparison.OrdinalIgnoreCase)
        || tool.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
        || tool.Summary.Contains(term, StringComparison.OrdinalIgnoreCase);
}
