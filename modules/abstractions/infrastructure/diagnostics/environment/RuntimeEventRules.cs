namespace Infrastructure.Diagnostics;

/// <summary>推荐投递触发原语（DSG074）— 可组合；每个原语对应状态机的一条显式守卫转换。</summary>
public enum RuntimeDeliveryTrigger {
    /// <summary>第 0 轮初始环境捕获（查询首轮收集前：Git 快照/冲突探测结果经状态机投递）。</summary>
    RoundZero,

    /// <summary>每个迭代步立即投递（不可与其他 trigger 组合）。</summary>
    EveryStep,

    /// <summary>轮次推进（TODO 轮次更新/新轮次）。</summary>
    Round,

    /// <summary>每次检测到新的 git commit 事件。</summary>
    EveryCommit,

    /// <summary>距上次投递达到固定间隔（interval_seconds，如 600 = 10 分钟）。</summary>
    Interval,

    /// <summary>定时器周期到期（timer_seconds）。</summary>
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

/// <summary>推荐投递策略（DSG073/DSG074）— 触发原语列表 + 时间参数 + 收尾策略。</summary>
public sealed record RuntimeEventDeliveryLevel {
    /// <summary>等级 id（urgent/normal/timer）。</summary>
    public required string Name { get; init; }

    /// <summary>人读标签（含序号）。</summary>
    public required string Label { get; init; }

    /// <summary>触发原语列表（声明顺序；决定该策略在哪些时机投递推荐）。</summary>
    public required IReadOnlyList<RuntimeDeliveryTrigger> Triggers { get; init; }

    /// <summary>interval 触发原语的间隔秒数（未含 interval 时为 0）。</summary>
    public int IntervalSeconds { get; init; }

    /// <summary>timer 触发原语的周期秒数（未含 timer 时为 0）。</summary>
    public int TimerSeconds { get; init; }

    /// <summary>收尾前是否强制 flush 未投递事件。</summary>
    public bool FlushOnEnd { get; init; }

    /// <summary>是否声明了指定触发原语。</summary>
    public bool HasTrigger(RuntimeDeliveryTrigger trigger) {
        for (var i = 0; i < Triggers.Count; i++) {
            if (Triggers[i] == trigger) return true;
        }
        return false;
    }
}

/// <summary>第 0 轮环境预检配置（DSG074）— 要探测的工具与项目指令文件清单。</summary>
public sealed record RuntimeRoundZeroConfig {
    /// <summary>要探测可用性与版本的工具名（见 <see cref="EnvironmentRoundZeroProbe.SupportedTools"/>）。</summary>
    public IReadOnlyList<string> Tools { get; init; } = [];

    /// <summary>要探测是否存在的项目指令文件名（相对工作目录，如 AGENTS.md / CLAUDE.md）。</summary>
    public IReadOnlyList<string> InstructionFiles { get; init; } = [];

    /// <summary>单个工具版本探测进程超时毫秒（tools 非空时必须大于 0）。</summary>
    public int ToolTimeoutMs { get; init; }

    /// <summary>与具体项目无关的通用推荐工具（如 python）— 缺失时也纳入首轮安装推荐。</summary>
    public IReadOnlyList<string> UniversalRecommendTools { get; init; } = [];

    /// <summary>按项目文件识别依赖工具：工具名 → 命中任一文件/glob 即视为项目需要（如 node → package.json）。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ProjectMarkers { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>缺失工具安装策略：recommend（仅推荐安装命令，默认）/ background（全后台自动安装）/ off。</summary>
    public string InstallMode { get; init; } = InstallModeRecommend;

    /// <summary>后台自动安装命令超时毫秒（install_mode=background 且 tools 非空时必须大于 0）。</summary>
    public int InstallTimeoutMs { get; init; }

    /// <summary>仅推荐安装命令。</summary>
    public const string InstallModeRecommend = "recommend";

    /// <summary>全后台自动安装。</summary>
    public const string InstallModeBackground = "background";

    /// <summary>不推荐也不安装。</summary>
    public const string InstallModeOff = "off";
}

/// <summary>单条运行时事件路由规则（DSG072/DSG073）。</summary>
public sealed record RuntimeEventRule {
    /// <summary>事件类型。</summary>
    public required string Kind { get; init; }

    /// <summary>所属感知分类。</summary>
    public string Category { get; init; } = "system";

    /// <summary>单条规则开关；false 时静默丢弃。</summary>
    public bool Enabled { get; init; } = true;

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
/// 运行时环境事件路由规则 — <c>resources/config/runtime_events.yml</c> 唯一加载入口（DSG072/DSG073/DSG074）。
/// <para>严格校验 version=3、分类/等级引用、trigger 原语与时间参数；坏规则 fail-fast，未登记 kind 回退安静入收件箱。</para>
/// </summary>
public sealed class RuntimeEventRules {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Infrastructure.runtime_events.yml";

    private static readonly Lazy<RuntimeEventRules> s_default = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly FrozenDictionary<string, RuntimeDeliveryTrigger> s_triggers =
        new Dictionary<string, RuntimeDeliveryTrigger>(StringComparer.Ordinal) {
            ["round_zero"] = RuntimeDeliveryTrigger.RoundZero,
            ["every_step"] = RuntimeDeliveryTrigger.EveryStep,
            ["round"] = RuntimeDeliveryTrigger.Round,
            ["every_commit"] = RuntimeDeliveryTrigger.EveryCommit,
            ["interval"] = RuntimeDeliveryTrigger.Interval,
            ["timer"] = RuntimeDeliveryTrigger.Timer,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private readonly Dictionary<string, RuntimeEventRule> _rules;
    private readonly Dictionary<string, RuntimeCategoryRule> _categories;
    private readonly Dictionary<string, RuntimeEventDeliveryLevel> _deliveryLevels;
    private readonly RuntimeRoundZeroConfig _roundZero;

    private RuntimeEventRules(
        Dictionary<string, RuntimeEventRule> rules,
        Dictionary<string, RuntimeCategoryRule> categories,
        Dictionary<string, RuntimeEventDeliveryLevel> deliveryLevels,
        RuntimeRoundZeroConfig roundZero) {
        _rules = rules;
        _categories = categories;
        _deliveryLevels = deliveryLevels;
        _roundZero = roundZero;
    }

    /// <summary>第 0 轮环境预检配置（工具版本 + 指令文件）。</summary>
    public RuntimeRoundZeroConfig RoundZero => _roundZero;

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
                Name = "urgent", Label = "1-紧急", Triggers = [RuntimeDeliveryTrigger.EveryStep], FlushOnEnd = true,
            };
    }

    /// <summary>解析 YAML 文本；版本不符、未知分类/等级/trigger、缺时间参数、重复键或非法布尔值均抛错。</summary>
    public static RuntimeEventRules Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["version", "categories", "delivery", "rules", "round_zero"], source, "顶层");
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 3)
            throw Fail(source, $"不支持的 version={version}（期望 3）");

        var categories = ParseCategories(root, source);
        var levels = ParseDeliveryLevels(root, source);
        var rules = ParseRules(root, source, categories, levels);
        var roundZero = ParseRoundZero(root, source);
        return new RuntimeEventRules(rules, categories, levels, roundZero);
    }

    private static RuntimeRoundZeroConfig ParseRoundZero(YamlMappingNode root, string source) {
        var node = SimpleYaml.TryGetMapping(root, "round_zero", source);
        if (node is null) return new RuntimeRoundZeroConfig();
        EnsureOnlyKeys(node, ["tools", "instruction_files", "tool_timeout_ms", "install_mode", "install_timeout_ms", "universal_recommend_tools", "project_markers"], source, "round_zero");
        var tools = SimpleYaml.GetScalarList(node, "tools", source);
        var files = SimpleYaml.GetScalarList(node, "instruction_files", source);
        var universal = SimpleYaml.GetScalarList(node, "universal_recommend_tools", source);
        var timeout = SimpleYaml.TryGetInt(node, "tool_timeout_ms", source) ?? 0;
        var installMode = SimpleYaml.TryGetScalar(node, "install_mode") ?? RuntimeRoundZeroConfig.InstallModeRecommend;
        if (installMode is not (RuntimeRoundZeroConfig.InstallModeRecommend
            or RuntimeRoundZeroConfig.InstallModeBackground or RuntimeRoundZeroConfig.InstallModeOff))
            throw Fail(source, $"round_zero.install_mode 非法 '{installMode}'（允许: recommend/background/off）");
        var installTimeout = SimpleYaml.TryGetInt(node, "install_timeout_ms", source) ?? 0;
        if (installTimeout < 0)
            throw Fail(source, "round_zero.install_timeout_ms 不能为负数");
        if (installMode == RuntimeRoundZeroConfig.InstallModeBackground && tools.Count > 0 && installTimeout <= 0)
            throw Fail(source, "round_zero.install_mode=background 且配置 tools 时 install_timeout_ms 必须大于 0");
        var seenTools = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in tools) {
            if (!EnvironmentRoundZeroProbe.IsSupportedTool(tool))
                throw Fail(source, $"round_zero.tools 含不支持的工具 '{tool}'（允许: {string.Join("/", EnvironmentRoundZeroProbe.SupportedTools)}）");
            if (!seenTools.Add(tool))
                throw Fail(source, $"round_zero.tools 含重复工具 '{tool}'");
        }
        var seenFiles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files) {
            if (file.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(file))
                throw Fail(source, $"round_zero.instruction_files 必须是工作目录内相对路径: '{file}'");
            if (!seenFiles.Add(file))
                throw Fail(source, $"round_zero.instruction_files 含重复文件 '{file}'");
        }
        if (tools.Count > 0 && timeout <= 0)
            throw Fail(source, "round_zero.tool_timeout_ms 在配置 tools 时必须大于 0");
        var universalSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in universal) {
            if (!seenTools.Contains(tool))
                throw Fail(source, $"round_zero.universal_recommend_tools 的 '{tool}' 必须在 tools 中声明");
            if (!universalSet.Add(tool))
                throw Fail(source, $"round_zero.universal_recommend_tools 含重复工具 '{tool}'");
        }
        var markers = ParseProjectMarkers(node, source);
        return new RuntimeRoundZeroConfig {
            Tools = tools,
            InstructionFiles = files,
            ToolTimeoutMs = tools.Count > 0 ? timeout : 0,
            InstallMode = installMode,
            InstallTimeoutMs = installTimeout,
            UniversalRecommendTools = universal,
            ProjectMarkers = markers,
        };
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ParseProjectMarkers(YamlMappingNode node, string source) {
        var markersNode = SimpleYaml.TryGetMapping(node, "project_markers", source);
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (markersNode is null) return result;
        foreach (var pair in markersNode.Children) {
            var tool = RequireKey(pair.Key, source, "round_zero.project_markers");
            if (!EnvironmentRoundZeroProbe.IsSupportedTool(tool))
                throw Fail(source, $"round_zero.project_markers 含不支持的工具 '{tool}'");
            var list = SimpleYaml.GetScalarList(markersNode, tool, source);
            if (list.Count == 0)
                throw Fail(source, $"round_zero.project_markers.{tool} 不能为空");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var marker in list) {
                if (marker.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(marker))
                    throw Fail(source, $"round_zero.project_markers.{tool} 必须是工作目录内相对路径/glob: '{marker}'");
                if (!seen.Add(marker))
                    throw Fail(source, $"round_zero.project_markers.{tool} 含重复标记 '{marker}'");
            }
            result[tool] = list;
        }
        return result;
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
            EnsureOnlyKeys(map, ["label", "triggers", "interval_seconds", "timer_seconds", "flush_on_end"], source, $"delivery.{name}");
            var triggers = ParseTriggers(map, name, source);
            var interval = SimpleYaml.TryGetInt(map, "interval_seconds", source) ?? 0;
            var timer = SimpleYaml.TryGetInt(map, "timer_seconds", source) ?? 0;
            if (triggers.Contains(RuntimeDeliveryTrigger.Interval) && interval <= 0)
                throw Fail(source, $"delivery.{name}.interval_seconds 在包含 interval 时必须大于 0");
            if (!triggers.Contains(RuntimeDeliveryTrigger.Interval) && interval != 0)
                throw Fail(source, $"delivery.{name}.interval_seconds 仅在包含 interval trigger 时允许");
            if (triggers.Contains(RuntimeDeliveryTrigger.Timer) && timer <= 0)
                throw Fail(source, $"delivery.{name}.timer_seconds 在包含 timer 时必须大于 0");
            if (!triggers.Contains(RuntimeDeliveryTrigger.Timer) && timer != 0)
                throw Fail(source, $"delivery.{name}.timer_seconds 仅在包含 timer trigger 时允许");
            var level = new RuntimeEventDeliveryLevel {
                Name = name,
                Label = RequireString(map, "label", source, $"delivery.{name}.label"),
                Triggers = triggers,
                IntervalSeconds = interval,
                TimerSeconds = timer,
                FlushOnEnd = RequireBool(map, "flush_on_end", source, $"delivery.{name}.flush_on_end"),
            };
            if (!result.TryAdd(name, level))
                throw Fail(source, $"delivery 含重复等级 '{name}'");
        }
        return result;
    }

    private static IReadOnlyList<RuntimeDeliveryTrigger> ParseTriggers(YamlMappingNode map, string name, string source) {
        var raw = SimpleYaml.GetScalarList(map, "triggers", source);
        if (raw.Count == 0)
            throw Fail(source, $"delivery.{name}.triggers 缺失或为空");
        var triggers = new List<RuntimeDeliveryTrigger>(raw.Count);
        var seen = new HashSet<RuntimeDeliveryTrigger>();
        foreach (var item in raw) {
            if (!s_triggers.TryGetValue(item, out var trigger))
                throw Fail(source, $"delivery.{name}.triggers 含非法原语 '{item}'（允许: round_zero/every_step/round/every_commit/interval/timer）");
            if (!seen.Add(trigger))
                throw Fail(source, $"delivery.{name}.triggers 含重复原语 '{item}'");
            triggers.Add(trigger);
        }
        if (triggers.Contains(RuntimeDeliveryTrigger.EveryStep) && triggers.Count > 1)
            throw Fail(source, $"delivery.{name}.triggers 的 every_step 不能与其他原语组合");
        return triggers;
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
        EnsureOnlyKeys(map, ["category", "enabled", "hint", "email", "delivery", "bootstrap"], source, $"rules.{kind}");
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