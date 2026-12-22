namespace Core.Query.Perception;

/// <summary>系统环境感知 provider（DSG073/DSG074）— 0 轮预检/Git 冲突捕获 + 步进快照 + 状态机投递。</summary>
internal static class EnvironmentPerceptionProvider {
    /// <summary>创建环境感知源（开关关闭或装配失败返回空）。</summary>
    public static async Task<IReadOnlyList<IPerceptionSource>> CreateAsync(
        PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.EnvironmentInboxEnabled) return [];
        var rules = RuntimeEventRules.Default;
        var cwd = SubAgentContext.GetEffectiveCwd();
        var overlapRule = rules.Resolve(PerceptionRuleIds.GitWorktreeOverlap);
        var envRule = rules.Resolve(PerceptionRuleIds.EnvironmentRoundZero);
        var runOverlap = overlapRule.Bootstrap && overlapRule.Hint && rules.IsEnabled(overlapRule);
        var runEnvProbe = envRule.Bootstrap && envRule.Hint && rules.IsEnabled(envRule)
            && (rules.RoundZero.Tools.Count > 0 || rules.RoundZero.InstructionFiles.Count > 0);
        var roundZero = new EnvironmentRoundZeroResult();
        if (runOverlap || runEnvProbe) {
            // 0 轮环境捕获必须在感知源 300ms 超时预算之外完成（工具探测 + Git 冲突扫描可能耗时更久）；
            // 捕获结果注入源后在首次 Collect 内驱动 round_zero 状态机与投递状态机
            var factsTask = runEnvProbe
                ? EnvironmentRoundZeroProbe.Default.ProbeAsync(cwd, rules.RoundZero, cancellationToken)
                : Task.FromResult<IReadOnlyList<EnvironmentFact>>([]);
            var conflictsTask = runOverlap
                ? EnvironmentBootstrapProbe.ProbeAsync(cwd, cancellationToken)
                : Task.FromResult<IReadOnlyList<EnvironmentConflict>>([]);
            await Task.WhenAll(factsTask, conflictsTask).ConfigureAwait(false);
            var facts = await factsTask.ConfigureAwait(false);
            if (runEnvProbe && rules.RoundZero.InstallMode == RuntimeRoundZeroConfig.InstallModeBackground && facts.Count > 0)
                facts = request.StartBackgroundInstalls(facts, cwd, rules.RoundZero, request.QueryContext);
            roundZero = new EnvironmentRoundZeroResult {
                Facts = facts,
                Conflicts = await conflictsTask.ConfigureAwait(false),
            };
        }
        // 每次 ReAct 迭代步首 Observe 轻量快照，让 ReAct 期间的 commit/分支变化驱动 every_commit 原语
        IPerceptionSource source = new EnvironmentPerceptionSource(
            EnvironmentEventLog.Default, rules,
            workingDirectory: cwd,
            roundZeroResult: roundZero);
        Diag.WriteLine($"[PERCEPTION-ENV] wired round0_env_probe={runEnvProbe} round0_overlap_probe={runOverlap} observe_per_step=true install_mode={rules.RoundZero.InstallMode} rules=enabled facts={roundZero.Facts.Count} conflicts={roundZero.Conflicts.Count}");
        return [source];
    }
}