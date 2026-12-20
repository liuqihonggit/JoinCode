namespace Infrastructure.Diagnostics;

/// <summary>单条运行时事件路由规则（DSG072）。</summary>
public sealed record RuntimeEventRule {
    /// <summary>事件类型。</summary>
    public required string Kind { get; init; }

    /// <summary>投递动作：inbox / hint / notify_human / guard。</summary>
    public required string Action { get; init; }

    /// <summary>是否进入 AI 可忽略提示通道。</summary>
    public bool Hint { get; init; }

    /// <summary>是否直接通知人（邮件等，不调用 AI）。</summary>
    public bool Email { get; init; }
}

/// <summary>
/// 运行时环境事件路由规则 — <c>resources/config/runtime_events.yml</c> 唯一加载入口（DSG072）。
/// <para>严格校验 version/action/布尔字段；坏规则 fail-closed，未登记 kind 回退 inbox。</para>
/// </summary>
public sealed class RuntimeEventRules {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Infrastructure.runtime_events.yml";

    /// <summary>默认动作。</summary>
    public const string DefaultAction = "inbox";

    private static readonly Lazy<RuntimeEventRules> s_default = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly FrozenSet<string> s_actions = new[] { "inbox", "hint", "notify_human", "guard" }
        .ToFrozenSet(StringComparer.Ordinal);

    private readonly Dictionary<string, RuntimeEventRule> _rules;

    private RuntimeEventRules(Dictionary<string, RuntimeEventRule> rules) => _rules = rules;

    /// <summary>默认规则（内嵌 YAML 严格加载）。</summary>
    public static RuntimeEventRules Default => s_default.Value;

    /// <summary>按事件类型查规则；未登记时返回默认 inbox 规则。</summary>
    public RuntimeEventRule Resolve(string kind) =>
        _rules.TryGetValue(kind, out var rule)
            ? rule
            : new RuntimeEventRule { Kind = kind, Action = DefaultAction, Hint = false, Email = false };

    /// <summary>解析 YAML 文本；版本不符、未知 action、重复 kind 或非法布尔值均抛错。</summary>
    public static RuntimeEventRules Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["version", "rules"], source, "顶层");
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 1)
            throw Fail(source, $"不支持的 version={version}（期望 1）");
        var rulesNode = SimpleYaml.TryGetMapping(root, "rules", source)
            ?? throw Fail(source, "缺少必填映射 'rules'");
        if (rulesNode.Children.Count == 0)
            throw Fail(source, "rules 不能为空");

        var rules = new Dictionary<string, RuntimeEventRule>(StringComparer.Ordinal);
        foreach (var pair in rulesNode.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value))
                throw Fail(source, "rules 的键必须是非空标量");
            var kind = keyScalar.Value;
            if (!rules.TryAdd(kind, ParseRule(pair.Value, kind, source)))
                throw Fail(source, $"rules 含重复事件类型 '{kind}'");
        }
        return new RuntimeEventRules(rules);
    }

    private static RuntimeEventRule ParseRule(YamlNode node, string kind, string source) {
        if (node is not YamlMappingNode map)
            throw Fail(source, $"rules.{kind} 必须是映射");
        EnsureOnlyKeys(map, ["action", "hint", "email"], source, $"rules.{kind}");
        var action = SimpleYaml.TryGetScalar(map, "action");
        if (string.IsNullOrWhiteSpace(action) || !s_actions.Contains(action))
            throw Fail(source, $"rules.{kind}.action 非法 '{action ?? "(空)"}'（允许: inbox/hint/notify_human/guard）");
        return new RuntimeEventRule {
            Kind = kind,
            Action = action,
            Hint = ReadBool(map, "hint", source, $"rules.{kind}.hint"),
            Email = ReadBool(map, "email", source, $"rules.{kind}.email"),
        };
    }

    private static bool ReadBool(YamlMappingNode map, string key, string source, string location) {
        var raw = SimpleYaml.TryGetScalar(map, key);
        if (raw is null) return false;
        if (!bool.TryParse(raw, out var value))
            throw Fail(source, $"{location} 必须是 true/false，实际为 '{raw}'");
        return value;
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IReadOnlyCollection<string> allowed, string source, string location) {
        var allowedSet = allowed as ISet<string> ?? allowed.ToHashSet(StringComparer.Ordinal);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value) || !allowedSet.Contains(scalar.Value))
                throw Fail(source, $"{location} 含未知字段 '{pair.Key}'");
        }
    }

    private static InvalidOperationException Fail(string source, string message) =>
        new($"[RUNTIME-EVENTS] {source}: {message}");

    private static RuntimeEventRules LoadDefault() {
        using var stream = typeof(RuntimeEventRules).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[RUNTIME-EVENTS] 缺少内嵌资源 {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), ResourceName);
    }
}