namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具执行位 —— 前台"要不要等"这一维度的取值（ADR 0173）。
/// <para>与 <see cref="CliExecutionMode"/>（local/delegate/host，回答"进程在哪跑"）正交：
/// 在另一个 exe 里跑（delegate）照样会被宿主 await，进程隔离不等于不阻塞。</para>
/// </summary>
public enum ToolExecutionClass {
    /// <summary>控制面：起停/查询/发消息/列举，必须毫秒级返回。阻塞即 bug。</summary>
    Control,

    /// <summary>结果必需：模型没有结果就无法决定下一步，前台等待且不设预算。</summary>
    Sync,

    /// <summary>允许前台等一小段，到点转后台并返回句柄。</summary>
    Bounded,

    /// <summary>长跑天生可等：起 task 即返回句柄，完成后回灌主代理。</summary>
    Backend
}

/// <summary>
/// 单个 (group, tool) 解析出的执行语义。
/// </summary>
/// <param name="Execution">执行位。</param>
/// <param name="SyncBudget">前台同步等待上界；<see cref="ToolExecutionClass.Sync"/> 与
/// <see cref="ToolExecutionClass.Control"/> 不使用该值（返回 <see cref="TimeSpan.Zero"/>）。</param>
public sealed record ToolExecutionResolution(ToolExecutionClass Execution, TimeSpan SyncBudget) {
    /// <summary>是否需要前台等待上界。</summary>
    public bool UsesBudget => Execution is ToolExecutionClass.Bounded or ToolExecutionClass.Backend;
}

/// <summary>
/// 执行位的唯一文本渲染 —— 提示词、基础工具描述、宿主展示共用同一份措辞（ADR 0220）。
/// <para>存在理由：模型看到的"会不会卡住"与宿主展示的"这是后台工具"必须是同一句话；
/// 各处自己拼字符串，迟早出现"提示词说 sync、面板说后台"的自相矛盾。</para>
/// </summary>
public static class ToolExecutionClassText {
    /// <summary>注册表里使用的档位记号（control / sync / bounded / backend）。</summary>
    /// <param name="execution">执行位。</param>
    /// <returns>小写记号。</returns>
    public static string Token(ToolExecutionClass execution) => execution switch {
        ToolExecutionClass.Control => "control",
        ToolExecutionClass.Sync => "sync",
        ToolExecutionClass.Bounded => "bounded",
        _ => "backend"
    };

    /// <summary>
    /// 面向模型的一句话说明 —— 直接回答"这次调用会不会让我卡住"。
    /// </summary>
    /// <param name="resolution">解析结果（含预算）。</param>
    /// <returns>形如 <c>sync｜前台等待，结果立即可用</c> 的短句。</returns>
    public static string ModelLabel(ToolExecutionResolution resolution) {
        ArgumentNullException.ThrowIfNull(resolution);
        return resolution.Execution switch {
            ToolExecutionClass.Control => "control｜毫秒级控制面，可连续调用",
            ToolExecutionClass.Sync => "sync｜前台等待，结果立即可用",
            ToolExecutionClass.Bounded => $"bounded {Seconds(resolution.SyncBudget)}｜前台最多等这么久，超时转后台并返回 task_id",
            _ => "backend｜立即返回 task_id，结果稍后自动送回"
        };
    }

    /// <summary>渲染预算秒数（整分钟用 m 表达，减少提示词体积）。</summary>
    /// <param name="budget">预算。</param>
    /// <returns>形如 <c>60s</c> / <c>2m</c> / <c>1m30s</c>。</returns>
    public static string Seconds(TimeSpan budget) {
        var total = (int)Math.Round(budget.TotalSeconds, MidpointRounding.AwayFromZero);
        if (total <= 0) {
            return "0s";
        }
        if (total % 60 == 0) {
            return $"{total / 60}m";
        }
        return total < 60 ? $"{total}s" : $"{total / 60}m{total % 60}s";
    }

    /// <summary>提示词/帮助里的紧凑标签 —— 只讲档位，bounded 额外带预算，避免每行重复长文案。</summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>形如 <c>〔bounded 2m〕</c> / <c>〔sync〕</c>。</returns>
    public static string InlineTag(ToolExecutionResolution resolution) {
        ArgumentNullException.ThrowIfNull(resolution);
        var value = resolution.Execution is ToolExecutionClass.Bounded
            ? $"bounded {Seconds(resolution.SyncBudget)}"
            : Token(resolution.Execution);
        return $"〔{value}〕";
    }

    /// <summary>模型可见描述的统一定语 —— 摘要讲“做什么”，后缀讲“会不会等”。</summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>形如 <c>\n执行位：bounded 2m｜…</c>。</returns>
    public static string DescriptionSuffix(ToolExecutionResolution resolution) =>
        "\n执行位：" + ModelLabel(resolution) + AllBackgroundHint();

    /// <summary>全后台模式的启动方式提示 —— 静态执行位只作为等待建议，不改变后台启动事实。</summary>
    /// <returns>全后台时返回提示；关闭时为空串。</returns>
    public static string AllBackgroundHint() =>
        FeatureFlagCatalog.GetBool("AllBackground")
            ? "\n启动方式：后台（立即返回 task_id；需要结果用 tool_task_wait，不会无限阻塞）"
            : string.Empty;

    /// <summary>把执行语义后缀追加到已有描述，供基础工具和动态 MCP 工具共用。</summary>
    /// <param name="description">原描述，可空。</param>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>带执行位后缀的描述。</returns>
    public static string AppendToDescription(string? description, ToolExecutionResolution resolution) =>
        (description ?? string.Empty) + DescriptionSuffix(resolution);

    /// <summary>把已渲染的执行位标签追加到已有描述，供宿主/GUI/ToolInfo 消费。</summary>
    /// <param name="description">原描述，可空。</param>
    /// <param name="executionLabel">完整执行位标签；空值时原样返回。</param>
    /// <returns>带执行位后缀的描述。</returns>
    public static string AppendLabelToDescription(string? description, string? executionLabel) =>
        string.IsNullOrWhiteSpace(executionLabel)
            ? description ?? string.Empty
            : (description ?? string.Empty) + "\n执行位：" + executionLabel + AllBackgroundHint();
}

/// <summary>
/// 进程级缓存的执行语义注册表 —— 内嵌资源只解析一次（ADR 0220）。
/// <para>提示词构建、基础工具描述、工具注册表三处都要按工具名解析执行位，
/// 每处各自 <c>LoadExecutionPolicyWithToolIndexFromResources()</c> 会把 YAML 反复读进内存。</para>
/// </summary>
public static class ToolExecutionPolicyDefaults {
    private static readonly Lazy<ToolExecutionPolicy> Instance = new(
        () => NodeManifestLoader.LoadExecutionPolicyWithToolIndexFromResources(),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>唯一共享实例。</summary>
    public static ToolExecutionPolicy Current => Instance.Value;
}

/// <summary>
/// 执行语义注册表（<c>resources/tools/tool_execution.yaml</c>）的解析与查询。
/// <para>存在理由：工具的"在哪跑"（node.yaml 的 mode）、"能做什么"（policies 的 effect）都已登记，
/// 唯独"前台要不要等"没有任何登记面 —— 结果是每个工具在代码里各写各的同步/后台默认，
/// 无法审计、无法 Review、无法回答"到底还有多少工具会阻塞主回合"。</para>
/// <para>解析从严：未知 execution 取值、缺 schema_version、bounded/backend 无预算，全部直接抛错，
/// 不做静默兜底 —— 静默兜底会让"登记了"和"没登记"看起来一样。</para>
/// </summary>
public sealed class ToolExecutionPolicy {
    private const string ExecutionControl = "control";
    private const string ExecutionSync = "sync";
    private const string ExecutionBounded = "bounded";
    private const string ExecutionBackend = "backend";

    private readonly ToolExecutionClass _defaultExecution;
    private readonly TimeSpan _defaultBudget;
    private readonly Dictionary<string, ToolExecutionClass> _groupExecution;
    private readonly Dictionary<string, TimeSpan> _groupBudget;
    private readonly Dictionary<string, ToolExecutionClass> _toolExecution;
    private readonly Dictionary<string, TimeSpan> _toolBudget;
    private readonly Dictionary<string, string> _toolToGroup;
    private readonly ToolExecutionClass _unregisteredExecution;
    private readonly TimeSpan _unregisteredBudget;

    private ToolExecutionPolicy(
        ToolExecutionClass defaultExecution,
        TimeSpan defaultBudget,
        Dictionary<string, ToolExecutionClass> groupExecution,
        Dictionary<string, TimeSpan> groupBudget,
        Dictionary<string, ToolExecutionClass> toolExecution,
        Dictionary<string, TimeSpan> toolBudget,
        ToolExecutionClass unregisteredExecution,
        TimeSpan unregisteredBudget,
        Dictionary<string, string>? toolToGroup = null) {
        _defaultExecution = defaultExecution;
        _defaultBudget = defaultBudget;
        _groupExecution = groupExecution;
        _groupBudget = groupBudget;
        _toolExecution = toolExecution;
        _toolBudget = toolBudget;
        _unregisteredExecution = unregisteredExecution;
        _unregisteredBudget = unregisteredBudget;
        _toolToGroup = toolToGroup ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>全局默认执行位（未登记组/工具时使用）。</summary>
    public ToolExecutionClass DefaultExecution => _defaultExecution;

    /// <summary>
    /// 全局默认预算 —— 恒为 <see cref="TimeSpan.Zero"/>：预算必须由组或工具显式声明，
    /// 不提供全局兜底值（兜底会把"没想清楚等多久"掩盖成一个看起来合理的数字）。
    /// </summary>
    public TimeSpan DefaultSyncBudget => _defaultBudget;

    /// <summary>组级默认执行位（只含显式登记的组）。</summary>
    public IReadOnlyDictionary<string, ToolExecutionClass> GroupExecution => _groupExecution;

    /// <summary>工具级覆盖条数（组级默认之外的显式登记）。</summary>
    public int ToolOverrideCount => _toolExecution.Count;

    /// <summary>未登记工具的执行位（MCP / 插件 / 外部动态工具）。</summary>
    public ToolExecutionClass UnregisteredExecution => _unregisteredExecution;

    /// <summary>未登记工具的前台上界；非 bounded/backend 时为零。</summary>
    public TimeSpan UnregisteredBudget => _unregisteredBudget;

    /// <summary>未登记工具的执行语义 —— 与 <see cref="ResolveByToolId"/> 的回退结果同源。</summary>
    public ToolExecutionResolution UnregisteredResolution =>
        new(_unregisteredExecution, BudgetOrZero(_unregisteredExecution, _unregisteredBudget));

    /// <summary>
    /// 解析 YAML 文本 —— 缺 schema_version / 取值非法 / 缺预算都直接抛。
    /// </summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（文件路径或资源名），用于报错定位。</param>
    public static ToolExecutionPolicy Parse(string yaml, string source) {
        if (string.IsNullOrWhiteSpace(yaml))
            throw new InvalidOperationException($"执行语义注册表 '{source}' 为空");

        var root = LoadRootMapping(yaml, source);
        ValidateSchemaVersion(root, source);

        var defaultExecution = ToolExecutionClass.Sync;
        var defaultBudget = TimeSpan.Zero;
        ReadDefaults(root, source, ref defaultExecution, ref defaultBudget);

        var unregisteredExecution = defaultExecution;
        var unregisteredBudget = defaultBudget;
        ReadUnregistered(root, source, ref unregisteredExecution, ref unregisteredBudget);

        var groupExecution = new Dictionary<string, ToolExecutionClass>(StringComparer.Ordinal);
        var groupBudget = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        var toolExecution = new Dictionary<string, ToolExecutionClass>(StringComparer.Ordinal);
        var toolBudget = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        ReadGroups(root, source, defaultExecution, defaultBudget, groupExecution, groupBudget, toolExecution, toolBudget);
        ValidateBudgets(source, groupExecution, groupBudget, toolExecution, toolBudget, unregisteredExecution, unregisteredBudget);
        return new ToolExecutionPolicy(
            defaultExecution, defaultBudget, groupExecution, groupBudget, toolExecution, toolBudget,
            unregisteredExecution, unregisteredBudget);
    }

    private static YamlMappingNode LoadRootMapping(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml));
        } catch (YamlException ex) {
            throw new InvalidOperationException($"执行语义注册表 '{source}' YAML 解析失败: {ex.Message}", ex);
        }
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidOperationException($"执行语义注册表 '{source}' 根节点必须是 mapping");
        return root;
    }

    private static void ValidateSchemaVersion(YamlMappingNode root, string source) {
        // schema_version 必填：没有版本号的注册表一旦被旧版解析器读到，会静默退化成本 ADR 之前的行为。
        var schemaVersion = ReadScalar(root, "schema_version");
        if (string.IsNullOrWhiteSpace(schemaVersion))
            throw new InvalidOperationException($"执行语义注册表 '{source}' 缺少 schema_version");
        if (!int.TryParse(schemaVersion, out var parsedVersion) || parsedVersion != 1)
            throw new InvalidOperationException($"执行语义注册表 '{source}' schema_version 只支持 1，实际为 '{schemaVersion}'");
    }

    private static void ReadDefaults(YamlMappingNode root, string source, ref ToolExecutionClass defaultExecution, ref TimeSpan defaultBudget) {
        if (ReadMapping(root, "defaults") is not { } defaults) return;
        var rawDefaultExecution = ReadScalar(defaults, "execution");
        if (!string.IsNullOrWhiteSpace(rawDefaultExecution))
            defaultExecution = ParseClass(rawDefaultExecution, source, "defaults");
        var rawDefaultBudget = ReadScalar(defaults, "sync_budget_seconds");
        if (!string.IsNullOrWhiteSpace(rawDefaultBudget))
            defaultBudget = ParseSeconds(rawDefaultBudget, source, "defaults");
    }

    /// <summary>
    /// 读取"未登记工具"策略 —— 只对 <c>cli_groups.yaml</c> 索引里查不到的工具生效。
    /// <para>缺省沿用 <c>defaults</c>（兼容旧注册表）；真实注册表必须显式声明，
    /// 由门禁脚本校验，避免"漏写"看起来和"没登记"一样。</para>
    /// </summary>
    private static void ReadUnregistered(
        YamlMappingNode root, string source,
        ref ToolExecutionClass unregisteredExecution, ref TimeSpan unregisteredBudget) {
        if (ReadMapping(root, "unregistered") is not { } unregistered) return;
        var rawExecution = ReadScalar(unregistered, "execution");
        if (!string.IsNullOrWhiteSpace(rawExecution))
            unregisteredExecution = ParseClass(rawExecution, source, "unregistered");
        var rawBudget = ReadScalar(unregistered, "sync_budget_seconds");
        if (!string.IsNullOrWhiteSpace(rawBudget))
            unregisteredBudget = ParseSeconds(rawBudget, source, "unregistered");
    }

    private static void ReadGroups(
        YamlMappingNode root, string source, ToolExecutionClass defaultExecution, TimeSpan defaultBudget,
        Dictionary<string, ToolExecutionClass> groupExecution, Dictionary<string, TimeSpan> groupBudget,
        Dictionary<string, ToolExecutionClass> toolExecution, Dictionary<string, TimeSpan> toolBudget) {
        foreach (var groupNode in ReadSequence(root, "groups").OfType<YamlMappingNode>()) {
            var groupId = ReadScalar(groupNode, "id");
            if (string.IsNullOrWhiteSpace(groupId))
                throw new InvalidOperationException($"执行语义注册表 '{source}' 存在缺少 id 的组");

            var groupClass = defaultExecution;
            var rawGroupExecution = ReadScalar(groupNode, "execution");
            if (!string.IsNullOrWhiteSpace(rawGroupExecution))
                groupClass = ParseClass(rawGroupExecution, source, $"组 '{groupId}'");
            groupExecution[groupId] = groupClass;

            var groupLevelBudget = defaultBudget;
            var rawGroupBudget = ReadScalar(groupNode, "sync_budget_seconds");
            if (!string.IsNullOrWhiteSpace(rawGroupBudget))
                groupLevelBudget = ParseSeconds(rawGroupBudget, source, $"组 '{groupId}'");
            groupBudget[groupId] = groupLevelBudget;
            ReadTools(source, groupId, groupClass, groupLevelBudget, groupNode, toolExecution, toolBudget);
        }
    }

    private static void ReadTools(
        string source, string groupId, ToolExecutionClass groupClass, TimeSpan groupLevelBudget, YamlMappingNode groupNode,
        Dictionary<string, ToolExecutionClass> toolExecution, Dictionary<string, TimeSpan> toolBudget) {
        foreach (var toolNode in ReadSequence(groupNode, "tools").OfType<YamlMappingNode>()) {
            var toolId = ReadScalar(toolNode, "id");
            if (string.IsNullOrWhiteSpace(toolId))
                throw new InvalidOperationException($"执行语义注册表 '{source}' 组 '{groupId}' 存在缺少 id 的工具");
            var key = BuildKey(groupId, toolId);
            if (toolExecution.ContainsKey(key))
                throw new InvalidOperationException($"执行语义注册表 '{source}' 组 '{groupId}' 工具 '{toolId}' 重复登记");

            var toolClass = groupClass;
            var rawToolExecution = ReadScalar(toolNode, "execution");
            if (!string.IsNullOrWhiteSpace(rawToolExecution))
                toolClass = ParseClass(rawToolExecution, source, $"工具 '{groupId}/{toolId}'");
            toolExecution[key] = toolClass;

            // 工具级预算缺省继承组级：只写 execution 覆盖也能拿到合理的等待上界。
            var toolLevelBudget = groupLevelBudget;
            var rawToolBudget = ReadScalar(toolNode, "sync_budget_seconds");
            if (!string.IsNullOrWhiteSpace(rawToolBudget))
                toolLevelBudget = ParseSeconds(rawToolBudget, source, $"工具 '{groupId}/{toolId}'");
            toolBudget[key] = toolLevelBudget;
        }
    }

    private static void ValidateBudgets(
        string source, Dictionary<string, ToolExecutionClass> groupExecution, Dictionary<string, TimeSpan> groupBudget,
        Dictionary<string, ToolExecutionClass> toolExecution, Dictionary<string, TimeSpan> toolBudget,
        ToolExecutionClass unregisteredExecution, TimeSpan unregisteredBudget) {
        // 预算存在性校验：bounded/backend 没有上界等于"永远在前台等"，与登记意图相反，必须报错。
        // 这里刻意不提供全局默认预算 —— 有默认值就永远查不出"忘了写"，而忘了写恰恰是最常见的错。
        if (unregisteredExecution is ToolExecutionClass.Bounded or ToolExecutionClass.Backend && unregisteredBudget == TimeSpan.Zero)
            throw new InvalidOperationException(
                $"执行语义注册表 '{source}' 的 unregistered 段登记为 {Format(unregisteredExecution)} 但未显式声明 sync_budget_seconds");
        foreach (var pair in groupExecution) {
            var needsBudget = pair.Value is ToolExecutionClass.Bounded or ToolExecutionClass.Backend;
            if (needsBudget && groupBudget[pair.Key] == TimeSpan.Zero)
                throw new InvalidOperationException(
                    $"执行语义注册表 '{source}' 组 '{pair.Key}' 登记为 {Format(pair.Value)} 但未显式声明 sync_budget_seconds");
        }
        foreach (var pair in toolExecution) {
            var needsBudget = pair.Value is ToolExecutionClass.Bounded or ToolExecutionClass.Backend;
            if (needsBudget && toolBudget[pair.Key] == TimeSpan.Zero)
                throw new InvalidOperationException(
                    $"执行语义注册表 '{source}' 工具 '{pair.Key}' 登记为 {Format(pair.Value)} 但未显式声明 sync_budget_seconds");
        }
    }

    /// <summary>
    /// 解析某个工具的执行语义 —— 工具级覆盖 &gt; 组级默认 &gt; 全局默认。
    /// </summary>
    /// <param name="groupId">工具所属组（node.yaml 所在目录名）。</param>
    /// <param name="toolId">工具 id。</param>
    public ToolExecutionResolution Resolve(string groupId, string toolId) {
        var key = BuildKey(groupId, toolId);
        if (_toolExecution.TryGetValue(key, out var toolClass))
            return new ToolExecutionResolution(toolClass, BudgetOrZero(toolClass, _toolBudget[key]));

        if (_groupExecution.TryGetValue(groupId, out var groupClass))
            return new ToolExecutionResolution(groupClass, BudgetOrZero(groupClass, _groupBudget[groupId]));

        return new ToolExecutionResolution(_defaultExecution, BudgetOrZero(_defaultExecution, _defaultBudget));
    }

    /// <summary>只返回"需要前台等待上界"的工具解析结果，供审计与度量使用。</summary>
    /// <param name="groupId">工具所属组。</param>
    /// <param name="toolIds">该组全部工具 id。</param>
    public IReadOnlyList<(string ToolId, ToolExecutionResolution Resolution)> ResolveGroup(
        string groupId, IEnumerable<string> toolIds) =>
        toolIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => (id, Resolve(groupId, id)))
            .ToArray();

    /// <summary>
    /// 解析 <c>cli_groups.yaml</c> 的工具归属索引（工具 id → 组 id）。
    /// <para>存在理由：运行时（QueryEngine）只拿得到工具名，拿不到组名；<c>tool_execution.yaml</c>
    /// 的键是"组/工具"，没有这张索引就只能退回全局默认 sync —— 于是 255 个登记为
    /// bounded/backend 的工具在真实链路上仍然是前台等待，登记面变成装饰。</para>
    /// </summary>
    /// <param name="yaml">cli_groups.yaml 文本。</param>
    /// <param name="source">来源标识，用于报错定位。</param>
    /// <returns>工具 id → 组 id；同一 id 出现在多个组时保留首个并忽略重复。</returns>
    public static IReadOnlyDictionary<string, string> ParseToolGroupIndex(string yaml, string source) {
        if (string.IsNullOrWhiteSpace(yaml))
            throw new InvalidOperationException($"工具组索引 '{source}' 为空");

        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml));
        } catch (YamlException ex) {
            throw new InvalidOperationException($"工具组索引 '{source}' YAML 解析失败: {ex.Message}", ex);
        }
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidOperationException($"工具组索引 '{source}' 根节点必须是 mapping");

        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var groupNode in ReadSequence(root, "groups").OfType<YamlMappingNode>()) {
            var groupId = ReadScalar(groupNode, "id");
            if (string.IsNullOrWhiteSpace(groupId))
                throw new InvalidOperationException($"工具组索引 '{source}' 存在缺少 id 的组");
            foreach (var toolNode in ReadSequence(groupNode, "tool_ids").OfType<YamlScalarNode>()) {
                var toolId = toolNode.Value;
                if (string.IsNullOrWhiteSpace(toolId))
                    continue;
                index.TryAdd(toolId, groupId);
            }
        }
        return index;
    }

    /// <summary>
    /// 附加工具归属索引 —— 返回新实例，原实例保持不变（注册表解析与索引来源互不影响）。
    /// </summary>
    /// <param name="toolToGroup">工具 id → 组 id。</param>
    public ToolExecutionPolicy WithToolGroupIndex(IReadOnlyDictionary<string, string> toolToGroup) {
        if (toolToGroup is null)
            throw new ArgumentNullException(nameof(toolToGroup));
        var copy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in toolToGroup) {
            if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                copy[pair.Key] = pair.Value;
        }
        return new ToolExecutionPolicy(
            _defaultExecution, _defaultBudget,
            _groupExecution, _groupBudget,
            _toolExecution, _toolBudget,
            _unregisteredExecution, _unregisteredBudget,
            copy);
    }

    /// <summary>
    /// 只按工具 id 解析执行语义 —— 组归属来自 <see cref="ParseToolGroupIndex"/> 建立的索引。
    /// <para>未在索引里出现的工具（MCP 外部工具、插件工具）走 <c>unregistered</c> 段：
    /// 旧行为是退回 <c>defaults</c>（= sync 无预算 = 无限前台等待），而动态工具恰恰是最不可控的一类。</para>
    /// </summary>
    /// <param name="toolId">工具 id。</param>
    public ToolExecutionResolution ResolveByToolId(string toolId) {
        if (!string.IsNullOrWhiteSpace(toolId) && _toolToGroup.TryGetValue(toolId, out var groupId))
            return Resolve(groupId, toolId);
        return UnregisteredResolution;
    }

    /// <summary>查工具所属组（仅供托管侧记录与 GUI 分组，缺失时返回 null）。</summary>
    /// <param name="toolId">工具 id。</param>
    public string? TryGetGroup(string toolId) =>
        !string.IsNullOrWhiteSpace(toolId) && _toolToGroup.TryGetValue(toolId, out var groupId) ? groupId : null;

    private static TimeSpan BudgetOrZero(ToolExecutionClass executionClass, TimeSpan budget) =>
        executionClass is ToolExecutionClass.Bounded or ToolExecutionClass.Backend ? budget : TimeSpan.Zero;

    private static string BuildKey(string groupId, string toolId) => groupId + "/" + toolId;

    private static ToolExecutionClass ParseClass(string raw, string source, string where) => raw.Trim().ToLowerInvariant() switch {
        ExecutionControl => ToolExecutionClass.Control,
        ExecutionSync => ToolExecutionClass.Sync,
        ExecutionBounded => ToolExecutionClass.Bounded,
        ExecutionBackend => ToolExecutionClass.Backend,
        _ => throw new InvalidOperationException(
            $"执行语义注册表 '{source}' {where} 的 execution 只能是 control/sync/bounded/backend，实际为 '{raw}'")
    };

    private static TimeSpan ParseSeconds(string raw, string source, string where) {
        if (!int.TryParse(raw, out var seconds) || seconds <= 0)
            throw new InvalidOperationException(
                $"执行语义注册表 '{source}' {where} 的 sync_budget_seconds 必须是正整数，实际为 '{raw}'");
        return TimeSpan.FromSeconds(seconds);
    }

    private static string Format(ToolExecutionClass executionClass) => executionClass switch {
        ToolExecutionClass.Control => ExecutionControl,
        ToolExecutionClass.Sync => ExecutionSync,
        ToolExecutionClass.Bounded => ExecutionBounded,
        _ => ExecutionBackend
    };

    private static YamlMappingNode? ReadMapping(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(key, out var node) ? node as YamlMappingNode : null;

    private static string? ReadScalar(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(key, out var node) && node is YamlScalarNode scalar ? scalar.Value : null;

    private static IEnumerable<YamlNode> ReadSequence(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(key, out var node) && node is YamlSequenceNode seq ? seq.Children : Array.Empty<YamlNode>();
}
