namespace JoinCode.Abstractions.Tools;

/// <summary>
/// DSG068 二级工具权限三档清单 — 唯一真相源 <c>resources/tools/tool_permissions.yaml</c>。
/// <para>
/// 495 个二级工具全部登记为 <c>allow</c>（只读放行）/ <c>ask</c>（变更询问）/ <c>ctl</c>（控制面，
/// 仅主代理可用，子代理工具域一律 deny）。三档两两不交、并集等于全部二级工具。
/// </para>
/// </summary>
public sealed class ToolPermissionsManifest {
    private const string ResourceName = "JoinCode.CliNodes.tool_permissions.yaml";
    private static readonly Lazy<ToolPermissionsManifest> s_default = new(LoadDefaultCore);

    private readonly FrozenSet<string> _ctlSet;

    private ToolPermissionsManifest(string source, IReadOnlyList<string> allow, IReadOnlyList<string> ask, IReadOnlyList<string> ctl) {
        Source = source;
        Allow = allow;
        Ask = ask;
        Ctl = ctl;
        _ctlSet = ctl.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>数据来源标识（资源名或测试传入的路径）。</summary>
    public string Source { get; }

    /// <summary>只读放行（allow）工具 id，按清单顺序。</summary>
    public IReadOnlyList<string> Allow { get; }

    /// <summary>变更询问（ask）工具 id，按清单顺序。</summary>
    public IReadOnlyList<string> Ask { get; }

    /// <summary>控制面（ctl）工具 id，按清单顺序。</summary>
    public IReadOnlyList<string> Ctl { get; }

    /// <summary>三档合计条数。</summary>
    public int Count => Allow.Count + Ask.Count + Ctl.Count;

    /// <summary><see cref="Ctl"/> 的只读集合视图，供执行期 O(1) 判定。</summary>
    public FrozenSet<string> CtlToolIds => _ctlSet;

    /// <summary>加载嵌入的默认清单（唯一入口）。</summary>
    /// <returns>不可变清单。</returns>
    public static ToolPermissionsManifest LoadDefault() => s_default.Value;

    /// <summary>从指定程序集的嵌入资源加载清单。</summary>
    /// <param name="assembly">包含 <c>JoinCode.CliNodes.tool_permissions.yaml</c> 的程序集。</param>
    /// <returns>不可变清单。</returns>
    public static ToolPermissionsManifest LoadDefault(Assembly assembly) {
        ArgumentNullException.ThrowIfNull(assembly);
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"找不到嵌入资源 {ResourceName}");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), ResourceName);
    }

    /// <summary>解析 YAML 文本；结构不符、未知键、重复 id、跨档重叠都直接抛。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（用于报错定位）。</param>
    /// <returns>不可变清单。</returns>
    public static ToolPermissionsManifest Parse(string yaml, string source) {
        if (string.IsNullOrWhiteSpace(yaml))
            throw new InvalidOperationException($"工具权限清单 '{source}' 为空");

        var root = LoadRootMapping(yaml, source);
        foreach (var key in root.Children.Keys) {
            var name = (key as YamlScalarNode)?.Value;
            if (name is not ("version" or "secondary"))
                throw new InvalidOperationException($"工具权限清单 '{source}' 含未知顶层键 '{name}'");
        }
        if (!root.Children.TryGetValue(new YamlScalarNode("version"), out var versionNode)
            || versionNode is not YamlScalarNode { Value: "1" })
            throw new InvalidOperationException($"工具权限清单 '{source}' 必须声明 version: 1");
        if (!root.Children.TryGetValue(new YamlScalarNode("secondary"), out var secondaryNode)
            || secondaryNode is not YamlMappingNode secondary)
            throw new InvalidOperationException($"工具权限清单 '{source}' 缺少 secondary mapping");

        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var bands = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var key in secondary.Children.Keys) {
            var band = (key as YamlScalarNode)?.Value;
            if (band is not ("allow" or "ask" or "ctl"))
                throw new InvalidOperationException($"工具权限清单 '{source}' 的 secondary 含未知档位 '{band}'");
        }
        foreach (var band in new[] { "allow", "ask", "ctl" }) {
            if (!secondary.Children.TryGetValue(new YamlScalarNode(band), out var node) || node is not YamlSequenceNode sequence)
                throw new InvalidOperationException($"工具权限清单 '{source}' 缺少 secondary.{band} 列表");
            var ids = new List<string>(sequence.Children.Count);
            foreach (var item in sequence.Children) {
                if (item is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                    throw new InvalidOperationException($"工具权限清单 '{source}' 的 secondary.{band} 含空值或非标量条目");
                var id = scalar.Value.Trim();
                if (seen.TryGetValue(id, out var existing))
                    throw new InvalidOperationException($"工具权限清单 '{source}' 工具 id '{id}' 重复登记（{existing} 与 {band}）");
                seen[id] = band;
                ids.Add(id);
            }
            bands[band] = ids;
        }

        return new ToolPermissionsManifest(source, bands["allow"], bands["ask"], bands["ctl"]);
    }

    /// <summary>判断工具 id 是否属于控制面（ctl）档位。</summary>
    /// <param name="toolId">工具 id。</param>
    /// <returns>属于 ctl 返回 true。</returns>
    public bool IsCtl(string toolId) => _ctlSet.Contains(toolId);

    /// <summary>
    /// 把 46 个 ctl 工具并入子代理拒绝集合（去重、忽略大小写，原有拒绝项保留在前）。
    /// <para>子代理工具域 = 调用方/角色定义域 ∩ 主代理域，再统一扣除 ctl；主代理不经过此方法。</para>
    /// </summary>
    /// <param name="deniedTools">子代理已有拒绝集合，可为 null。</param>
    /// <returns>合并后的拒绝集合。</returns>
    public List<string> MergeSubAgentDenied(IEnumerable<string>? deniedTools) {
        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (deniedTools is not null) {
            foreach (var tool in deniedTools) {
                if (string.IsNullOrWhiteSpace(tool)) continue;
                if (seen.Add(tool)) merged.Add(tool);
            }
        }
        foreach (var tool in Ctl) {
            if (seen.Add(tool)) merged.Add(tool);
        }
        return merged;
    }

    private static ToolPermissionsManifest LoadDefaultCore() =>
        LoadDefault(typeof(ToolPermissionsManifest).Assembly);

    private static YamlMappingNode LoadRootMapping(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml));
        } catch (YamlException ex) {
            throw new InvalidOperationException($"工具权限清单 '{source}' YAML 解析失败: {ex.Message}", ex);
        }
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidOperationException($"工具权限清单 '{source}' 根节点必须是 mapping");
        return root;
    }
}