namespace Core.Hooks.Execution.Interception.Guards;

/// <summary>
/// 蜂群编译守卫 — 处于蜂群蜜蜂上下文（<see cref="SubAgentContext.SwarmContext"/> 非空）时，
/// 命中 .NET 构建/测试命令（<see cref="BuildCommandDetector"/>）或 YAML 配置的非 .NET 构建动词即硬拒绝，
/// 回灌 <c>[SWARM_NO_BUILD]</c>（DSG080）。编译权归主代理：合并批后统一编译并回灌验证结果。
/// </summary>
public sealed class SwarmBeeBuildGuard : ICommandGuard {
    /// <inheritdoc/>
    public string Name => nameof(SwarmBeeBuildGuard);

    /// <inheritdoc/>
    public int Priority => OrderIndex.Default.PriorityOf("command_guards", nameof(SwarmBeeBuildGuard));

    /// <inheritdoc/>
    public bool CanHandle(string command, GuardContext context) {
        if (!JccFeatureFlags.SwarmFormationEnabled || !JccFeatureFlags.SwarmFormationBeeBuildDenyEnabled)
            return false;
        if (SubAgentContext.Current?.SwarmContext is null)
            return false;
        return TryDescribeViolation(command, out _, out _);
    }

    /// <inheritdoc/>
    public CommandDecision Evaluate(string command, GuardContext context) {
        if (!JccFeatureFlags.SwarmFormationEnabled || !JccFeatureFlags.SwarmFormationBeeBuildDenyEnabled)
            return new CommandDecision.Allow();
        var swarm = SubAgentContext.Current?.SwarmContext;
        if (swarm is null)
            return new CommandDecision.Allow();
        if (!TryDescribeViolation(command, out var reason, out var normalized))
            return new CommandDecision.Allow();

        var diag = ToolDiagnostic.Create(
            "SwarmBeeBuildForbidden",
            $"[SWARM_NO_BUILD] 蜜蜂不得编译/构建/测试：node={swarm.NodeId} command={Truncate(command, 160)} reason={reason}；next=停止该命令，把需要编译/验证的改动与命令写入最终结果，由主代理合并后统一编译并回灌。",
            [
                new DiagnosticDetail("swarmId", swarm.SwarmId.Value),
                new DiagnosticDetail("nodeId", swarm.NodeId),
                new DiagnosticDetail("command", command),
                new DiagnosticDetail("matched", normalized),
            ],
            ["不要重试编译/构建/测试命令。", "在最终结果中列出需要主代理编译验证的改动与证据。"]);
        return new CommandDecision.Deny(diag);
    }

    private static bool TryDescribeViolation(string command, out string reason, out string normalized) {
        reason = string.Empty;
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(command)) return false;
        if (BuildCommandDetector.TryMatch(command, out var core)) {
            reason = "dotnet 构建/测试命令";
            normalized = core;
            return true;
        }
        var padded = " " + NormalizeForVerbMatch(command) + " ";
        foreach (var verb in HookGuardData.Default.BeeForbiddenBuildVerbs) {
            var phrase = " " + NormalizeForVerbMatch(verb) + " ";
            if (phrase.Length <= 2) continue;
            if (padded.Contains(phrase, StringComparison.Ordinal)) {
                reason = "非 .NET 构建/测试命令";
                normalized = verb;
                return true;
            }
        }
        return false;
    }

    private static string NormalizeForVerbMatch(string text) {
        var sb = new StringBuilder(text.Length + 2);
        var pendingSpace = false;
        foreach (var ch in text.Trim()) {
            if (char.IsWhiteSpace(ch) || ch is ';' or '&' or '|' or '(' or ')' or '"' or '\'') {
                pendingSpace = sb.Length > 0;
                continue;
            }
            if (pendingSpace) {
                sb.Append(' ');
                pendingSpace = false;
            }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}