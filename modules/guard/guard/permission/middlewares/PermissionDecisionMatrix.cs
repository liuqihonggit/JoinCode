namespace Core.Permission;

/// <summary>权限决策动作 — 来自 <c>resources/guard/permission_decision_matrix.yml</c> 的 action 字段。</summary>
public enum PermissionDecisionAction {
    /// <summary>放行并记录审计（不设置拒绝/待确认结果）。</summary>
    Allow,
    /// <summary>返回待用户确认。</summary>
    Ask,
    /// <summary>拒绝执行。</summary>
    Deny,
    /// <summary>无人值守自动执行并记录审计。</summary>
    AuditOnly,
}

/// <summary>
/// 单条权限决策 — 动作 + 审计结果标签。
/// </summary>
/// <param name="Action">决策动作。</param>
/// <param name="AuditResult">写入审计条目的结果标签。</param>
public sealed record PermissionMatrixDecision(PermissionDecisionAction Action, string AuditResult) {
    /// <summary>矩阵缺失或未知枚举时的 fail-closed 默认决策（拒绝）。</summary>
    public static PermissionMatrixDecision FailClosed { get; } = new(PermissionDecisionAction.Deny, "Rejected") { IsFailClosed = true };

    /// <summary>是否来自 fail-closed 兜底而非矩阵显式声明。</summary>
    public bool IsFailClosed { get; init; }
}

/// <summary>
/// 权限决策矩阵 — <c>resources/guard/permission_decision_matrix.yml</c> 的唯一加载入口（DSG062 P1-3 / TASK317）。
/// <para>
/// 把「权限模式 × 危险等级 → 动作」与「删除流程 → 动作」集中为严格加载的数据表；
/// 缺模式/缺等级/未知键/非法动作一律在加载期抛错，运行期查不到行时调用方走 <see cref="PermissionMatrixDecision.FailClosed"/>。
/// </para>
/// </summary>
public sealed class PermissionDecisionMatrix {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Guard.permission_decision_matrix.yml";

    private static readonly Lazy<PermissionDecisionMatrix> LazyDefault = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认矩阵（内嵌 YAML 严格加载）。</summary>
    public static PermissionDecisionMatrix Default => LazyDefault.Value;

    /// <summary>全部权限模式（矩阵必须完整覆盖，缺一即加载失败）。</summary>
    public static IReadOnlyList<PermissionMode> AllModes { get; } = [
        PermissionMode.Plan,
        PermissionMode.Auto,
        PermissionMode.Ask,
        PermissionMode.Bypass,
        PermissionMode.Unattended,
    ];

    /// <summary>全部危险等级（矩阵必须完整覆盖，缺一即加载失败）。</summary>
    public static IReadOnlyList<CommandDangerLevel> AllLevels { get; } = [
        CommandDangerLevel.Safe,
        CommandDangerLevel.Unknown,
        CommandDangerLevel.LightValidation,
        CommandDangerLevel.Execution,
        CommandDangerLevel.Dangerous,
    ];

    /// <summary>模式 × 危险等级 → 决策。</summary>
    public required FrozenDictionary<PermissionMode, FrozenDictionary<CommandDangerLevel, PermissionMatrixDecision>> RiskActions { get; init; }

    /// <summary>删除流程按模式 → 决策。</summary>
    public required FrozenDictionary<PermissionMode, PermissionMatrixDecision> DeleteActions { get; init; }

    /// <summary>模式名（YAML 键 / 诊断用）。</summary>
    /// <param name="mode">权限模式。</param>
    /// <returns>稳定小写 kebab 键；未知枚举返回 <c>unknown(n)</c>。</returns>
    public static string ModeKey(PermissionMode mode) => mode switch {
        PermissionMode.Plan => "plan",
        PermissionMode.Auto => "auto",
        PermissionMode.Ask => "ask",
        PermissionMode.Bypass => "bypass",
        PermissionMode.Unattended => "unattended",
        _ => $"unknown({(int)mode})",
    };

    /// <summary>危险等级名（YAML 键 / 诊断用）。</summary>
    /// <param name="level">危险等级。</param>
    /// <returns>稳定小写 kebab 键；未知枚举返回 <c>unknown(n)</c>。</returns>
    public static string LevelKey(CommandDangerLevel level) => level switch {
        CommandDangerLevel.Safe => "safe",
        CommandDangerLevel.Unknown => "unknown",
        CommandDangerLevel.LightValidation => "light",
        CommandDangerLevel.Execution => "execution",
        CommandDangerLevel.Dangerous => "dangerous",
        _ => $"unknown({(int)level})",
    };

    /// <summary>动作名（YAML 键 / 诊断用）。</summary>
    /// <param name="action">决策动作。</param>
    /// <returns>稳定小写键。</returns>
    public static string ActionKey(PermissionDecisionAction action) => action switch {
        PermissionDecisionAction.Allow => "allow",
        PermissionDecisionAction.Ask => "ask",
        PermissionDecisionAction.Deny => "deny",
        PermissionDecisionAction.AuditOnly => "audit_only",
        _ => $"unknown({(int)action})",
    };

    /// <summary>判断模式是否为当前矩阵覆盖的已知枚举值。</summary>
    /// <param name="mode">权限模式。</param>
    /// <returns>已知返回 true。</returns>
    public bool IsKnownMode(PermissionMode mode) => RiskActions.ContainsKey(mode);

    /// <summary>查询模式 × 危险等级的决策；未知枚举或缺失行返回 false（调用方 fail-closed）。</summary>
    /// <param name="mode">权限模式。</param>
    /// <param name="level">危险等级。</param>
    /// <param name="decision">查询到的决策。</param>
    /// <returns>命中矩阵返回 true。</returns>
    public bool TryGetRiskDecision(PermissionMode mode, CommandDangerLevel level, out PermissionMatrixDecision decision) {
        if (RiskActions.TryGetValue(mode, out var byLevel) && byLevel.TryGetValue(level, out var found)) {
            decision = found;
            return true;
        }
        decision = PermissionMatrixDecision.FailClosed;
        return false;
    }

    /// <summary>查询删除流程决策；未知枚举或缺失行返回 false（调用方 fail-closed）。</summary>
    /// <param name="mode">权限模式。</param>
    /// <param name="decision">查询到的决策。</param>
    /// <returns>命中矩阵返回 true。</returns>
    public bool TryGetDeleteDecision(PermissionMode mode, out PermissionMatrixDecision decision) {
        if (DeleteActions.TryGetValue(mode, out var found)) {
            decision = found;
            return true;
        }
        decision = PermissionMatrixDecision.FailClosed;
        return false;
    }

    /// <summary>
    /// 从 YAML 文本严格解析决策矩阵；版本不符、未知键、缺失模式/等级/字段、非法动作均抛错。
    /// </summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（错误信息用）。</param>
    /// <returns>解析后的矩阵。</returns>
    public static PermissionDecisionMatrix Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, source, ["version", "risk_actions", "delete_actions"], prefix: null);

        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 1)
            throw SimpleYaml.Fail(source, root, $"不支持的 version={version}（期望 1）");

        var riskMap = SimpleYaml.TryGetMapping(root, "risk_actions", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填映射 'risk_actions'");
        EnsureExactModeKeys(riskMap, source, "risk_actions");

        var riskActions = new Dictionary<PermissionMode, FrozenDictionary<CommandDangerLevel, PermissionMatrixDecision>>();
        foreach (var mode in AllModes) {
            var modeKey = ModeKey(mode);
            var levelMap = SimpleYaml.TryGetMapping(riskMap, modeKey, source)
                ?? throw SimpleYaml.Fail(source, riskMap, $"risk_actions 缺少模式 '{modeKey}'");
            var expectedLevelKeys = AllLevels.Select(LevelKey).ToArray();
            EnsureExactKeys(levelMap, source, expectedLevelKeys, $"risk_actions.{modeKey}");

            var byLevel = new Dictionary<CommandDangerLevel, PermissionMatrixDecision>();
            foreach (var level in AllLevels) {
                var levelKey = LevelKey(level);
                var decisionMap = SimpleYaml.TryGetMapping(levelMap, levelKey, source)
                    ?? throw SimpleYaml.Fail(source, levelMap, $"risk_actions.{modeKey} 缺少等级 '{levelKey}'");
                byLevel.Add(level, ParseDecision(decisionMap, source, $"risk_actions.{modeKey}.{levelKey}"));
            }
            riskActions.Add(mode, byLevel.ToFrozenDictionary());
        }

        var deleteMap = SimpleYaml.TryGetMapping(root, "delete_actions", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填映射 'delete_actions'");
        EnsureExactModeKeys(deleteMap, source, "delete_actions");
        var deleteActions = new Dictionary<PermissionMode, PermissionMatrixDecision>();
        foreach (var mode in AllModes) {
            var modeKey = ModeKey(mode);
            var decisionMap = SimpleYaml.TryGetMapping(deleteMap, modeKey, source)
                ?? throw SimpleYaml.Fail(source, deleteMap, $"delete_actions 缺少模式 '{modeKey}'");
            deleteActions.Add(mode, ParseDecision(decisionMap, source, $"delete_actions.{modeKey}"));
        }

        return new PermissionDecisionMatrix {
            RiskActions = riskActions.ToFrozenDictionary(),
            DeleteActions = deleteActions.ToFrozenDictionary(),
        };
    }

    private static PermissionMatrixDecision ParseDecision(YamlMappingNode map, string source, string path) {
        EnsureOnlyKeys(map, source, ["action", "audit_result"], path);
        var actionRaw = SimpleYaml.RequireScalar(map, "action", source);
        var auditResult = SimpleYaml.RequireScalar(map, "audit_result", source);
        var action = actionRaw switch {
            "allow" => PermissionDecisionAction.Allow,
            "ask" => PermissionDecisionAction.Ask,
            "deny" => PermissionDecisionAction.Deny,
            "audit_only" => PermissionDecisionAction.AuditOnly,
            _ => throw SimpleYaml.Fail(source, map, $"{path} 含非法 action '{actionRaw}'（允许: allow|ask|deny|audit_only）"),
        };
        return new PermissionMatrixDecision(action, auditResult);
    }

    private static void EnsureExactModeKeys(YamlMappingNode map, string source, string path) {
        var expected = AllModes.Select(ModeKey).ToArray();
        EnsureExactKeys(map, source, expected, path);
    }

    private static void EnsureExactKeys(YamlMappingNode map, string source, string[] expected, string path) {
        EnsureOnlyKeys(map, source, expected, path);
        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (var keyNode in map.Children.Keys) {
            if (keyNode is YamlScalarNode scalar && scalar.Value is not null)
                actual.Add(scalar.Value);
        }
        foreach (var key in expected) {
            if (!actual.Contains(key))
                throw SimpleYaml.Fail(source, map, $"{path} 缺少必填项 '{key}'");
        }
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, string source, string[] allowed, string? prefix) {
        foreach (var keyNode in map.Children.Keys) {
            if (keyNode is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw SimpleYaml.Fail(source, keyNode, "映射的键必须是非空标量");
            if (Array.IndexOf(allowed, scalar.Value) < 0) {
                var full = prefix is null ? scalar.Value : $"{prefix}.{scalar.Value}";
                throw SimpleYaml.Fail(source, keyNode, $"未知字段 '{full}'");
            }
        }
    }

    private static PermissionDecisionMatrix LoadDefault() {
        using var stream = typeof(PermissionDecisionMatrix).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[PERMISSION-MATRIX] 缺少内嵌资源 {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), ResourceName);
    }
}