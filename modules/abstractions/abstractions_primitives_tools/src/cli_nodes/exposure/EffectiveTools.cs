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

/// <summary>工具暴露解析选项（ADR 0266）— 测试/探针可注入运行期信号与门控开关；null 字段取进程开关与实时信号。</summary>
public sealed record ToolExposureResolveOptions {
    /// <summary>门控运行期信号；null 时用 <see cref="ToolExposureRuntime.Capture"/> 抓取实时信号。</summary>
    public ToolExposureSignal? Signal { get; init; }

    /// <summary>逐工具门控总开关；null 时读 <see cref="JccFeatureFlag.ToolExposureGate"/>。</summary>
    public bool? GateEnabled { get; init; }

    /// <summary>报错条件子开关；null 时读 <see cref="JccFeatureFlag.ToolExposureGateOnError"/>。</summary>
    public bool? GateOnError { get; init; }

    /// <summary>时间窗口条件子开关；null 时读 <see cref="JccFeatureFlag.ToolExposureGateTimeWindow"/>。</summary>
    public bool? GateTimeWindow { get; init; }
}

/// <summary>
/// DSG068 → ADR 0266 唯一运行时解析器：把 <c>tool_exposure.yaml</c>（层级规则 + 逐工具通道与门控 +
/// 动态工具 + profile 差异）+ <c>base.yaml</c> + <c>cli_groups.yaml</c> + 运行期门控信号
/// 合成为四个消费方共用的 <see cref="Mcp"/> / <see cref="CliGroups"/> / <see cref="McpServe"/> /
/// <see cref="InvocationHint"/>。消费方不得自行推导。
/// </summary>
public sealed class EffectiveTools {
    private static readonly int s_defaultGateWindowSeconds = FeatureFlagCatalog.GetInt("ToolExposure.GateWindowSeconds");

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
    /// <param name="options">门控信号与开关注入（ADR 0266）；null 时读进程开关与实时信号。</param>
    /// <returns>生效工具视图。</returns>
    public static EffectiveTools Resolve(
        ToolExposureManifest manifest,
        string profileName,
        IReadOnlyList<string>? enabledGroups = null,
        bool? overrideEnabled = null,
        ToolExposureResolveOptions? options = null) {
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(profileName))
            throw new ArgumentException("profileName 不能为空", nameof(profileName));
        if (!manifest.Profiles.TryGetValue(profileName, out var profile))
            throw new InvalidOperationException($"tool_exposure.yaml 未登记 profile '{profileName}'");

        var useOverrides = overrideEnabled ?? FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureOverride);
        var useGates = options?.GateEnabled ?? FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGate);
        var gateOnError = options?.GateOnError ?? FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGateOnError);
        var gateTimeWindow = options?.GateTimeWindow ?? FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGateTimeWindow);
        var signal = options?.Signal ?? ToolExposureRuntime.Capture();
        var index = CliGroupIndex.LoadDefault();
        var baseRegistry = BaseToolRegistry.LoadDefault();

        var enabledSet = enabledGroups is null
            ? null
            : enabledGroups.ToHashSet(StringComparer.Ordinal);

        // 1) 每个工具先取通道：门控开且有逐工具表 → 表内 channel（门控未开则整条隐藏）；否则 tier 默认。
        var exposureByTool = new Dictionary<string, ToolExposure>(StringComparer.Ordinal);
        var groupOfTool = new Dictionary<string, string>(StringComparer.Ordinal);
        var hiddenByGate = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in baseRegistry.All)
            exposureByTool[tool.Id] = ResolveChannel(tool.Id, ToolTier.Primary, manifest, useGates, signal, gateOnError, gateTimeWindow, hiddenByGate);
        foreach (var group in index.Groups) {
            foreach (var id in group.ToolIds) {
                exposureByTool[id] = ResolveChannel(id, group.Tier, manifest, useGates, signal, gateOnError, gateTimeWindow, hiddenByGate);
                groupOfTool[id] = group.Id;
            }
        }

        // 2) 再叠加 profile overrides（组级只升 host 成员）。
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

        // 3) Mcp：一级按 base.yaml 顺序在前，其余按 cli_groups 组序 + node 工具序；门控隐藏的整条不出现。
        var mcp = new List<EffectiveTool>();
        foreach (var tool in baseRegistry.All) {
            if (!hiddenByGate.Contains(tool.Id) && exposureByTool[tool.Id] == ToolExposure.Mcp)
                mcp.Add(new EffectiveTool(tool.Id, tool.Name, tool.Summary, ToolTier.Primary, ToolExposure.Mcp));
        }
        foreach (var group in index.Groups) {
            foreach (var id in group.ToolIds) {
                if (!hiddenByGate.Contains(id) && exposureByTool[id] == ToolExposure.Mcp)
                    mcp.Add(new EffectiveTool(id, id, group.Blurb, group.Tier, ToolExposure.Mcp));
            }
        }

        // 4) 动态工具（ADR 0266）：manifest.DynamicTools 按门控评估（slash_call / recall_map 由此 YAML 化）；
        //    门控总开关关闭走 DSG068/DSG084 遗留硬编码分支，保证回退逐字节一致。
        if (useGates) {
            foreach (var dynamicTool in manifest.DynamicTools) {
                if (!EvaluateGate(dynamicTool, signal, gateOnError, gateTimeWindow, s_defaultGateWindowSeconds))
                    continue;
                mcp.Add(new EffectiveTool(dynamicTool.Id, dynamicTool.Id, dynamicTool.Summary ?? string.Empty,
                    ToolTier.Secondary, dynamicTool.Channel));
            }
        } else {
            AddLegacyDynamicTools(mcp);
        }

        // 5) CliGroups：profile 已启用组 ∩ first_prompt.cli_groups；升级/门控隐藏后空组不出现；隔离数不变。
        var promptAllowedGroups = useOverrides && !profile.CliGroupsAll
            ? profile.CliGroups.ToHashSet(StringComparer.Ordinal)
            : null;
        var cliGroups = new List<EffectiveCliGroup>();
        foreach (var group in index.Groups) {
            if (enabledSet is not null && !enabledSet.Contains(group.Id)) continue;
            if (promptAllowedGroups is not null && !promptAllowedGroups.Contains(group.Id)) continue;
            var toolIds = group.ToolIds
                .Where(id => !hiddenByGate.Contains(id) && exposureByTool[id] == ToolExposure.Cli)
                .ToArray();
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

    /// <summary>解析单个工具的通道，并在门控未开时记入隐藏集合（ADR 0266）。</summary>
    private static ToolExposure ResolveChannel(
        string toolId,
        ToolTier tier,
        ToolExposureManifest manifest,
        bool useGates,
        ToolExposureSignal signal,
        bool gateOnError,
        bool gateTimeWindow,
        HashSet<string> hiddenByGate) {
        if (useGates && manifest.Tools.TryGetValue(toolId, out var spec)) {
            if (!EvaluateGate(spec, signal, gateOnError, gateTimeWindow, s_defaultGateWindowSeconds)) {
                hiddenByGate.Add(toolId);
            }
            return spec.Channel;
        }
        return manifest.Tiers[tier].Exposure;
    }

    /// <summary>
    /// 判定单个工具的暴露门控是否打开（ADR 0266）— 组合门控解释为「同时满足」。
    /// <list type="bullet">
    /// <item><c>OnError</c>：子开关关闭或错误信号未置位（或无失败时刻）→ 关闭。</item>
    /// <item><c>OnContextMapPointer</c> / <c>OnAiSlashEnabled</c>：对应运行期条件不满足 → 关闭。</item>
    /// <item><c>WithinTimeWindow</c>：子开关打开时，窗口起点取触发门控的事件时刻（多个取最新；无触发门控取进程起点），
    /// 超过 <see cref="ToolExposureSpec.WindowSeconds"/>（缺省 <paramref name="defaultWindowSeconds"/>）→ 关闭。</item>
    /// </list>
    /// </summary>
    /// <param name="spec">工具暴露说明。</param>
    /// <param name="signal">运行期信号快照。</param>
    /// <param name="gateOnError">报错条件子开关是否打开。</param>
    /// <param name="gateTimeWindow">时间窗口条件子开关是否打开。</param>
    /// <param name="defaultWindowSeconds">未声明 window_seconds 时的默认窗口秒数。</param>
    /// <returns>门控打开返回 true。</returns>
    internal static bool EvaluateGate(
        ToolExposureSpec spec,
        ToolExposureSignal signal,
        bool gateOnError,
        bool gateTimeWindow,
        int defaultWindowSeconds) {
        var gate = spec.Gate;
        if (gate == ToolExposureGate.Always)
            return true;

        if ((gate & ToolExposureGate.OnError) != 0) {
            if (!gateOnError || !signal.ErrorActive || signal.LastErrorAt is null)
                return false;
        }
        if ((gate & ToolExposureGate.OnContextMapPointer) != 0 && !signal.PointerInjected)
            return false;
        if ((gate & ToolExposureGate.OnAiSlashEnabled) != 0 && !signal.AiSlashEnabled)
            return false;

        if (gateTimeWindow && (gate & ToolExposureGate.WithinTimeWindow) != 0) {
            var anchor = ResolveGateAnchor(gate, signal);
            if (anchor is null)
                return false;
            var windowSeconds = spec.WindowSeconds ?? defaultWindowSeconds;
            if (signal.Now - anchor.Value > TimeSpan.FromSeconds(windowSeconds))
                return false;
        }
        return true;
    }

    /// <summary>窗口起点 — 取门控内各触发条件事件时刻的最新值；无触发条件时取进程起点。</summary>
    private static DateTimeOffset? ResolveGateAnchor(ToolExposureGate gate, ToolExposureSignal signal) {
        DateTimeOffset? anchor = null;
        if ((gate & ToolExposureGate.OnError) != 0)
            anchor = Latest(anchor, signal.LastErrorAt);
        if ((gate & ToolExposureGate.OnContextMapPointer) != 0)
            anchor = Latest(anchor, signal.PointerInjectedAt ?? signal.Epoch);
        if ((gate & ToolExposureGate.OnAiSlashEnabled) != 0)
            anchor = Latest(anchor, signal.Epoch);
        return anchor ?? signal.Epoch;
    }

    private static DateTimeOffset? Latest(DateTimeOffset? current, DateTimeOffset? candidate) =>
        candidate is null ? current : current is null || candidate > current ? candidate : current;

    /// <summary>DSG068/DSG084 遗留动态入口（仅门控总开关关闭时生效）— 回退路径与 ADR 0266 之前逐字节一致。</summary>
    private static void AddLegacyDynamicTools(List<EffectiveTool> mcp) {
        if (JccAiContextMapMode.AiSlashEnabled) {
            mcp.Add(new EffectiveTool("slash_call", "slash_call",
                "Queue an allow-listed slash command (only compact) for in-process execution at turn end; pass raw arguments.",
                ToolTier.Secondary, ToolExposure.Mcp));
        }
        if (JccAiContextMapMode.Retrieval && JccContextMapRuntime.PointerInjected) {
            mcp.Add(new EffectiveTool("recall_map", "recall_map",
                "Read the session context map by map_id (root summary, child ids, or original message fragments) to recover archived details",
                ToolTier.Secondary, ToolExposure.Mcp));
        }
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