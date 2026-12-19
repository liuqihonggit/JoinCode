namespace Core.Agents.Coordinator.Liveness;

/// <summary>渐进压缩链中的单档动作类型。</summary>
internal enum SubAgentRecoveryStepKind {
    /// <summary>调用上下文折叠。</summary>
    Fold,
    /// <summary>生成摘要并退出。</summary>
    Summary,
}

/// <summary>渐进压缩链配置档。</summary>
internal sealed record SubAgentRecoveryStep(
    string Id,
    SubAgentRecoveryStepKind Kind,
    ContextFoldDecision? Decision,
    CompactionLevel ResultLevel);

/// <summary>
/// 子代理恢复配置 — 严格加载 <c>subagent_recovery.yml</c>：
/// 渐进压缩升级链顺序、每档折叠决策与摘要保留消息数。
/// </summary>
internal sealed class SubAgentRecoveryData {
    internal const string ResourceName = "JoinCode.Agents.Coordinator.Core.subagent_recovery.yml";

    private static readonly Lazy<SubAgentRecoveryData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenDictionary<string, CompactionLevel> LevelIds =
        new Dictionary<string, CompactionLevel>(StringComparer.Ordinal) {
            ["light"] = CompactionLevel.Light,
            ["aggressive"] = CompactionLevel.Aggressive,
            ["exit-with-summary"] = CompactionLevel.ExitWithSummary,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, ContextFoldDecision> DecisionIds =
        new Dictionary<string, ContextFoldDecision>(StringComparer.Ordinal) {
            ["fold_normal"] = ContextFoldDecision.FoldNormal,
            ["fold_aggressive"] = ContextFoldDecision.FoldAggressive,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private SubAgentRecoveryData(IReadOnlyList<SubAgentRecoveryStep> compactionChain, int summaryRecentMessages) {
        CompactionChain = compactionChain;
        SummaryRecentMessages = summaryRecentMessages;
    }

    internal static SubAgentRecoveryData Default => Shared.Value;

    internal IReadOnlyList<SubAgentRecoveryStep> CompactionChain { get; }

    internal int SummaryRecentMessages { get; }

    private static SubAgentRecoveryData Load() {
        var assembly = typeof(SubAgentRecoveryData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[RECOVERY-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static SubAgentRecoveryData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["schema_version", "compaction_chain", "levels", "summary_recent_messages"], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }

        var levelsMap = SimpleYaml.TryGetMapping(root, "levels", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'levels'");
        EnsureOnlyKeys(levelsMap, LevelIds.Keys, source, "levels");

        var chainIds = SimpleYaml.GetScalarList(root, "compaction_chain", source);
        if (chainIds.Count == 0 || chainIds.Distinct(StringComparer.Ordinal).Count() != chainIds.Count) {
            throw SimpleYaml.Fail(source, root, "compaction_chain 不能为空且不能包含重复档位");
        }

        var steps = chainIds.Select(id => ParseStep(id, levelsMap, source, root)).ToList();
        ValidateChain(steps, source, root);
        var summaryCount = SimpleYaml.TryGetInt(root, "summary_recent_messages", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'summary_recent_messages'");
        if (summaryCount <= 0) {
            throw SimpleYaml.Fail(source, root, "summary_recent_messages 必须大于 0");
        }
        return new SubAgentRecoveryData(steps, summaryCount);
    }

    private static SubAgentRecoveryStep ParseStep(string id, YamlMappingNode levelsMap, string source, YamlNode root) {
        if (!LevelIds.TryGetValue(id, out var resultLevel)) {
            throw SimpleYaml.Fail(source, root, $"compaction_chain 包含未知档位 '{id}'");
        }
        var levelMap = SimpleYaml.TryGetMapping(levelsMap, id, source)
            ?? throw SimpleYaml.Fail(source, levelsMap, $"compaction_chain 引用的档位 '{id}' 在 levels 中缺失");
        var kind = SimpleYaml.RequireScalar(levelMap, "kind", source);
        if (kind == "fold") {
            EnsureOnlyKeys(levelMap, ["kind", "decision"], source, $"levels.{id}");
            if (id == "exit-with-summary") {
                throw SimpleYaml.Fail(source, levelMap, "levels.exit-with-summary 必须为 summary 档位");
            }
            var decisionRaw = SimpleYaml.RequireScalar(levelMap, "decision", source);
            if (!DecisionIds.TryGetValue(decisionRaw, out var decision)) {
                throw SimpleYaml.Fail(source, levelMap, $"levels.{id}.decision 非法: '{decisionRaw}'");
            }
            return new SubAgentRecoveryStep(id, SubAgentRecoveryStepKind.Fold, decision, resultLevel);
        }
        if (kind == "summary") {
            EnsureOnlyKeys(levelMap, ["kind"], source, $"levels.{id}");
            if (id != "exit-with-summary") {
                throw SimpleYaml.Fail(source, levelMap, $"levels.{id} 为 summary 档位，只允许 id 'exit-with-summary'");
            }
            return new SubAgentRecoveryStep(id, SubAgentRecoveryStepKind.Summary, null, resultLevel);
        }
        throw SimpleYaml.Fail(source, levelMap, $"levels.{id}.kind 必须为 fold 或 summary，实际为 '{kind}'");
    }

    private static void ValidateChain(List<SubAgentRecoveryStep> steps, string source, YamlNode root) {
        if (steps[^1].Kind != SubAgentRecoveryStepKind.Summary) {
            throw SimpleYaml.Fail(source, root, "compaction_chain 最后一档必须为 summary，确保升级链有终局");
        }
        if (steps.Count(s => s.Kind == SubAgentRecoveryStepKind.Summary) != 1) {
            throw SimpleYaml.Fail(source, root, "compaction_chain 必须且只能包含一个 summary 档位");
        }
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IEnumerable<string> allowed, string source, string scope) {
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }
}