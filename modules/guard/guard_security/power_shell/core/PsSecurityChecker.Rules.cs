namespace JoinCode.Guard.Security.PowerShell;

public static partial class PsSecurityChecker {
    private const string RulesResourceName = "JoinCode.Guard.ps_security_rules.yml";
    private static readonly Lazy<PsSecurityRule[]> SharedRules = new(LoadRules, LazyThreadSafetyMode.ExecutionAndPublication);

    private sealed record PsSecurityRule(string Id, int Order, bool Required, bool Enabled, Func<PsCheckContext, PsSecurityResult> Check);

    private static Func<PsCheckContext, PsSecurityResult>? ResolveRule(string id) => id switch {
        "invoke-expression" => CheckInvokeExpression,
        "dynamic-command-name" => CheckDynamicCommandName,
        "encoded-command" => CheckEncodedCommand,
        "pwsh-command-or-file" => CheckPwshCommandOrFile,
        "download-cradles" => CheckDownloadCradles,
        "download-utilities" => CheckDownloadUtilities,
        "add-type" => CheckAddType,
        "com-object" => CheckComObject,
        "dangerous-file-path-execution" => CheckDangerousFilePathExecution,
        "invoke-item" => CheckInvokeItem,
        "scheduled-task" => CheckScheduledTask,
        "foreach-member-name" => CheckForEachMemberName,
        "start-process" => CheckStartProcess,
        "script-block-injection" => CheckScriptBlockInjection,
        "sub-expressions" => CheckSubExpressions,
        "expandable-strings" => CheckExpandableStrings,
        "splatting" => CheckSplatting,
        "stop-parsing" => CheckStopParsing,
        "member-invocations" => CheckMemberInvocations,
        "type-literals" => CheckTypeLiterals,
        "env-var-manipulation" => CheckEnvVarManipulation,
        "module-loading" => CheckModuleLoading,
        "runtime-state-manipulation" => CheckRuntimeStateManipulation,
        "wmi-process-spawn" => CheckWmiProcessSpawn,
        _ => null,
    };

    private static PsSecurityRule[] LoadRules() {
        var assembly = typeof(PsSecurityChecker).Assembly;
        using var stream = assembly.GetManifestResourceStream(RulesResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{RulesResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return ParseRules(reader.ReadToEnd(), "embedded:" + RulesResourceName);
    }

    internal static int ParseRuleCountForTest(string yaml, string source) => ParseRules(yaml, source).Length;

    private static PsSecurityRule[] ParseRules(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is not ("version" or "rules")) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "version 必须为 1");
        }
        var rulesNode = SimpleYaml.TryGetMapping(root, "rules", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'rules'");

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenOrders = new HashSet<int>();
        var parsed = new List<PsSecurityRule>();
        foreach (var entry in rulesNode.Children) {
            if (entry.Key is not YamlScalarNode { Value: { } rawId } || entry.Value is not YamlMappingNode body) {
                throw SimpleYaml.Fail(source, entry.Value, "rules 条目必须是 映射 节点");
            }
            var id = rawId;
            if (!seenIds.Add(id)) throw SimpleYaml.Fail(source, body, $"规则 id '{id}' 重复");
            var check = ResolveRule(id)
                ?? throw SimpleYaml.Fail(source, body, $"未知规则 id '{id}'（无对应已注册实现）");
            foreach (var key in body.Children.Keys) {
                if (key is not YamlScalarNode { Value: "order" or "required" or "enabled" }) {
                    throw SimpleYaml.Fail(source, body, $"规则 '{id}' 含未知字段 '{(key as YamlScalarNode)?.Value}'");
                }
            }
            var order = SimpleYaml.TryGetInt(body, "order", source)
                ?? throw SimpleYaml.Fail(source, body, $"规则 '{id}' 缺少 order");
            var required = ParseBool(body, "required", id, source);
            var enabled = ParseBool(body, "enabled", id, source);
            if (required && !enabled) {
                throw SimpleYaml.Fail(source, body, $"必检规则 '{id}' 不允许 enabled: false");
            }
            if (!seenOrders.Add(order)) throw SimpleYaml.Fail(source, body, $"规则 order {order} 重复");
            parsed.Add(new PsSecurityRule(id, order, required, enabled, check));
        }

        foreach (var id in RegisteredIds()) {
            if (!seenIds.Contains(id)) throw SimpleYaml.Fail(source, rulesNode, $"YAML 缺少已注册规则 '{id}'");
        }
        return [.. parsed.Where(r => r.Enabled).OrderBy(r => r.Order)];
    }

    private static IEnumerable<string> RegisteredIds() => [
        "invoke-expression", "dynamic-command-name", "encoded-command", "pwsh-command-or-file",
        "download-cradles", "download-utilities", "add-type", "com-object",
        "dangerous-file-path-execution", "invoke-item", "scheduled-task", "foreach-member-name",
        "start-process", "script-block-injection", "sub-expressions", "expandable-strings",
        "splatting", "stop-parsing", "member-invocations", "type-literals",
        "env-var-manipulation", "module-loading", "runtime-state-manipulation", "wmi-process-spawn",
    ];

    private static bool ParseBool(YamlMappingNode body, string key, string id, string source) {
        var value = SimpleYaml.RequireScalar(body, key, source);
        return value switch {
            "true" => true,
            "false" => false,
            _ => throw SimpleYaml.Fail(source, body, $"规则 '{id}' 的 {key} 必须为 true/false"),
        };
    }
}