namespace JoinCode.Abstractions.Tools;

/// <summary>工具层级（DSG068）：一级基础工具 / 二级内建 CLI 工具 / 三级独立插件工具。</summary>
public enum ToolTier {
    /// <summary>一级 primary —— base.yaml 的 4 个原生工具。</summary>
    Primary,

    /// <summary>二级 secondary —— 12 个内建 CLI 组（含控制类）。</summary>
    Secondary,

    /// <summary>三级 plugin —— 委托独立插件 exe 的组（github）。</summary>
    Plugin
}

/// <summary>工具暴露通道（DSG068）：进首轮模型 tools 字段，或只走 CLI 目录与 -h。</summary>
public enum ToolExposure {
    /// <summary>原生 MCP 工具，进入模型请求的 tools 字段。</summary>
    Mcp,

    /// <summary>CLI 暴露，仅进入首轮 CLI 目录，按需用 -h 发现。</summary>
    Cli
}

/// <summary>jcc 作为 MCP 服务端时对外 tools/list 的口径（DSG068 D9）。</summary>
public enum McpServeExposure {
    /// <summary>保持现状：返回注册表全部工具（外部 MCP 客户端不受影响）。</summary>
    All,

    /// <summary>与模型同集合：只返回 <see cref="EffectiveTools.Mcp"/> 对应条目。</summary>
    Model
}

/// <summary>单个层级的暴露规则：默认暴露方式 + 允许取值范围。</summary>
/// <param name="Exposure">默认暴露方式。</param>
/// <param name="Allowed">允许出现的取值集合（非空且包含默认值）。</param>
public sealed record ToolTierRule(ToolExposure Exposure, IReadOnlyList<ToolExposure> Allowed);

/// <summary>单个 profile（bot）的暴露差异配置。</summary>
/// <param name="CliGroupsAll">cli_groups 是否为 all（不过滤）。</param>
/// <param name="CliGroups">当 <paramref name="CliGroupsAll"/> 为 false 时，首轮提示词展示的 CLI 组 id（按声明顺序）。</param>
/// <param name="Overrides">升级/降级项：key = 组名或工具 id，value = 目标暴露方式。</param>
public sealed record ProfileToolExposure(
    bool CliGroupsAll,
    IReadOnlyList<string> CliGroups,
    IReadOnlyDictionary<string, ToolExposure> Overrides);

/// <summary>
/// DSG068 工具暴露策略清单 — 唯一真相源 <c>resources/tools/tool_exposure.yaml</c>。
/// <para>
/// 解析即校验（§3.1 fail-fast）：层级规则完整、override 可解析且值在 allowed 内、
/// mcp 升级目标必须是二级 host 成员、cli_groups 必须是 cli_groups.yaml 已声明的组、
/// mcp_serve 只能是 all/model；未知键与错误类型一律报错。
/// </para>
/// </summary>
public sealed class ToolExposureManifest {
    private const string ResourceName = "JoinCode.CliNodes.tool_exposure.yaml";
    private static readonly Lazy<ToolExposureManifest> s_default = new(LoadDefaultCore);

    private ToolExposureManifest(
        string source,
        IReadOnlyDictionary<ToolTier, ToolTierRule> tiers,
        IReadOnlyDictionary<string, ProfileToolExposure> profiles,
        McpServeExposure mcpServeExposure) {
        Source = source;
        Tiers = tiers;
        Profiles = profiles;
        McpServe = mcpServeExposure;
    }

    /// <summary>数据来源标识（资源名或测试传入的路径）。</summary>
    public string Source { get; }

    /// <summary>三层暴露规则（键覆盖 Primary/Secondary/Plugin）。</summary>
    public IReadOnlyDictionary<ToolTier, ToolTierRule> Tiers { get; }

    /// <summary>各 profile 的暴露差异（按 YAML 声明顺序）。</summary>
    public IReadOnlyDictionary<string, ProfileToolExposure> Profiles { get; }

    /// <summary>jcc 作为 MCP 服务端时的 tools/list 口径。</summary>
    public McpServeExposure McpServe { get; }

    /// <summary>加载嵌入的默认策略（唯一入口）。</summary>
    /// <returns>已通过 §3.1 校验的清单。</returns>
    public static ToolExposureManifest LoadDefault() => s_default.Value;

    /// <summary>解析 YAML 文本并按 §3.1 校验；任何结构/取值错误立即抛。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（文件路径或资源名）。</param>
    /// <returns>已校验清单。</returns>
    public static ToolExposureManifest Parse(string yaml, string source = "<text>") {
        if (string.IsNullOrWhiteSpace(yaml))
            throw new InvalidOperationException($"工具暴露策略 '{source}' 为空");

        var root = LoadRootMapping(yaml, source);
        EnsureExactKeys(root, source, "根节点", ["schema_version", "tiers", "profiles", "mcp_serve"]);
        if (!TryGetScalar(root, "schema_version", out var schema) || schema != "1")
            throw new InvalidOperationException($"工具暴露策略 '{source}' 必须声明 schema_version: 1");

        var index = CliGroupIndex.LoadDefault();
        var baseRegistry = BaseToolRegistry.LoadDefault();
        var tiers = ParseTiers(root, source);
        var profiles = ParseProfiles(root, source, index, baseRegistry, tiers);
        var mcpServe = ParseMcpServe(root, source);
        return new ToolExposureManifest(source, tiers, profiles, mcpServe);
    }

    private static ToolExposureManifest LoadDefaultCore() {
        var assembly = typeof(ToolExposureManifest).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"未找到内嵌资源 '{ResourceName}'，请检查 csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), ResourceName);
    }

    private static IReadOnlyDictionary<ToolTier, ToolTierRule> ParseTiers(YamlMappingNode root, string source) {
        var tiersNode = RequireMapping(root, "tiers", source, "根节点");
        EnsureExactKeys(tiersNode, source, "tiers", ["primary", "secondary", "plugin"]);
        var result = new Dictionary<ToolTier, ToolTierRule>();
        foreach (var (key, tier) in new[] { ("primary", ToolTier.Primary), ("secondary", ToolTier.Secondary), ("plugin", ToolTier.Plugin) }) {
            var node = RequireMapping(tiersNode, key, source, "tiers");
            EnsureExactKeys(node, source, $"tiers.{key}", ["exposure", "allowed"]);
            var exposure = ParseExposure(RequireScalar(node, "exposure", source, $"tiers.{key}"), source, $"tiers.{key}.exposure");
            var allowed = ParseExposureSequence(RequireSequence(node, "allowed", source, $"tiers.{key}"), source, $"tiers.{key}.allowed");
            if (!allowed.Contains(exposure))
                throw new InvalidOperationException($"工具暴露策略 '{source}' tiers.{key}.exposure={ToYaml(exposure)} 不在 allowed 内");
            result[tier] = new ToolTierRule(exposure, allowed);
        }
        if (result[ToolTier.Primary] is not { Exposure: ToolExposure.Mcp, Allowed.Count: 1 }
            || result[ToolTier.Primary].Allowed[0] != ToolExposure.Mcp)
            throw new InvalidOperationException($"工具暴露策略 '{source}' tiers.primary 固定为 exposure: mcp + allowed: [mcp]，不可改");
        return result;
    }

    private static IReadOnlyDictionary<string, ProfileToolExposure> ParseProfiles(
        YamlMappingNode root,
        string source,
        CliGroupIndex index,
        BaseToolRegistry baseRegistry,
        IReadOnlyDictionary<ToolTier, ToolTierRule> tiers) {
        var profilesNode = RequireMapping(root, "profiles", source, "根节点");
        if (profilesNode.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' profiles 不能为空");

        var groupById = index.Groups.ToDictionary(group => group.Id, StringComparer.Ordinal);
        var toolInfo = BuildToolInfo(index, baseRegistry);

        var result = new Dictionary<string, ProfileToolExposure>(StringComparer.Ordinal);
        foreach (var (keyNode, valueNode) in profilesNode.Children) {
            var profileName = RequireKeyScalar(keyNode, source, "profiles");
            if (valueNode is not YamlMappingNode profileMap)
                throw new InvalidOperationException($"工具暴露策略 '{source}' profiles.{profileName} 必须是 mapping");
            EnsureExactKeys(profileMap, source, $"profiles.{profileName}", ["first_prompt", "overrides"]);

            var firstPrompt = RequireMapping(profileMap, "first_prompt", source, $"profiles.{profileName}");
            EnsureExactKeys(firstPrompt, source, $"profiles.{profileName}.first_prompt", ["cli_groups"]);
            var (cliGroupsAll, cliGroups) = ParseCliGroups(firstPrompt, source, $"profiles.{profileName}.first_prompt", groupById);

            var overridesNode = RequireMapping(profileMap, "overrides", source, $"profiles.{profileName}");
            var overrides = ParseOverrides(overridesNode, source, $"profiles.{profileName}.overrides", groupById, toolInfo, tiers);

            if (!result.TryAdd(profileName, new ProfileToolExposure(cliGroupsAll, cliGroups, overrides)))
                throw new InvalidOperationException($"工具暴露策略 '{source}' profiles 存在重复 profile '{profileName}'");
        }
        return result;
    }

    private static (bool All, IReadOnlyList<string> Ids) ParseCliGroups(
        YamlMappingNode firstPrompt,
        string source,
        string context,
        IReadOnlyDictionary<string, CliGroupEntry> groupById) {
        if (!firstPrompt.Children.TryGetValue(new YamlScalarNode("cli_groups"), out var node))
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 缺少 cli_groups");
        if (node is YamlScalarNode scalar) {
            if (scalar.Value != "all")
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.cli_groups 只能是 all 或组 id 列表，实际为 '{scalar.Value}'");
            return (true, []);
        }
        if (node is not YamlSequenceNode sequence)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.cli_groups 必须是 all 或组 id 列表");

        var ids = new List<string>(sequence.Children.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in sequence.Children) {
            if (item is not YamlScalarNode itemScalar || string.IsNullOrWhiteSpace(itemScalar.Value))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.cli_groups 含空值或非标量条目");
            var id = itemScalar.Value.Trim();
            if (!groupById.ContainsKey(id))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.cli_groups 引用了不存在的组 '{id}'");
            if (!seen.Add(id))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.cli_groups 重复组 '{id}'");
            ids.Add(id);
        }
        return (false, ids);
    }

    private static IReadOnlyDictionary<string, ToolExposure> ParseOverrides(
        YamlMappingNode overridesNode,
        string source,
        string context,
        IReadOnlyDictionary<string, CliGroupEntry> groupById,
        IReadOnlyDictionary<string, ToolTierInfo> toolInfo,
        IReadOnlyDictionary<ToolTier, ToolTierRule> tiers) {
        var result = new Dictionary<string, ToolExposure>(StringComparer.Ordinal);
        foreach (var (keyNode, valueNode) in overridesNode.Children) {
            var key = RequireKeyScalar(keyNode, source, context);
            if (valueNode is not YamlScalarNode valueScalar)
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.{key} 必须是 mcp 或 cli");
            var exposure = ParseExposure(valueScalar.Value ?? "", source, $"{context}.{key}");

            ToolTier tier;
            bool isHost;
            if (groupById.TryGetValue(key, out var group)) {
                tier = group.Tier;
                isHost = group.HostToolIds.Count > 0;
            } else if (toolInfo.TryGetValue(key, out var info)) {
                tier = info.Tier;
                isHost = info.IsHost;
            } else {
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.{key} 既不是组名也不是工具 id");
            }

            var rule = tiers[tier];
            if (!rule.Allowed.Contains(exposure))
                throw new InvalidOperationException(
                    $"工具暴露策略 '{source}' {context}.{key} 取值 {ToYaml(exposure)} 不在 tier={ToYaml(tier)}.allowed 内");
            if (exposure == ToolExposure.Mcp && tier == ToolTier.Secondary && !isHost)
                throw new InvalidOperationException(
                    $"工具暴露策略 '{source}' {context}.{key} 不能升 mcp：二级只有 mode: host 的成员可升级");
            if (!result.TryAdd(key, exposure))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 重复键 '{key}'");
        }
        return result;
    }

    private static McpServeExposure ParseMcpServe(YamlMappingNode root, string source) {
        var node = RequireMapping(root, "mcp_serve", source, "根节点");
        EnsureExactKeys(node, source, "mcp_serve", ["exposure"]);
        var raw = RequireScalar(node, "exposure", source, "mcp_serve");
        return raw switch {
            "all" => McpServeExposure.All,
            "model" => McpServeExposure.Model,
            _ => throw new InvalidOperationException($"工具暴露策略 '{source}' mcp_serve.exposure 只能是 all 或 model，实际为 '{raw}'")
        };
    }

    private sealed record ToolTierInfo(ToolTier Tier, bool IsHost);

    private static IReadOnlyDictionary<string, ToolTierInfo> BuildToolInfo(CliGroupIndex index, BaseToolRegistry baseRegistry) {
        var result = new Dictionary<string, ToolTierInfo>(StringComparer.Ordinal);
        foreach (var tool in baseRegistry.All)
            result[tool.Id] = new ToolTierInfo(ToolTier.Primary, false);
        foreach (var group in index.Groups) {
            var hostIds = group.HostToolIds.ToHashSet(StringComparer.Ordinal);
            var tier = group.Tier;
            foreach (var id in group.ToolIds) {
                if (!result.TryAdd(id, new ToolTierInfo(tier, hostIds.Contains(id))))
                    throw new InvalidOperationException($"工具 id '{id}' 在多个组重复出现，无法解析暴露策略");
            }
        }
        return result;
    }

    private static ToolExposure ParseExposure(string raw, string source, string context) => raw switch {
        "mcp" => ToolExposure.Mcp,
        "cli" => ToolExposure.Cli,
        _ => throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 只能是 mcp 或 cli，实际为 '{raw}'")
    };

    private static IReadOnlyList<ToolExposure> ParseExposureSequence(YamlSequenceNode sequence, string source, string context) {
        if (sequence.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 不能为空");
        var list = new List<ToolExposure>(sequence.Children.Count);
        foreach (var item in sequence.Children) {
            if (item is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 含空值或非标量条目");
            var exposure = ParseExposure(scalar.Value, source, context);
            if (list.Contains(exposure))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 重复取值 {ToYaml(exposure)}");
            list.Add(exposure);
        }
        return list;
    }

    private static string ToYaml(ToolExposure exposure) => exposure == ToolExposure.Mcp ? "mcp" : "cli";

    private static string ToYaml(ToolTier tier) => tier switch {
        ToolTier.Primary => "primary",
        ToolTier.Secondary => "secondary",
        _ => "plugin"
    };

    private static YamlMappingNode LoadRootMapping(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml));
        } catch (YamlException ex) {
            throw new InvalidOperationException($"工具暴露策略 '{source}' YAML 解析失败: {ex.Message}", ex);
        }
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidOperationException($"工具暴露策略 '{source}' 根节点必须是 mapping");
        return root;
    }

    private static void EnsureExactKeys(YamlMappingNode map, string source, string context, IReadOnlyList<string> expected) {
        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (var keyNode in map.Children.Keys) {
            var key = RequireKeyScalar(keyNode, source, context);
            if (!actual.Add(key))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 重复键 '{key}'");
        }
        foreach (var key in actual) {
            if (!expected.Contains(key))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 含未知键 '{key}'");
        }
        foreach (var key in expected) {
            if (!actual.Contains(key))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 缺少必填键 '{key}'");
        }
    }

    private static string RequireKeyScalar(YamlNode keyNode, string source, string context) {
        if (keyNode is not YamlScalarNode { Value: not null } scalar || string.IsNullOrWhiteSpace(scalar.Value))
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 含空键或非标量键");
        return scalar.Value.Trim();
    }

    private static YamlMappingNode RequireMapping(YamlMappingNode parent, string key, string source, string context) {
        if (!parent.Children.TryGetValue(new YamlScalarNode(key), out var node) || node is not YamlMappingNode map)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 缺少 {key} mapping");
        return map;
    }

    private static YamlSequenceNode RequireSequence(YamlMappingNode parent, string key, string source, string context) {
        if (!parent.Children.TryGetValue(new YamlScalarNode(key), out var node) || node is not YamlSequenceNode sequence)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 缺少 {key} 列表");
        return sequence;
    }

    private static string RequireScalar(YamlMappingNode parent, string key, string source, string context) {
        if (!parent.Children.TryGetValue(new YamlScalarNode(key), out var node)
            || node is not YamlScalarNode { Value: not null } scalar
            || string.IsNullOrWhiteSpace(scalar.Value))
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 缺少 {key}");
        return scalar.Value.Trim();
    }

    private static bool TryGetScalar(YamlMappingNode parent, string key, out string value) {
        if (parent.Children.TryGetValue(new YamlScalarNode(key), out var node)
            && node is YamlScalarNode { Value: not null } scalar) {
            value = scalar.Value.Trim();
            return true;
        }
        value = "";
        return false;
    }
}