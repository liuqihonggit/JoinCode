namespace Infrastructure.Diagnostics;

/// <summary>投递节拍（DSG073）：每步 / TODO轮次或间隔 / 定时。</summary>
public enum RuntimeDeliveryCadence {
    /// <summary>每个迭代步立即投递。</summary>
    EveryStep,

    /// <summary>TODO 列表轮次更新或达到间隔时投递。</summary>
    TodoRoundOrInterval,

    /// <summary>达到间隔时投递。</summary>
    Timer,
}

/// <summary>感知分类规则（DSG073）。</summary>
public sealed record RuntimeCategoryRule {
    /// <summary>分类 id。</summary>
    public required string Name { get; init; }

    /// <summary>人读标签。</summary>
    public required string Label { get; init; }

    /// <summary>分类总开关；false 时该分类事件全部静默丢弃。</summary>
    public bool Enabled { get; init; }
}

/// <summary>投递等级规则（DSG073）。</summary>
public sealed record RuntimeEventDeliveryLevel {
    /// <summary>等级 id（urgent/normal/timer）。</summary>
    public required string Name { get; init; }

    /// <summary>人读标签（含序号）。</summary>
    public required string Label { get; init; }

    /// <summary>投递节拍。</summary>
    public required RuntimeDeliveryCadence Cadence { get; init; }

    /// <summary>间隔秒数（EveryStep 为 0）。</summary>
    public int IntervalSeconds { get; init; }

    /// <summary>收尾前是否强制 flush 未投递事件。</summary>
    public bool FlushOnEnd { get; init; }
}

/// <summary>单条运行时事件路由规则（DSG072/DSG073）。</summary>
public sealed record RuntimeEventRule {
    /// <summary>事件类型。</summary>
    public required string Kind { get; init; }

    /// <summary>所属感知分类。</summary>
    public string Category { get; init; } = "system";

    /// <summary>单条规则开关；false 时静默丢弃。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>投递动作：inbox / hint / notify_human / guard。</summary>
    public required string Action { get; init; }

    /// <summary>是否进入 AI 可忽略提示通道。</summary>
    public bool Hint { get; init; }

    /// <summary>是否直接通知人（邮件等，不调用 AI）。</summary>
    public bool Email { get; init; }

    /// <summary>投递等级 id。</summary>
    public string Delivery { get; init; } = "urgent";

    /// <summary>是否允许 0 轮冲突引导（仅 git_worktree_overlap 使用）。</summary>
    public bool Bootstrap { get; init; }
}

/// <summary>
/// 运行时环境事件路由规则 — <c>resources/config/runtime_events.yml</c> 唯一加载入口（DSG072/DSG073）。
/// <para>严格校验 version=2、分类/等级引用、action 枚举与布尔字段；坏规则 fail-closed，未登记 kind 回退 inbox。</para>
/// </summary>
public sealed class RuntimeEventRules {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Infrastructure.runtime_events.yml";

    /// <summary>默认动作。</summary>
    public const string DefaultAction = "inbox";

    private static readonly Lazy<RuntimeEventRules> s_default = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly FrozenSet<string> s_actions = new[] { "inbox", "hint", "notify_human", "guard" }
        .ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenDictionary<string, RuntimeDeliveryCadence> s_cadences =
        new Dictionary<string, RuntimeDeliveryCadence>(StringComparer.Ordinal) {
            ["every_step"] = RuntimeDeliveryCadence.EveryStep,
            ["todo_round_or_interval"] = RuntimeDeliveryCadence.TodoRoundOrInterval,
            ["timer"] = RuntimeDeliveryCadence.Timer,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private readonly Dictionary<string, RuntimeEventRule> _rules;
    private readonly Dictionary<string, RuntimeCategoryRule> _categories;
    private readonly Dictionary<string, RuntimeEventDeliveryLevel> _deliveryLevels;

    private RuntimeEventRules(
        Dictionary<string, RuntimeEventRule> rules,
        Dictionary<string, RuntimeCategoryRule> categories,
        Dictionary<string, RuntimeEventDeliveryLevel> deliveryLevels) {
        _rules = rules;
        _categories = categories;
        _deliveryLevels = deliveryLevels;
    }

    /// <summary>默认规则（内嵌 YAML 严格加载）。</summary>
    public static RuntimeEventRules Default => s_default.Value;

    /// <summary>全部感知分类（按 YAML 声明顺序）。</summary>
    public IReadOnlyDictionary<string, RuntimeCategoryRule> Categories => _categories;

    /// <summary>全部投递等级（按 YAML 声明顺序）。</summary>
    public IReadOnlyDictionary<string, RuntimeEventDeliveryLevel> DeliveryLevels => _deliveryLevels;

    /// <summary>按事件类型查规则；未登记时返回默认 inbox 规则。</summary>
    public RuntimeEventRule Resolve(string kind) =>
        _rules.TryGetValue(kind, out var rule)
            ? rule
            : new RuntimeEventRule {
                Kind = kind,
                Category = "system",
                Enabled = true,
                Action = DefaultAction,
                Hint = false,
                Email = false,
                Delivery = "urgent",
            };

    /// <summary>规则与所属分类是否同时启用。</summary>
    public bool IsEnabled(string kind) {
        var rule = Resolve(kind);
        return IsEnabled(rule);
    }

    /// <summary>规则与所属分类是否同时启用。</summary>
    public bool IsEnabled(RuntimeEventRule rule) {
        ArgumentNullException.ThrowIfNull(rule);
        if (!rule.Enabled) return false;
        return !_categories.TryGetValue(rule.Category, out var category) || category.Enabled;
    }

    /// <summary>取规则对应的投递等级；未知等级回退 urgent 语义。</summary>
    public RuntimeEventDeliveryLevel ResolveDelivery(RuntimeEventRule rule) {
        ArgumentNullException.ThrowIfNull(rule);
        return _deliveryLevels.TryGetValue(rule.Delivery, out var level)
            ? level
            : new RuntimeEventDeliveryLevel {
                Name = "urgent", Label = "1-紧急", Cadence = RuntimeDeliveryCadence.EveryStep, IntervalSeconds = 0, FlushOnEnd = true,
            };
    }

    /// <summary>解析 YAML 文本；版本不符、未知分类/等级/cadence、重复键或非法布尔值均抛错。</summary>
    public static RuntimeEventRules Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["version", "categories", "delivery", "rules"], source, "顶层");
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 2)
            throw Fail(source, $"不支持的 version={version}（期望 2）");

        var categories = ParseCategories(root, source);
        var levels = ParseDeliveryLevels(root, source);
        var rules = ParseRules(root, source, categories, levels);
        return new RuntimeEventRules(rules, categories, levels);
    }

    private static Dictionary<string, RuntimeCategoryRule> ParseCategories(YamlMappingNode root, string source) {
        var node = SimpleYaml.TryGetMapping(root, "categories", source)
            ?? throw Fail(source, "缺少必填映射 'categories'");
        if (node.Children.Count == 0)
            throw Fail(source, "categories 不能为空");
        var result = new Dictionary<string, RuntimeCategoryRule>(StringComparer.Ordinal);
        foreach (var pair in node.Children) {
            var name = RequireKey(pair.Key, source, "categories");
            var map = RequireMapping(pair.Value, source, $"categories.{name}");
            EnsureOnlyKeys(map, ["enabled", "label"], source, $"categories.{name}");
            var category = new RuntimeCategoryRule {
                Name = name,
                Enabled = RequireBool(map, "enabled", source, $"categories.{name}.enabled"),
                Label = RequireString(map, "label", source, $"categories.{name}.label"),
            };
            if (!result.TryAdd(name, category))
                throw Fail(source, $"categories 含重复分类 '{name}'");
        }
        return result;
    }

    private static Dictionary<string, RuntimeEventDeliveryLevel> ParseDeliveryLevels(YamlMappingNode root, string source) {
        var node = SimpleYaml.TryGetMapping(root, "delivery", source)
            ?? throw Fail(source, "缺少必填映射 'delivery'");
        if (node.Children.Count == 0)
            throw Fail(source, "delivery 不能为空");
        var result = new Dictionary<string, RuntimeEventDeliveryLevel>(StringComparer.Ordinal);
        foreach (var pair in node.Children) {
            var name = RequireKey(pair.Key, source, "delivery");
            var map = RequireMapping(pair.Value, source, $"delivery.{name}");
            EnsureOnlyKeys(map, ["label", "cadence", "interval_seconds", "flush_on_end"], source, $"delivery.{name}");
            var cadenceRaw = RequireString(map, "cadence", source, $"delivery.{name}.cadence");
            if (!s_cadences.TryGetValue(cadenceRaw, out var cadence))
                throw Fail(source, $"delivery.{name}.cadence 非法 '{cadenceRaw}'（允许: every_step/todo_round_or_interval/timer）");
            var interval = SimpleYaml.TryGetInt(map, "interval_seconds", source)
                ?? throw Fail(source, $"delivery.{name}.interval_seconds 缺失或非整数");
            if (cadence == RuntimeDeliveryCadence.EveryStep && interval != 0)
                throw Fail(source, $"delivery.{name}.interval_seconds 在 every_step 下必须为 0");
            if (cadence != RuntimeDeliveryCadence.EveryStep && interval <= 0)
                throw Fail(source, $"delivery.{name}.interval_seconds 必须大于 0");
            var level = new RuntimeEventDeliveryLevel {
                Name = name,
                Label = RequireString(map, "label", source, $"delivery.{name}.label"),
                Cadence = cadence,
                IntervalSeconds = interval,
                FlushOnEnd = RequireBool(map, "flush_on_end", source, $"delivery.{name}.flush_on_end"),
            };
            if (!result.TryAdd(name, level))
                throw Fail(source, $"delivery 含重复等级 '{name}'");
        }
        return result;
    }

    private static Dictionary<string, RuntimeEventRule> ParseRules(
        YamlMappingNode root,
        string source,
        IReadOnlyDictionary<string, RuntimeCategoryRule> categories,
        IReadOnlyDictionary<string, RuntimeEventDeliveryLevel> levels) {
        var rulesNode = SimpleYaml.TryGetMapping(root, "rules", source)
            ?? throw Fail(source, "缺少必填映射 'rules'");
        if (rulesNode.Children.Count == 0)
            throw Fail(source, "rules 不能为空");
        var rules = new Dictionary<string, RuntimeEventRule>(StringComparer.Ordinal);
        foreach (var pair in rulesNode.Children) {
            var kind = RequireKey(pair.Key, source, "rules");
            if (!rules.TryAdd(kind, ParseRule(pair.Value, kind, source, categories, levels)))
                throw Fail(source, $"rules 含重复事件类型 '{kind}'");
        }
        return rules;
    }

    private static RuntimeEventRule ParseRule(
        YamlNode node,
        string kind,
        string source,
        IReadOnlyDictionary<string, RuntimeCategoryRule> categories,
        IReadOnlyDictionary<string, RuntimeEventDeliveryLevel> levels) {
        if (node is not YamlMappingNode map)
            throw Fail(source, $"rules.{kind} 必须是映射");
        EnsureOnlyKeys(map, ["category", "enabled", "action", "hint", "email", "delivery", "bootstrap"], source, $"rules.{kind}");
        var action = RequireString(map, "action", source, $"rules.{kind}.action");
        if (!s_actions.Contains(action))
            throw Fail(source, $"rules.{kind}.action 非法 '{action}'（允许: inbox/hint/notify_human/guard）");
        var category = RequireString(map, "category", source, $"rules.{kind}.category");
        if (!categories.ContainsKey(category))
            throw Fail(source, $"rules.{kind}.category 引用了不存在的分类 '{category}'");
        var delivery = RequireString(map, "delivery", source, $"rules.{kind}.delivery");
        if (!levels.ContainsKey(delivery))
            throw Fail(source, $"rules.{kind}.delivery 引用了不存在的等级 '{delivery}'");
        return new RuntimeEventRule {
            Kind = kind,
            Category = category,
            Enabled = RequireBool(map, "enabled", source, $"rules.{kind}.enabled"),
            Action = action,
            Hint = RequireBool(map, "hint", source, $"rules.{kind}.hint"),
            Email = RequireBool(map, "email", source, $"rules.{kind}.email"),
            Delivery = delivery,
            Bootstrap = ReadOptionalBool(map, "bootstrap", source, $"rules.{kind}.bootstrap"),
        };
    }

    private static string RequireKey(YamlNode keyNode, string source, string location) {
        if (keyNode is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
            throw Fail(source, $"{location} 的键必须是非空标量");
        return scalar.Value;
    }

    private static YamlMappingNode RequireMapping(YamlNode node, string source, string location) =>
        node as YamlMappingNode ?? throw Fail(source, $"{location} 必须是映射");

    private static string RequireString(YamlMappingNode map, string key, string source, string location) {
        var raw = SimpleYaml.TryGetScalar(map, key);
        if (string.IsNullOrWhiteSpace(raw))
            throw Fail(source, $"{location} 缺失或为空");
        return raw;
    }

    private static bool RequireBool(YamlMappingNode map, string key, string source, string location) {
        var raw = SimpleYaml.TryGetScalar(map, key);
        if (raw is null)
            throw Fail(source, $"{location} 缺失（true/false）");
        if (!bool.TryParse(raw, out var value))
            throw Fail(source, $"{location} 必须是 true/false，实际为 '{raw}'");
        return value;
    }

    private static bool ReadOptionalBool(YamlMappingNode map, string key, string source, string location) {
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