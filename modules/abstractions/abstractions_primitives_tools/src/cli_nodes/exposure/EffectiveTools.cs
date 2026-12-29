namespace JoinCode.Abstractions.Tools;

/// <summary>生效工具条目 — 暴露解析后的稳定描述（DSG068 §5.2 命名锁定）。</summary>
/// <param name="Id">全局工具 id（运行时注册名）。</param>
/// <param name="Name">协议工具名（一级取 base.yaml 的 name；升级的二级取工具 id）。</param>
/// <param name="Summary">一句话摘要。</param>
/// <param name="Tier">所属层级。</param>
/// <param name="Exposure">生效暴露通道。</param>
public sealed record EffectiveTool(string Id, string Name, string Summary, ToolTier Tier, ToolExposure Exposure);

/// <summary>生效 CLI 组 — 首轮提示词要展示的 exe 目录项（只含仍走 cli 的工具）。</summary>
/// <param name="Id">组 id。</param>
/// <param name="Exe">可执行文件名（不含 .exe）。</param>
/// <param name="Blurb">一句话用途。</param>
/// <param name="ToolIds">仍走 cli 的工具 id（保持 node.yaml 顺序）。</param>
/// <param name="IsolatedCount">不经宿主的工具数 = local + delegate（升级只发生在 host，隔离数不变）。</param>
public sealed record EffectiveCliGroup(string Id, string Exe, string Blurb, IReadOnlyList<string> ToolIds, int IsolatedCount);

/// <summary>
/// DSG068 唯一运行时解析器：把 <c>tool_exposure.yaml</c> + <c>base.yaml</c> + <c>cli_groups.yaml</c>
/// 合成为四个消费方共用的 <see cref="Mcp"/> / <see cref="CliGroups"/> / <see cref="McpServe"/> /
/// <see cref="InvocationHint"/>。消费方不得自行推导。
/// </summary>
public sealed class EffectiveTools {
    private readonly IReadOnlyList<EffectiveTool> _mcp;
    private readonly IReadOnlyList<EffectiveCliGroup> _cliGroups;
    private readonly IReadOnlyDictionary<string, ToolExposure> _exposureByTool;
    private readonly IReadOnlyDictionary<string, string> _groupOfTool;
    private readonly McpServeExposure _mcpServe;

    private EffectiveTools(
        IReadOnlyList<EffectiveTool> mcp,
        IReadOnlyList<EffectiveCliGroup> cliGroups,
        IReadOnlyDictionary<string, ToolExposure> exposureByTool,
        IReadOnlyDictionary<string, string> groupOfTool,
        McpServeExposure mcpServe) {
        _mcp = mcp;
        _cliGroups = cliGroups;
        _exposureByTool = exposureByTool;
        _groupOfTool = groupOfTool;
        _mcpServe = mcpServe;
    }

    /// <summary>默认清单 + 当前进程开关解析指定 profile（未启用组裁剪时视为全部已启用组）。</summary>
    /// <param name="profileName">profile 名（必须在 tool_exposure.yaml 的 profiles 中登记）。</param>
    /// <returns>生效工具视图。</returns>
    public static EffectiveTools Resolve(string profileName) =>
        Resolve(ToolExposureManifest.LoadDefault(), profileName, enabledGroups: null, overrideEnabled: null);

    /// <summary>
    /// 按进程当前 profile 上下文解析（<see cref="ToolExposureContext"/>，由 ProfileManager 维护）；
    /// 供拿不到 profile 名的 provider 使用。
    /// </summary>
    /// <returns>当前 profile 的生效工具视图。</returns>
    public static EffectiveTools ResolveCurrent() =>
        Resolve(ToolExposureManifest.LoadDefault(), ToolExposureContext.ProfileName,
            ToolExposureContext.EnabledGroups, overrideEnabled: null);

    /// <summary>
    /// 协议 tools 字段里单个生效工具的统一定语（三个 provider 共用）：
    /// 一级工具走 <see cref="BaseToolRegistry.Describe(CliToolDescriptor, ToolExecutionPolicy?)"/>；
    /// 被升为 mcp 的二级/三级工具用其组摘要 + 执行位后缀。
    /// </summary>
    /// <param name="tool">生效工具。</param>
    /// <param name="registry">基础工具注册表（查一级工具描述）。</param>
    /// <param name="policy">执行语义注册表；null 时用共享实例。</param>
    /// <returns>摘要 + 执行位后缀。</returns>
    public static string DescribeForProtocol(EffectiveTool tool, BaseToolRegistry registry, ToolExecutionPolicy? policy = null) {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(registry);
        var descriptor = registry.Get(tool.Id);
        if (descriptor is not null)
            return BaseToolRegistry.Describe(descriptor, policy);
        var resolved = policy ?? ToolExecutionPolicyDefaults.Current;
        return ToolExecutionClassText.AppendToDescription(tool.Summary, resolved.ResolveByToolId(tool.Id));
    }

    /// <summary>按 id 建索引（三个 provider 过滤 kernel 函数共用）。</summary>
    /// <param name="tools">工具列表。</param>
    /// <returns>id → 生效工具。</returns>
    public static Dictionary<string, EffectiveTool> IndexById(IReadOnlyList<EffectiveTool> tools) {
        ArgumentNullException.ThrowIfNull(tools);
        var index = new Dictionary<string, EffectiveTool>(tools.Count, StringComparer.Ordinal);
        foreach (var tool in tools)
            index[tool.Id] = tool;
        return index;
    }

    /// <summary>
    /// 从显式清单解析（测试 / 调用方传入 profile 已启用工具组时使用）。
    /// </summary>
    /// <param name="manifest">已校验的暴露策略清单。</param>
    /// <param name="profileName">profile 名。</param>
    /// <param name="enabledGroups">当前 profile 已启用的 tool-groups 组 id；null 表示全部组。</param>
    /// <param name="overrideEnabled">
    /// 是否启用 overrides 与 first_prompt.cli_groups；null 时读开关
    /// <c>JCC_TOOL_EXPOSURE_OVERRIDE</c>（DSG068 D7）。
    /// </param>
    /// <returns>生效工具视图。</returns>
    public static EffectiveTools Resolve(
        ToolExposureManifest manifest,
        string profileName,
        IReadOnlyList<string>? enabledGroups = null,
        bool? overrideEnabled = null) {
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(profileName))
            throw new ArgumentException("profileName 不能为空", nameof(profileName));
        if (!manifest.Profiles.TryGetValue(profileName, out var profile))
            throw new InvalidOperationException($"tool_exposure.yaml 未登记 profile '{profileName}'");

        var useOverrides = overrideEnabled ?? FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureOverride);
        var index = CliGroupIndex.LoadDefault();
        var baseRegistry = BaseToolRegistry.LoadDefault();

        var enabledSet = enabledGroups is null
            ? null
            : enabledGroups.ToHashSet(StringComparer.Ordinal);

        // 1) 每个工具先取 tier 默认曝光，再叠加 profile overrides（组级只升 host 成员）。
        var exposureByTool = new Dictionary<string, ToolExposure>(StringComparer.Ordinal);
        var groupOfTool = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var tool in baseRegistry.All)
            exposureByTool[tool.Id] = manifest.Tiers[ToolTier.Primary].Exposure;
        foreach (var group in index.Groups) {
            var tierExposure = manifest.Tiers[group.Tier].Exposure;
            foreach (var id in group.ToolIds) {
                exposureByTool[id] = tierExposure;
                groupOfTool[id] = group.Id;
            }
        }

        if (useOverrides) {
            var groupById = index.Groups.ToDictionary(group => group.Id, StringComparer.Ordinal);
            foreach (var (key, value) in profile.Overrides) {
                if (groupById.TryGetValue(key, out var group)) {
                    if (value == ToolExposure.Mcp) {
                        // 组级 mcp 只升 mode: host 成员；local / delegate 保持 cli（DSG068 D5）。
                        foreach (var hostId in group.HostToolIds)
                            exposureByTool[hostId] = ToolExposure.Mcp;
                    } else {
                        foreach (var id in group.ToolIds)
                            exposureByTool[id] = ToolExposure.Cli;
                    }
                } else {
                    exposureByTool[key] = value;
                }
            }
        }

        // 2) Mcp：一级按 base.yaml 顺序在前，其余按 cli_groups 组序 + node 工具序。
        var mcp = new List<EffectiveTool>();
        foreach (var tool in baseRegistry.All) {
            if (exposureByTool[tool.Id] == ToolExposure.Mcp)
                mcp.Add(new EffectiveTool(tool.Id, tool.Name, tool.Summary, ToolTier.Primary, ToolExposure.Mcp));
        }
        foreach (var group in index.Groups) {
            foreach (var id in group.ToolIds) {
                if (exposureByTool[id] == ToolExposure.Mcp)
                    mcp.Add(new EffectiveTool(id, id, group.Blurb, group.Tier, ToolExposure.Mcp));
            }
        }

        // DSG084：条件暴露 1 个通用斜杠入口（不是 97 个命令）；检索工具默认不可见，
        // 仅当本进程成功注入 map 指针后才进入模型工具面。
        if (JccAiContextMapMode.AiSlashEnabled) {
            mcp.Add(new EffectiveTool("slash_call", "slash_call",
                "Queue an allow-listed slash command (currently only compact) for in-process execution at turn end in the current session",
                ToolTier.Secondary, ToolExposure.Mcp));
        }
        if (JccAiContextMapMode.Retrieval && JccContextMapRuntime.PointerInjected) {
            mcp.Add(new EffectiveTool("recall_map", "recall_map",
                "Read the session context map by map_id (root summary, child ids, or original message fragments) to recover archived details",
                ToolTier.Secondary, ToolExposure.Mcp));
        }

        // 3) CliGroups：profile 已启用组 ∩ first_prompt.cli_groups；升级后空组不出现；隔离数不变。
        var promptAllowedGroups = useOverrides && !profile.CliGroupsAll
            ? profile.CliGroups.ToHashSet(StringComparer.Ordinal)
            : null;
        var cliGroups = new List<EffectiveCliGroup>();
        foreach (var group in index.Groups) {
            if (enabledSet is not null && !enabledSet.Contains(group.Id)) continue;
            if (promptAllowedGroups is not null && !promptAllowedGroups.Contains(group.Id)) continue;
            var toolIds = group.ToolIds.Where(id => exposureByTool[id] == ToolExposure.Cli).ToArray();
            if (toolIds.Length == 0) continue;
            cliGroups.Add(new EffectiveCliGroup(group.Id, group.Exe, group.Blurb, toolIds, group.LocalCount + group.DelegateCount));
        }

        return new EffectiveTools(
            mcp,
            cliGroups,
            exposureByTool,
            groupOfTool,
            manifest.McpServe);
    }

    /// <summary>进入首轮模型 tools 字段的工具（默认恰 4 个一级工具，按 base.yaml 顺序）。</summary>
    public IReadOnlyList<EffectiveTool> Mcp => _mcp;

    /// <summary>仍在 CLI 通道的组（只含 cli 工具；空组不出现）。</summary>
    public IReadOnlyList<EffectiveCliGroup> CliGroups => _cliGroups;

    /// <summary>jcc 作为 MCP 服务端时 tools/list 的口径（与模型 tools 字段解耦）。</summary>
    public McpServeExposure McpServe => _mcpServe;

    /// <summary>查询工具当前生效的暴露通道；未知工具 id 抛错。</summary>
    /// <param name="toolId">工具 id。</param>
    /// <returns>生效暴露方式。</returns>
    public ToolExposure ExposureOf(string toolId) {
        if (_exposureByTool.TryGetValue(toolId, out var exposure))
            return exposure;
        throw new InvalidOperationException($"未知工具 id '{toolId}'，无法解析暴露通道");
    }

    /// <summary>
    /// 按当前暴露通道生成统一的调用句式（DSG068 D8）：mcp → 原生调用；cli → 用 bash 执行
    /// <c>jcc tool call &lt;组&gt; &lt;id&gt;</c>。控制提示词不得再手写工具名句式。
    /// </summary>
    /// <param name="toolId">工具 id。</param>
    /// <returns>调用提示。</returns>
    public string InvocationHint(string toolId) {
        var exposure = ExposureOf(toolId);
        if (exposure == ToolExposure.Mcp)
            return $"直接调用原生工具 {toolId}";
        if (!_groupOfTool.TryGetValue(toolId, out var groupId))
            throw new InvalidOperationException($"工具 '{toolId}' 不属于任何 CLI 组，无法生成 CLI 调用提示");
        return $"用 bash 执行 `jcc tool call {groupId} {toolId}`";
    }
}