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
/// 工具暴露登记表 — 唯一真相源 <c>resources/tools/tool_exposure.yaml</c>（DSG068 → ADR 0266 schema v3）。
/// <para>
/// 解析即校验（§3.1 fail-fast）：层级规则完整、<c>tools</c> / <c>dynamic_tools</c> 逐工具说明可解析
/// （覆盖完整性、通道在 allowed 内、门控可组合且约束自洽）、override 可解析且值在 allowed 内、
/// 常驻 mcp 升级目标必须是二级 host 成员、门控工具（<c>gate != always</c>）必须是 cli 通道且带 summary
/// （静态面只放常驻工具，门控工具由聊天记录追加公告送达）、cli_groups 必须是 cli_groups.yaml 已声明的组、
/// mcp_serve 只能是 all/model；未知键与错误类型一律报错。
/// </para>
/// </summary>
public sealed class ToolExposureManifest {
    private const string ResourceName = "JoinCode.CliNodes.tool_exposure.yaml";
    private static readonly Lazy<ToolExposureManifest> s_default = new(LoadDefaultCore);
    private static readonly IReadOnlyDictionary<string, ToolExposureSpec> s_emptyTools =
        new Dictionary<string, ToolExposureSpec>(StringComparer.Ordinal);
    private static readonly IReadOnlyList<ToolExposureSpec> s_emptyDynamicTools = [];

    /// <summary>生效工具视图缓存：清单不可变，同一 (profile, 启用组, 开关) 的解析结果只算一次。</summary>
    private readonly ConcurrentDictionary<string, EffectiveTools> _effectiveCache = new(StringComparer.Ordinal);

    private ToolExposureManifest(
        string source,
        IReadOnlyDictionary<ToolTier, ToolTierRule> tiers,
        IReadOnlyDictionary<string, ToolExposureSpec> tools,
        IReadOnlyList<ToolExposureSpec> dynamicTools,
        IReadOnlyDictionary<string, ProfileToolExposure> profiles,
        IReadOnlyDictionary<string, ToolGroupPlacement> groups,
        McpServeExposure mcpServeExposure) {
        Source = source;
        Tiers = tiers;
        Tools = tools;
        DynamicTools = dynamicTools;
        Profiles = profiles;
        Groups = groups;
        McpServe = mcpServeExposure;
    }

    /// <summary>数据来源标识（资源名或测试传入的路径）。</summary>
    public string Source { get; }

    /// <summary>三层暴露规则（键覆盖 Primary/Secondary/Plugin）。</summary>
    public IReadOnlyDictionary<ToolTier, ToolTierRule> Tiers { get; }

    /// <summary>逐工具暴露说明（tools 表；空表表示清单未登记逐工具说明，按 tier 默认值解析）。</summary>
    public IReadOnlyDictionary<string, ToolExposureSpec> Tools { get; }

    /// <summary>动态工具暴露说明（不在 base.yaml / node.yaml 中的宿主内核入口，按门控注入）。</summary>
    public IReadOnlyList<ToolExposureSpec> DynamicTools { get; }

    /// <summary>各 profile 的暴露差异（按 YAML 声明顺序）。</summary>
    public IReadOnlyDictionary<string, ProfileToolExposure> Profiles { get; }

    /// <summary>分组放置声明（ADR 0267）：primary 与全部 CLI 组，逐组成员的 placement / state_scope 精确集合。</summary>
    public IReadOnlyDictionary<string, ToolGroupPlacement> Groups { get; }

    /// <summary>jcc 作为 MCP 服务端时的 tools/list 口径。</summary>
    public McpServeExposure McpServe { get; }

    /// <summary>加载嵌入的默认登记表（唯一入口）。</summary>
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
        EnsureExactKeys(root, source, "根节点",
            ["schema_version", "tiers", "tools", "dynamic_tools", "profiles", "groups", "mcp_serve"],
            optional: ["tools", "dynamic_tools"]);
        if (!TryGetScalar(root, "schema_version", out var schema) || schema != "4")
            throw new InvalidOperationException($"工具暴露策略 '{source}' 必须声明 schema_version: 4");

        var index = CliGroupIndex.LoadDefault();
        var baseRegistry = BaseToolRegistry.LoadDefault();
        var groupById = index.Groups.ToDictionary(group => group.Id, StringComparer.Ordinal);
        var toolInfo = BuildToolInfo(index, baseRegistry);
        var tiers = ParseTiers(root, source);
        var tools = root.Children.ContainsKey(new YamlScalarNode("tools"))
            ? ParseTools(root, source, toolInfo, tiers)
            : s_emptyTools;
        var dynamicTools = ParseDynamicTools(root, source, toolInfo);
        var profiles = ParseProfiles(root, source, groupById, toolInfo, tiers, tools);
        var groups = ParseGroups(root, source, index, baseRegistry, tools, dynamicTools);
        var mcpServe = ParseMcpServe(root, source);
        return new ToolExposureManifest(source, tiers, tools, dynamicTools, profiles, groups, mcpServe);
    }

    private static ToolExposureManifest LoadDefaultCore() {
        var assembly = typeof(ToolExposureManifest).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"未找到内嵌资源 '{ResourceName}'，请检查 csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), ResourceName);
    }

    /// <summary>按 (profile, 启用组, overrides 开关, gate 开关) 缓存生效工具视图（key 对启用组做去重排序，set 语义）。</summary>
    internal EffectiveTools ResolveEffective(string profileName, IReadOnlyList<string>? enabledGroups, bool useOverrides, bool useGates) {
        var key = BuildEffectiveCacheKey(profileName, enabledGroups, useOverrides, useGates);
        return _effectiveCache.GetOrAdd(
            key,
            static (_, state) => EffectiveTools.ResolveCore(
                state.Manifest, state.ProfileName, state.EnabledGroups, state.UseOverrides, state.UseGates),
            new EffectiveResolveState(this, profileName, enabledGroups, useOverrides, useGates));
    }

    private static string BuildEffectiveCacheKey(string profileName, IReadOnlyList<string>? enabledGroups, bool useOverrides, bool useGates) {
        var groups = enabledGroups is null
            ? "*"
            : string.Join(",", enabledGroups.Distinct(StringComparer.Ordinal).OrderBy(static id => id, StringComparer.Ordinal));
        return string.Concat(profileName, "|", groups, "|", useOverrides ? "1" : "0", "|", useGates ? "1" : "0");
    }

    private readonly record struct EffectiveResolveState(
        ToolExposureManifest Manifest,
        string ProfileName,
        IReadOnlyList<string>? EnabledGroups,
        bool UseOverrides,
        bool UseGates);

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

    /// <summary>逐工具暴露说明（tools 表）：必须逐一覆盖全部静态工具（base + cli 组），一个不漏、一个不多。</summary>
    private static IReadOnlyDictionary<string, ToolExposureSpec> ParseTools(
        YamlMappingNode root,
        string source,
        IReadOnlyDictionary<string, ToolTierInfo> toolInfo,
        IReadOnlyDictionary<ToolTier, ToolTierRule> tiers) {
        var tableNode = RequireMapping(root, "tools", source, "根节点");
        if (tableNode.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' tools 表不能为空（需逐一登记全部工具）");

        var result = new Dictionary<string, ToolExposureSpec>(StringComparer.Ordinal);
        foreach (var (keyNode, valueNode) in tableNode.Children) {
            var id = RequireKeyScalar(keyNode, source, "tools");
            if (!toolInfo.TryGetValue(id, out var info))
                throw new InvalidOperationException($"工具暴露策略 '{source}' tools 含未知工具 id '{id}'");
            if (valueNode is not YamlMappingNode map)
                throw new InvalidOperationException($"工具暴露策略 '{source}' tools.{id} 必须是 mapping");
            EnsureExactKeys(map, source, $"tools.{id}", ["channel", "gate", "placement", "state_scope", "window_seconds", "summary", "params"],
                optional: ["window_seconds", "summary", "params"]);

            var channel = ParseExposure(RequireScalar(map, "channel", source, $"tools.{id}"), source, $"tools.{id}.channel");
            var gate = ParseGate(RequireSequence(map, "gate", source, $"tools.{id}"), source, $"tools.{id}.gate");
            var placement = ParsePlacement(RequireScalar(map, "placement", source, $"tools.{id}"), source, $"tools.{id}.placement");
            var stateScope = ParseStateScope(RequireScalar(map, "state_scope", source, $"tools.{id}"), source, $"tools.{id}.state_scope");
            ValidatePlacement(id, placement, stateScope, info, gate, source);
            var windowSeconds = ParseWindowSeconds(map, source, $"tools.{id}", gate);
            var hasSummary = map.Children.TryGetValue(new YamlScalarNode("summary"), out var summaryNode);
            string? summary = null;
            if (hasSummary) {
                if (summaryNode is not YamlScalarNode { Value: not null } summaryScalar || string.IsNullOrWhiteSpace(summaryScalar.Value))
                    throw new InvalidOperationException($"工具暴露策略 '{source}' tools.{id}.summary 必须是非空字符串");
                summary = summaryScalar.Value.Trim();
            }
            var hasParams = map.Children.TryGetValue(new YamlScalarNode("params"), out var paramsNode);
            string? toolParams = null;
            if (hasParams) {
                if (paramsNode is not YamlScalarNode { Value: not null } paramsScalar || string.IsNullOrWhiteSpace(paramsScalar.Value))
                    throw new InvalidOperationException($"工具暴露策略 '{source}' tools.{id}.params 必须是非空字符串");
                toolParams = paramsScalar.Value.Trim();
            }

            var rule = tiers[info.Tier];
            if (!rule.Allowed.Contains(channel))
                throw new InvalidOperationException(
                    $"工具暴露策略 '{source}' tools.{id}.channel={ToYaml(channel)} 不在 tier={ToYaml(info.Tier)}.allowed 内");
            if (gate == ToolExposureGate.Always) {
                if (summary is not null)
                    throw new InvalidOperationException(
                        $"工具暴露策略 '{source}' tools.{id} 为常驻工具，不得写 summary（summary 只用于门控工具的追加公告）");
                if (toolParams is not null)
                    throw new InvalidOperationException(
                        $"工具暴露策略 '{source}' tools.{id} 为常驻工具，不得写 params（params 只用于门控工具的追加公告）");
                if (channel == ToolExposure.Mcp && info.Tier == ToolTier.Secondary && !info.IsHost)
                    throw new InvalidOperationException(
                        $"工具暴露策略 '{source}' tools.{id} 不能常驻升 mcp：二级只有 mode: host 的成员可常驻");
            } else {
                if (channel != ToolExposure.Cli)
                    throw new InvalidOperationException(
                        $"工具暴露策略 '{source}' tools.{id} 是门控工具（gate != always），channel 只能是 cli：静态 tool 面不收门控工具，条件暴露走聊天记录追加公告（jcc tool call 调用）");
                if (summary is null)
                    throw new InvalidOperationException(
                        $"工具暴露策略 '{source}' tools.{id} 是门控工具，必须写 summary（追加公告的一句话说明）");
                if (toolParams is null)
                    throw new InvalidOperationException(
                        $"工具暴露策略 '{source}' tools.{id} 是门控工具，必须写 params（追加公告内联的参数表，如 --name string 必填 说明）");
            }
            if (!result.TryAdd(id, new ToolExposureSpec(id, channel, gate, windowSeconds, summary, toolParams,
                    placement, stateScope, info.GroupId)))
                throw new InvalidOperationException($"工具暴露策略 '{source}' tools 重复键 '{id}'");
        }

        var missing = toolInfo.Keys.Where(id => !result.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0) {
            var preview = string.Join(", ", missing.Take(10));
            throw new InvalidOperationException(
                $"工具暴露策略 '{source}' tools 表缺少 {missing.Length} 个工具（全部工具必须逐一登记）: {preview}{(missing.Length > 10 ? " ..." : "")}");
        }
        return result;
    }

    /// <summary>动态工具（宿主内核入口，不在 base/node.yaml 中）：只走聊天记录追加公告 + <c>jcc tool call &lt;id&gt;</c>，绝不进 tools 字段。</summary>
    private static IReadOnlyList<ToolExposureSpec> ParseDynamicTools(
        YamlMappingNode root,
        string source,
        IReadOnlyDictionary<string, ToolTierInfo> toolInfo) {
        if (!root.Children.TryGetValue(new YamlScalarNode("dynamic_tools"), out var node))
            return s_emptyDynamicTools;
        if (node is not YamlMappingNode map)
            throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools 必须是 mapping");
        if (map.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools 不能为空（不需要时删除该节）");

        var result = new List<ToolExposureSpec>(map.Children.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (keyNode, valueNode) in map.Children) {
            var id = RequireKeyScalar(keyNode, source, "dynamic_tools");
            if (toolInfo.ContainsKey(id))
                throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools.{id} 与静态工具 id 冲突");
            if (valueNode is not YamlMappingNode specMap)
                throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools.{id} 必须是 mapping");
            EnsureExactKeys(specMap, source, $"dynamic_tools.{id}", ["channel", "gate", "placement", "state_scope", "summary", "params", "window_seconds"],
                optional: ["window_seconds"]);

            var channel = ParseExposure(RequireScalar(specMap, "channel", source, $"dynamic_tools.{id}"), source, $"dynamic_tools.{id}.channel");
            if (channel != ToolExposure.Cli)
                throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools.{id}.channel 只能是 cli（动态工具永不进 tools 字段，只通过 exec 调用）");
            var gate = ParseGate(RequireSequence(specMap, "gate", source, $"dynamic_tools.{id}"), source, $"dynamic_tools.{id}.gate");
            if (gate == ToolExposureGate.Always)
                throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools.{id} 不能是 always（动态工具只走聊天记录追加公告，必须声明条件门控）");
            var placement = ParsePlacement(RequireScalar(specMap, "placement", source, $"dynamic_tools.{id}"), source, $"dynamic_tools.{id}.placement");
            var stateScope = ParseStateScope(RequireScalar(specMap, "state_scope", source, $"dynamic_tools.{id}"), source, $"dynamic_tools.{id}.state_scope");
            if (placement != ToolPlacement.InProcess || stateScope != ToolStateScope.Session)
                throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools.{id} 必须是 in_process + session（宿主会话状态工具不得跨进程）");
            var windowSeconds = ParseWindowSeconds(specMap, source, $"dynamic_tools.{id}", gate);
            var summary = RequireScalar(specMap, "summary", source, $"dynamic_tools.{id}");
            var toolParams = RequireScalar(specMap, "params", source, $"dynamic_tools.{id}");
            if (!seen.Add(id))
                throw new InvalidOperationException($"工具暴露策略 '{source}' dynamic_tools 重复键 '{id}'");
            result.Add(new ToolExposureSpec(id, channel, gate, windowSeconds, summary, toolParams,
                placement, stateScope, "dynamic"));
        }
        return result;
    }

    private static IReadOnlyDictionary<string, ProfileToolExposure> ParseProfiles(
        YamlMappingNode root,
        string source,
        IReadOnlyDictionary<string, CliGroupEntry> groupById,
        IReadOnlyDictionary<string, ToolTierInfo> toolInfo,
        IReadOnlyDictionary<ToolTier, ToolTierRule> tiers,
        IReadOnlyDictionary<string, ToolExposureSpec> tools) {
        var profilesNode = RequireMapping(root, "profiles", source, "根节点");
        if (profilesNode.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' profiles 不能为空");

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
            var overrides = ParseOverrides(overridesNode, source, $"profiles.{profileName}.overrides", groupById, toolInfo, tiers, tools);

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
        IReadOnlyDictionary<ToolTier, ToolTierRule> tiers,
        IReadOnlyDictionary<string, ToolExposureSpec> tools) {
        var result = new Dictionary<string, ToolExposure>(StringComparer.Ordinal);
        foreach (var (keyNode, valueNode) in overridesNode.Children) {
            var key = RequireKeyScalar(keyNode, source, context);
            if (valueNode is not YamlScalarNode valueScalar)
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context}.{key} 必须是 mcp 或 cli");
            var exposure = ParseExposure(valueScalar.Value ?? "", source, $"{context}.{key}");
            if (tools.TryGetValue(key, out var spec) && spec.Delivery == ToolExposureDelivery.HistoryAppend)
                throw new InvalidOperationException(
                    $"工具暴露策略 '{source}' {context}.{key} 是门控工具，静态面不收（走聊天记录追加公告），不可被 override");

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

    private static ToolExposureGate ParseGate(YamlSequenceNode sequence, string source, string context) {
        if (sequence.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 不能为空（至少一个门控）");
        var gate = ToolExposureGate.None;
        foreach (var item in sequence.Children) {
            if (item is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 含空值或非标量条目");
            var flag = scalar.Value.Trim() switch {
                "always" => ToolExposureGate.Always,
                "on_error" => ToolExposureGate.OnError,
                "within_time_window" => ToolExposureGate.WithinTimeWindow,
                "on_context_map_pointer" => ToolExposureGate.OnContextMapPointer,
                "on_ai_slash_enabled" => ToolExposureGate.OnAiSlashEnabled,
                var other => throw new InvalidOperationException(
                    $"工具暴露策略 '{source}' {context} 含未知门控 '{other}'（可选 always/on_error/within_time_window/on_context_map_pointer/on_ai_slash_enabled）")
            };
            if ((gate & flag) != 0)
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 重复门控 '{scalar.Value.Trim()}'");
            gate |= flag;
        }
        if ((gate & ToolExposureGate.Always) != 0 && gate != ToolExposureGate.Always)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 的 always 不可与其他门控组合");
        return gate;
    }

    private static int? ParseWindowSeconds(YamlMappingNode map, string source, string context, ToolExposureGate gate) {
        var hasWindow = map.Children.TryGetValue(new YamlScalarNode("window_seconds"), out var node);
        var hasTimeWindow = (gate & ToolExposureGate.WithinTimeWindow) != 0;
        if (!hasTimeWindow) {
            if (hasWindow)
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 未声明 within_time_window 时不得写 window_seconds");
            return null;
        }
        if (!hasWindow)
            return null; // 缺省用参数 ToolExposure.GateWindowSeconds
        if (node is not YamlScalarNode scalar || scalar.Value is null
            || !int.TryParse(scalar.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            || seconds <= 0)
            throw new InvalidOperationException(
                $"工具暴露策略 '{source}' {context}.window_seconds 必须是正整数，实际为 '{(node as YamlScalarNode)?.Value}'");
        return seconds;
    }

    private static IReadOnlyDictionary<string, ToolGroupPlacement> ParseGroups(
        YamlMappingNode root,
        string source,
        CliGroupIndex index,
        BaseToolRegistry baseRegistry,
        IReadOnlyDictionary<string, ToolExposureSpec> tools,
        IReadOnlyList<ToolExposureSpec> dynamicTools) {
        var groupsNode = RequireMapping(root, "groups", source, "根节点");
        var members = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) {
            ["primary"] = baseRegistry.All.Select(tool => tool.Id).ToArray(),
            ["dynamic"] = dynamicTools.Select(tool => tool.Id).ToArray()
        };
        foreach (var group in index.Groups)
            members[group.Id] = group.ToolIds;
        var specsById = tools.Values.Concat(dynamicTools).ToDictionary(spec => spec.Id, StringComparer.Ordinal);
        var result = new Dictionary<string, ToolGroupPlacement>(StringComparer.Ordinal);
        foreach (var (keyNode, valueNode) in groupsNode.Children) {
            var id = RequireKeyScalar(keyNode, source, "groups");
            if (!members.TryGetValue(id, out var memberIds))
                throw new InvalidOperationException($"工具暴露策略 '{source}' groups 含未知分组 '{id}'");
            if (valueNode is not YamlMappingNode map)
                throw new InvalidOperationException($"工具暴露策略 '{source}' groups.{id} 必须是 mapping");
            EnsureExactKeys(map, source, $"groups.{id}", ["placements", "state_scopes"]);
            var placements = ParsePlacementSequence(RequireSequence(map, "placements", source, $"groups.{id}"), source, $"groups.{id}.placements");
            var scopes = ParseStateScopeSequence(RequireSequence(map, "state_scopes", source, $"groups.{id}"), source, $"groups.{id}.state_scopes");
            var actualPlacements = memberIds.Select(member => specsById[member].Placement).Distinct().ToList();
            var actualScopes = memberIds.Select(member => specsById[member].StateScope).Distinct().ToList();
            if (!placements.ToHashSet().SetEquals(actualPlacements) || placements.Count != actualPlacements.Count)
                throw new InvalidOperationException(
                    $"工具暴露策略 '{source}' groups.{id}.placements 与组内工具实际放置不一致（声明: {string.Join(",", placements)}；实际: {string.Join(",", actualPlacements)}）");
            if (!scopes.ToHashSet().SetEquals(actualScopes) || scopes.Count != actualScopes.Count)
                throw new InvalidOperationException(
                    $"工具暴露策略 '{source}' groups.{id}.state_scopes 与组内工具实际状态边界不一致（声明: {string.Join(",", scopes)}；实际: {string.Join(",", actualScopes)}）");
            if (!result.TryAdd(id, new ToolGroupPlacement(id, placements, scopes)))
                throw new InvalidOperationException($"工具暴露策略 '{source}' groups 重复键 '{id}'");
        }
        var missingGroups = members.Keys.Where(id => !result.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (missingGroups.Length > 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' groups 缺少分组声明: {string.Join(",", missingGroups)}");
        return result;
    }

    private static void ValidatePlacement(
        string id,
        ToolPlacement placement,
        ToolStateScope stateScope,
        ToolTierInfo info,
        ToolExposureGate gate,
        string source) {
        if (placement == ToolPlacement.Process && stateScope != ToolStateScope.Workspace)
            throw new InvalidOperationException($"工具暴露策略 '{source}' tools.{id} 为 process，state_scope 只能是 workspace（宿主会话状态不得跨进程）");
        if (placement == ToolPlacement.Mcp && stateScope != ToolStateScope.External)
            throw new InvalidOperationException($"工具暴露策略 '{source}' tools.{id} 为 mcp，state_scope 只能是 external");
        if (placement == ToolPlacement.InProcess && stateScope == ToolStateScope.External)
            throw new InvalidOperationException($"工具暴露策略 '{source}' tools.{id} 为 in_process，state_scope 不能是 external");
        // ADR 0267：门控（报错才出现）工具一律归宿主进程内执行，不受原分组 exe 的 local/delegate 实现标记影响（宿主 ErrorRecoveryToolHandlers 负责执行与复核门控）。
        if (gate != ToolExposureGate.Always) {
            if (placement != ToolPlacement.InProcess || stateScope != ToolStateScope.Session)
                throw new InvalidOperationException($"工具暴露策略 '{source}' tools.{id} 是门控工具，必须是 in_process + session（宿主执行入口复核门控）");
            return;
        }
        var expectedPlacement = id == "bash"
            ? ToolPlacement.Process
            : info.Tier == ToolTier.Primary || info.IsHost ? ToolPlacement.InProcess : ToolPlacement.Process;
        if (placement != expectedPlacement)
            throw new InvalidOperationException(
                $"工具暴露策略 '{source}' tools.{id}.placement={ToYaml(placement)} 与实现不一致（实际应为 {ToYaml(expectedPlacement)}：primary/host 只能 in_process，local/delegate 只能 process）");
        var expectedScope = placement == ToolPlacement.InProcess ? ToolStateScope.Session : ToolStateScope.Workspace;
        if (stateScope != expectedScope)
            throw new InvalidOperationException(
                $"工具暴露策略 '{source}' tools.{id}.state_scope={ToYaml(stateScope)} 与 placement={ToYaml(placement)} 不一致（应为 {ToYaml(expectedScope)}）");
    }

    private static IReadOnlyList<ToolPlacement> ParsePlacementSequence(YamlSequenceNode sequence, string source, string context) {
        if (sequence.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 不能为空");
        var list = new List<ToolPlacement>(sequence.Children.Count);
        foreach (var item in sequence.Children) {
            if (item is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 含空值或非标量条目");
            var placement = ParsePlacement(scalar.Value.Trim(), source, context);
            if (list.Contains(placement))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 重复取值 {scalar.Value.Trim()}");
            list.Add(placement);
        }
        return list;
    }

    private static IReadOnlyList<ToolStateScope> ParseStateScopeSequence(YamlSequenceNode sequence, string source, string context) {
        if (sequence.Children.Count == 0)
            throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 不能为空");
        var list = new List<ToolStateScope>(sequence.Children.Count);
        foreach (var item in sequence.Children) {
            if (item is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 含空值或非标量条目");
            var scope = ParseStateScope(scalar.Value.Trim(), source, context);
            if (list.Contains(scope))
                throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 重复取值 {scalar.Value.Trim()}");
            list.Add(scope);
        }
        return list;
    }

    private static ToolPlacement ParsePlacement(string raw, string source, string context) => raw switch {
        "in_process" => ToolPlacement.InProcess,
        "process" => ToolPlacement.Process,
        "mcp" => ToolPlacement.Mcp,
        _ => throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 只能是 in_process / process / mcp，实际为 '{raw}'")
    };

    private static ToolStateScope ParseStateScope(string raw, string source, string context) => raw switch {
        "session" => ToolStateScope.Session,
        "workspace" => ToolStateScope.Workspace,
        "external" => ToolStateScope.External,
        _ => throw new InvalidOperationException($"工具暴露策略 '{source}' {context} 只能是 session / workspace / external，实际为 '{raw}'")
    };

    private sealed record ToolTierInfo(ToolTier Tier, bool IsHost, string GroupId);

    private static IReadOnlyDictionary<string, ToolTierInfo> BuildToolInfo(CliGroupIndex index, BaseToolRegistry baseRegistry) {
        var result = new Dictionary<string, ToolTierInfo>(StringComparer.Ordinal);
        foreach (var tool in baseRegistry.All)
            result[tool.Id] = new ToolTierInfo(ToolTier.Primary, false, "primary");
        foreach (var group in index.Groups) {
            var hostIds = group.HostToolIds.ToHashSet(StringComparer.Ordinal);
            var tier = group.Tier;
            foreach (var id in group.ToolIds) {
                if (!result.TryAdd(id, new ToolTierInfo(tier, hostIds.Contains(id), group.Id)))
                    throw new InvalidOperationException($"工具 id '{id}' 在多个组重复出现，无法解析暴露策略");
            }
        }
        return result;
    }

    private static string ToYaml(ToolPlacement placement) => placement switch {
        ToolPlacement.InProcess => "in_process",
        ToolPlacement.Process => "process",
        _ => "mcp"
    };

    private static string ToYaml(ToolStateScope scope) => scope switch {
        ToolStateScope.Session => "session",
        ToolStateScope.Workspace => "workspace",
        _ => "external"
    };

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

    private static void EnsureExactKeys(
        YamlMappingNode map,
        string source,
        string context,
        IReadOnlyList<string> expected,
        IReadOnlyList<string>? optional = null) {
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
            if (!actual.Contains(key) && (optional is null || !optional.Contains(key)))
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