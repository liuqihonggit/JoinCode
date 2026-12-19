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
/// 托管重试语义 —— 工具返回结构化瞬态错误（EF005 / EF006）时，托管层是否自动重试整次调用（DSG066）。
/// <para>默认 <see cref="None"/>：写入 / 未知副作用 / MCP 外部工具永不自动重试（ADR 0225 §D3），
/// 只有显式声明 <see cref="Transient"/> 的只读长跑工具才进入托管重试。</para>
/// </summary>
public enum ToolRetryPolicy {
    /// <summary>不自动重试（默认）。</summary>
    None,

    /// <summary>仅瞬态失败（传输层失败 / 5xx / 单次超时 / 限流）由托管层按预算重试。</summary>
    Transient
}

/// <summary>
/// 单个 (group, tool) 解析出的执行语义。
/// </summary>
/// <param name="Execution">执行位。</param>
/// <param name="SyncBudget">前台同步等待上界；<see cref="ToolExecutionClass.Sync"/> 与
/// <see cref="ToolExecutionClass.Control"/> 不使用该值（返回 <see cref="TimeSpan.Zero"/>）。</param>
/// <param name="Retry">托管重试语义（DSG066；默认 <see cref="ToolRetryPolicy.None"/>）。</param>
public sealed record ToolExecutionResolution(
    ToolExecutionClass Execution, TimeSpan SyncBudget, ToolRetryPolicy Retry = ToolRetryPolicy.None) {
    /// <summary>是否需要前台等待上界。</summary>
    public bool UsesBudget => Execution is ToolExecutionClass.Bounded or ToolExecutionClass.Backend;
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
    private const string RetryNone = "none";
    private const string RetryTransient = "transient";

    private readonly ToolExecutionClass _defaultExecution;
    private readonly TimeSpan _defaultBudget;
    private readonly ToolRetryPolicy _defaultRetry;
    private readonly Dictionary<string, ToolExecutionClass> _groupExecution;
    private readonly Dictionary<string, TimeSpan> _groupBudget;
    private readonly Dictionary<string, ToolRetryPolicy> _groupRetry;
    private readonly Dictionary<string, ToolExecutionClass> _toolExecution;
    private readonly Dictionary<string, TimeSpan> _toolBudget;
    private readonly Dictionary<string, ToolRetryPolicy> _toolRetry;
    private readonly Dictionary<string, string> _toolToGroup;
    private readonly ToolExecutionClass _unregisteredExecution;
    private readonly TimeSpan _unregisteredBudget;
    private readonly ToolRetryPolicy _unregisteredRetry;

    private ToolExecutionPolicy(
        ToolExecutionClass defaultExecution,
        TimeSpan defaultBudget,
        ToolRetryPolicy defaultRetry,
        Dictionary<string, ToolExecutionClass> groupExecution,
        Dictionary<string, TimeSpan> groupBudget,
        Dictionary<string, ToolRetryPolicy> groupRetry,
        Dictionary<string, ToolExecutionClass> toolExecution,
        Dictionary<string, TimeSpan> toolBudget,
        Dictionary<string, ToolRetryPolicy> toolRetry,
        ToolExecutionClass unregisteredExecution,
        TimeSpan unregisteredBudget,
        ToolRetryPolicy unregisteredRetry,
        Dictionary<string, string>? toolToGroup = null) {
        _defaultExecution = defaultExecution;
        _defaultBudget = defaultBudget;
        _defaultRetry = defaultRetry;
        _groupExecution = groupExecution;
        _groupBudget = groupBudget;
        _groupRetry = groupRetry;
        _toolExecution = toolExecution;
        _toolBudget = toolBudget;
        _toolRetry = toolRetry;
        _unregisteredExecution = unregisteredExecution;
        _unregisteredBudget = unregisteredBudget;
        _unregisteredRetry = unregisteredRetry;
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
        new(_unregisteredExecution, BudgetOrZero(_unregisteredExecution, _unregisteredBudget), _unregisteredRetry);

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
        var defaultRetry = ToolRetryPolicy.None;
        ReadDefaults(root, source, ref defaultExecution, ref defaultBudget, ref defaultRetry);

        var unregisteredExecution = defaultExecution;
        var unregisteredBudget = defaultBudget;
        var unregisteredRetry = defaultRetry;
        ReadUnregistered(root, source, ref unregisteredExecution, ref unregisteredBudget, ref unregisteredRetry);

        var groupExecution = new Dictionary<string, ToolExecutionClass>(StringComparer.Ordinal);
        var groupBudget = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        var groupRetry = new Dictionary<string, ToolRetryPolicy>(StringComparer.Ordinal);
        var toolExecution = new Dictionary<string, ToolExecutionClass>(StringComparer.Ordinal);
        var toolBudget = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        var toolRetry = new Dictionary<string, ToolRetryPolicy>(StringComparer.Ordinal);
        ReadGroups(root, source, defaultExecution, defaultBudget, defaultRetry,
            groupExecution, groupBudget, groupRetry, toolExecution, toolBudget, toolRetry);
        ValidateBudgets(source, groupExecution, groupBudget, toolExecution, toolBudget, unregisteredExecution, unregisteredBudget);
        return new ToolExecutionPolicy(
            defaultExecution, defaultBudget, defaultRetry,
            groupExecution, groupBudget, groupRetry, toolExecution, toolBudget, toolRetry,
            unregisteredExecution, unregisteredBudget, unregisteredRetry);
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

    private static void ReadDefaults(YamlMappingNode root, string source, ref ToolExecutionClass defaultExecution, ref TimeSpan defaultBudget, ref ToolRetryPolicy defaultRetry) {
        if (ReadMapping(root, "defaults") is not { } defaults) return;
        var rawDefaultExecution = ReadScalar(defaults, "execution");
        if (!string.IsNullOrWhiteSpace(rawDefaultExecution))
            defaultExecution = ParseClass(rawDefaultExecution, source, "defaults");
        var rawDefaultBudget = ReadScalar(defaults, "sync_budget_seconds");
        if (!string.IsNullOrWhiteSpace(rawDefaultBudget))
            defaultBudget = ParseSeconds(rawDefaultBudget, source, "defaults");
        var rawDefaultRetry = ReadScalar(defaults, "retry");
        if (!string.IsNullOrWhiteSpace(rawDefaultRetry))
            defaultRetry = ParseRetry(rawDefaultRetry, source, "defaults");
    }

    /// <summary>
    /// 读取"未登记工具"策略 —— 只对 <c>cli_groups.yaml</c> 索引里查不到的工具生效。
    /// <para>缺省沿用 <c>defaults</c>（兼容旧注册表）；真实注册表必须显式声明，
    /// 由门禁脚本校验，避免"漏写"看起来和"没登记"一样。</para>
    /// </summary>
    private static void ReadUnregistered(
        YamlMappingNode root, string source,
        ref ToolExecutionClass unregisteredExecution, ref TimeSpan unregisteredBudget, ref ToolRetryPolicy unregisteredRetry) {
        if (ReadMapping(root, "unregistered") is not { } unregistered) return;
        var rawExecution = ReadScalar(unregistered, "execution");
        if (!string.IsNullOrWhiteSpace(rawExecution))
            unregisteredExecution = ParseClass(rawExecution, source, "unregistered");
        var rawBudget = ReadScalar(unregistered, "sync_budget_seconds");
        if (!string.IsNullOrWhiteSpace(rawBudget))
            unregisteredBudget = ParseSeconds(rawBudget, source, "unregistered");
        var rawRetry = ReadScalar(unregistered, "retry");
        if (!string.IsNullOrWhiteSpace(rawRetry))
            unregisteredRetry = ParseRetry(rawRetry, source, "unregistered");
    }

    private static void ReadGroups(
        YamlMappingNode root, string source, ToolExecutionClass defaultExecution, TimeSpan defaultBudget, ToolRetryPolicy defaultRetry,
        Dictionary<string, ToolExecutionClass> groupExecution, Dictionary<string, TimeSpan> groupBudget,
        Dictionary<string, ToolRetryPolicy> groupRetry,
        Dictionary<string, ToolExecutionClass> toolExecution, Dictionary<string, TimeSpan> toolBudget,
        Dictionary<string, ToolRetryPolicy> toolRetry) {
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

            var groupLevelRetry = defaultRetry;
            var rawGroupRetry = ReadScalar(groupNode, "retry");
            if (!string.IsNullOrWhiteSpace(rawGroupRetry))
                groupLevelRetry = ParseRetry(rawGroupRetry, source, $"组 '{groupId}'");
            groupRetry[groupId] = groupLevelRetry;
            ReadTools(source, groupId, groupClass, groupLevelBudget, groupLevelRetry, groupNode,
                toolExecution, toolBudget, toolRetry);
        }
    }

    private static void ReadTools(
        string source, string groupId, ToolExecutionClass groupClass, TimeSpan groupLevelBudget,
        ToolRetryPolicy groupLevelRetry, YamlMappingNode groupNode,
        Dictionary<string, ToolExecutionClass> toolExecution, Dictionary<string, TimeSpan> toolBudget,
        Dictionary<string, ToolRetryPolicy> toolRetry) {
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

            // 工具级重试语义同样继承组级，只写 retry: transient 即可覆盖。
            var toolLevelRetry = groupLevelRetry;
            var rawToolRetry = ReadScalar(toolNode, "retry");
            if (!string.IsNullOrWhiteSpace(rawToolRetry))
                toolLevelRetry = ParseRetry(rawToolRetry, source, $"工具 '{groupId}/{toolId}'");
            toolRetry[key] = toolLevelRetry;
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
            return new ToolExecutionResolution(toolClass, BudgetOrZero(toolClass, _toolBudget[key]), _toolRetry[key]);

        if (_groupExecution.TryGetValue(groupId, out var groupClass))
            return new ToolExecutionResolution(groupClass, BudgetOrZero(groupClass, _groupBudget[groupId]), _groupRetry[groupId]);

        return new ToolExecutionResolution(_defaultExecution, BudgetOrZero(_defaultExecution, _defaultBudget), _defaultRetry);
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
            _defaultExecution, _defaultBudget, _defaultRetry,
            _groupExecution, _groupBudget, _groupRetry,
            _toolExecution, _toolBudget, _toolRetry,
            _unregisteredExecution, _unregisteredBudget, _unregisteredRetry,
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

    private static ToolRetryPolicy ParseRetry(string raw, string source, string where) => raw.Trim().ToLowerInvariant() switch {
        RetryNone => ToolRetryPolicy.None,
        RetryTransient => ToolRetryPolicy.Transient,
        _ => throw new InvalidOperationException(
            $"执行语义注册表 '{source}' {where} 的 retry 只能是 none/transient，实际为 '{raw}'")
    };

    private static YamlMappingNode? ReadMapping(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(key, out var node) ? node as YamlMappingNode : null;

    private static string? ReadScalar(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(key, out var node) && node is YamlScalarNode scalar ? scalar.Value : null;

    private static IEnumerable<YamlNode> ReadSequence(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(key, out var node) && node is YamlSequenceNode seq ? seq.Children : Array.Empty<YamlNode>();
}
