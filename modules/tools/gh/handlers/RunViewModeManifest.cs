namespace McpToolDispatch;

/// <summary>gh run view 核心分派的模式标识 — 优先级由内嵌 <c>resources/config/run_view_modes.yml</c> 决定。</summary>
internal enum RunViewMode {
    /// <summary>filter 非预定义级别时按正则过滤日志行。</summary>
    FilterByRegex,
    /// <summary>expand=jobs 列出 job 列表。</summary>
    ExpandJobs,
    /// <summary>filter=failed 智能提取测试失败。</summary>
    FilterFailed,
    /// <summary>expand=failed 失败 job 汇总 + 失败步骤日志。</summary>
    ExpandFailed,
    /// <summary>expand=failures 跨 job 批量提取失败测试详情。</summary>
    ExpandFailures,
    /// <summary>expand=steps 或 expand=step:Name 按步骤展开。</summary>
    ExpandSteps,
    /// <summary>log=true 日志流 + 过滤/分页。</summary>
    Log,
    /// <summary>默认详情模式（兜底）。</summary>
    Detail,
}

/// <summary>
/// RunView 模式清单 — 严格加载 <c>resources/config/run_view_modes.yml</c>，YAML 声明顺序即分派优先级。
/// <para>双向对账：清单必须恰好覆盖全部 8 个模式，未知 id / 重复 / 缺项 / 未知字段 / 非法版本一律抛错。</para>
/// </summary>
internal sealed class RunViewModeManifest {
    internal const string ResourceName = "JoinCode.Gh.run_view_modes.yml";

    private static readonly (string Id, RunViewMode Mode)[] KnownModes = [
        ("filter_regex", RunViewMode.FilterByRegex),
        ("expand_jobs", RunViewMode.ExpandJobs),
        ("filter_failed", RunViewMode.FilterFailed),
        ("expand_failed", RunViewMode.ExpandFailed),
        ("expand_failures", RunViewMode.ExpandFailures),
        ("expand_steps", RunViewMode.ExpandSteps),
        ("log", RunViewMode.Log),
        ("detail", RunViewMode.Detail),
    ];

    private static readonly Lazy<RunViewModeManifest> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private RunViewModeManifest(RunViewMode[] modes) => Modes = modes;

    /// <summary>进程内共享清单实例（首次访问解析内嵌 YAML，解析失败抛错不静默降级）。</summary>
    internal static RunViewModeManifest Default => SharedLazy.Value;

    /// <summary>按 YAML 声明顺序排列的模式列表。</summary>
    internal IReadOnlyList<RunViewMode> Modes { get; }

    private static RunViewModeManifest Load() {
        var assembly = typeof(RunViewModeManifest).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GH-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static RunViewModeManifest Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode { Value: "version" or "modes" }) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "version", source) != "1")
            throw SimpleYaml.Fail(source, root, "version 必须为 1");

        var seq = SimpleYaml.TryGetSequence(root, "modes", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'modes'");

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var modes = new List<RunViewMode>(KnownModes.Length);
        foreach (var item in seq) {
            if (item is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw SimpleYaml.Fail(source, item, "modes 条目必须是非空标量");
            var id = scalar.Value;
            var known = Array.FindIndex(KnownModes, m => string.Equals(m.Id, id, StringComparison.Ordinal));
            if (known < 0)
                throw SimpleYaml.Fail(source, item, $"未知模式 id '{id}'");
            if (!seenIds.Add(id))
                throw SimpleYaml.Fail(source, item, $"模式 id '{id}' 重复");
            modes.Add(KnownModes[known].Mode);
        }

        foreach (var (id, _) in KnownModes) {
            if (!seenIds.Contains(id))
                throw SimpleYaml.Fail(source, seq, $"YAML 缺少模式 '{id}'（必须全量登记，禁止隐式缺省）");
        }

        return new RunViewModeManifest([.. modes]);
    }
}
