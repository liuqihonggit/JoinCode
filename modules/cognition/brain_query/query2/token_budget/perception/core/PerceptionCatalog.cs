namespace Core.Query.Perception;

/// <summary>感知 provider 声明（providers.yaml）。</summary>
internal sealed record PerceptionProviderDescriptor(
    string Id, int Order, bool Enabled, string FeatureFlag, string Description);

/// <summary>感知选项声明（options.yaml）。</summary>
internal sealed record PerceptionOptionDescriptor(
    string Id, string Label, string Description, PerceptionOptionRisk Risk);

/// <summary>感知规则声明（rules.yaml）。</summary>
internal sealed record PerceptionRuleDescriptor(
    string Id, string Version, string Title, string Description,
    bool RequireDecision, bool AllowIgnore, string DefaultOption, IReadOnlyList<string> Options);

/// <summary>感知实验变体声明（experiments.yaml）。</summary>
internal sealed record PerceptionExperimentVariant(
    string Id, int Weight, IReadOnlyList<string> OptionOrder);

/// <summary>感知实验声明（experiments.yaml）。</summary>
internal sealed record PerceptionExperimentDescriptor(
    string Id, string Version, bool Enabled, string RuleId, string Description,
    IReadOnlyList<PerceptionExperimentVariant> Variants);

/// <summary>
/// 感知配置目录（DSG078）— 内嵌 providers/options/rules/experiments YAML 的唯一加载入口；
/// 校验重复 ID、引用完整性与默认选项合法性，解析失败 fail-closed。
/// </summary>
internal sealed class PerceptionCatalog {
    private const string ProviderResource = "JoinCode.Brain.Query.perception.providers.yaml";
    private const string OptionResource = "JoinCode.Brain.Query.perception.options.yaml";
    private const string RuleResource = "JoinCode.Brain.Query.perception.rules.yaml";
    private const string ExperimentResource = "JoinCode.Brain.Query.perception.experiments.yaml";

    private static readonly Lazy<PerceptionCatalog> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly IReadOnlyDictionary<string, PerceptionOptionDescriptor> _optionById;
    private readonly IReadOnlyDictionary<string, PerceptionRuleDescriptor> _ruleById;
    private readonly IReadOnlyDictionary<string, PerceptionExperimentDescriptor> _enabledExperimentByRule;

    /// <summary>默认目录（内嵌资源加载一次后复用）。</summary>
    public static PerceptionCatalog Default => SharedLazy.Value;

    /// <summary>provider 声明（保持 YAML 行序）。</summary>
    public IReadOnlyList<PerceptionProviderDescriptor> Providers { get; }

    /// <summary>选项声明（保持 YAML 行序）。</summary>
    public IReadOnlyList<PerceptionOptionDescriptor> Options { get; }

    /// <summary>规则声明（保持 YAML 行序）。</summary>
    public IReadOnlyList<PerceptionRuleDescriptor> Rules { get; }

    /// <summary>实验声明（保持 YAML 行序）。</summary>
    public IReadOnlyList<PerceptionExperimentDescriptor> Experiments { get; }

    private PerceptionCatalog(
        IReadOnlyList<PerceptionProviderDescriptor> providers,
        IReadOnlyList<PerceptionOptionDescriptor> options,
        IReadOnlyList<PerceptionRuleDescriptor> rules,
        IReadOnlyList<PerceptionExperimentDescriptor> experiments) {
        Providers = providers;
        Options = options;
        Rules = rules;
        Experiments = experiments;
        _optionById = options.ToFrozenDictionary(option => option.Id, StringComparer.Ordinal);
        _ruleById = rules.ToFrozenDictionary(rule => rule.Id, StringComparer.Ordinal);
        _enabledExperimentByRule = experiments
            .Where(experiment => experiment.Enabled)
            .GroupBy(experiment => experiment.RuleId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal)
            .ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>按规则 ID 取启用中的实验；未登记返回 null。</summary>
    public PerceptionExperimentDescriptor? FindExperimentForRule(string ruleId) =>
        _enabledExperimentByRule.TryGetValue(ruleId, out var experiment) ? experiment : null;

    /// <summary>按规则 ID 取声明；未登记直接抛错（不静默回退）。</summary>
    public PerceptionRuleDescriptor GetRule(string ruleId) =>
        _ruleById.TryGetValue(ruleId, out var rule)
            ? rule
            : throw new InvalidOperationException($"[PERCEPTION-CATALOG] 规则未登记: {ruleId}");

    /// <summary>把规则声明投影为带目录选项的推荐（唯一映射路径）。</summary>
    public PerceptionRecommendation BuildRecommendation(
        string ruleId, RecommendationId recommendationId, string body,
        ExperimentId? experimentId = null, string? experimentVariant = null) {
        var rule = GetRule(ruleId);
        var options = rule.Options
            .Select(id => _optionById.TryGetValue(id, out var option)
                ? new PerceptionOption(OptionId.From(option.Id), option.Label, option.Description, option.Risk)
                : throw new InvalidOperationException($"[PERCEPTION-CATALOG] 规则 {rule.Id} 引用了未登记选项 {id}"))
            .ToArray();
        return new PerceptionRecommendation {
            RecommendationId = recommendationId,
            RuleId = rule.Id,
            RuleVersion = rule.Version,
            Title = rule.Title,
            Body = string.IsNullOrWhiteSpace(body) ? rule.Description : body,
            Options = options,
            DefaultOptionId = OptionId.From(rule.DefaultOption),
            AllowIgnore = rule.AllowIgnore,
            RequireDecision = rule.RequireDecision,
            ExperimentId = experimentId,
            ExperimentVariant = experimentVariant,
        };
    }

    private static PerceptionCatalog Load() {
        var assembly = typeof(PerceptionCatalog).Assembly;
        var providers = ParseProviders(ReadResource(assembly, ProviderResource));
        var options = ParseOptions(ReadResource(assembly, OptionResource));
        var rules = ParseRules(ReadResource(assembly, RuleResource));
        var experiments = ParseExperiments(ReadResource(assembly, ExperimentResource));

        var optionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in options) {
            if (!optionIds.Add(option.Id))
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] options.yaml 选项重复: {option.Id}");
        }
        var ruleIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules) {
            if (!ruleIds.Add(rule.Id))
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] rules.yaml 规则重复: {rule.Id}");
            foreach (var optionId in rule.Options) {
                if (!optionIds.Contains(optionId))
                    throw new InvalidOperationException($"[PERCEPTION-CATALOG] 规则 {rule.Id} 引用了未登记选项: {optionId}");
            }
            if (rule.Options.Count > 0 && !rule.Options.Contains(rule.DefaultOption, StringComparer.Ordinal))
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] 规则 {rule.Id} 的 defaultOption 不在 options 内: {rule.DefaultOption}");
            if (rule.Options.Count == 0 && !string.IsNullOrEmpty(rule.DefaultOption))
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] 规则 {rule.Id} 无选项但声明了 defaultOption: {rule.DefaultOption}");
        }
        var providerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var provider in providers) {
            if (!providerIds.Add(provider.Id))
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] providers.yaml provider 重复: {provider.Id}");
        }
        ValidateExperiments(experiments, rules);
        return new PerceptionCatalog(providers, options, rules, experiments);
    }

    private static void ValidateExperiments(
        IReadOnlyList<PerceptionExperimentDescriptor> experiments, IReadOnlyList<PerceptionRuleDescriptor> rules) {
        var experimentIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var experiment in experiments) {
            if (!experimentIds.Add(experiment.Id))
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] experiments.yaml 实验重复: {experiment.Id}");
            var rule = rules.FirstOrDefault(item => string.Equals(item.Id, experiment.RuleId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"[PERCEPTION-CATALOG] 实验 {experiment.Id} 引用未登记规则: {experiment.RuleId}");
            if (experiment.Variants.Count < 2)
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] 实验 {experiment.Id} 至少需要 2 个变体");
            var variantIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variant in experiment.Variants) {
                if (!variantIds.Add(variant.Id))
                    throw new InvalidOperationException($"[PERCEPTION-CATALOG] 实验 {experiment.Id} 变体重复: {variant.Id}");
                if (variant.Weight <= 0)
                    throw new InvalidOperationException($"[PERCEPTION-CATALOG] 实验 {experiment.Id} 变体 {variant.Id} 权重必须大于 0");
                if (variant.OptionOrder.Count == 0) continue;
                var sameSet = variant.OptionOrder.Count == rule.Options.Count
                    && variant.OptionOrder.All(option => rule.Options.Contains(option))
                    && rule.Options.All(option => variant.OptionOrder.Contains(option));
                if (!sameSet)
                    throw new InvalidOperationException(
                        $"[PERCEPTION-CATALOG] 实验 {experiment.Id} 变体 {variant.Id} 的 optionOrder 必须是规则 {rule.Id} 选项的完整排列");
            }
        }
    }

    private static string ReadResource(Assembly assembly, string resourceName) {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"[PERCEPTION-CATALOG] 缺少内嵌资源: {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static IReadOnlyList<PerceptionProviderDescriptor> ParseProviders(string yaml) {
        var root = LoadRoot(yaml, "providers.yaml");
        return ReadSequence(root, "providers", "providers.yaml")
            .Select(node => {
                var map = AsMap(node, "providers.yaml provider");
                var id = RequiredScalar(map, "id", "providers.yaml");
                var description = OptionalScalar(map, "description") ?? string.Empty;
                var featureFlag = OptionalScalar(map, "featureFlag") ?? string.Empty;
                return new PerceptionProviderDescriptor(
                    id,
                    RequiredInt(map, "order", "providers.yaml"),
                    OptionalBool(map, "enabled") ?? true,
                    featureFlag,
                    description);
            })
            .ToArray();
    }

    private static IReadOnlyList<PerceptionOptionDescriptor> ParseOptions(string yaml) {
        var root = LoadRoot(yaml, "options.yaml");
        return ReadSequence(root, "options", "options.yaml")
            .Select(node => {
                var map = AsMap(node, "options.yaml option");
                var id = RequiredScalar(map, "id", "options.yaml");
                var riskText = OptionalScalar(map, "risk") ?? nameof(PerceptionOptionRisk.ReadOnly);
                if (!Enum.TryParse<PerceptionOptionRisk>(riskText, ignoreCase: true, out var risk))
                    throw new InvalidOperationException($"[PERCEPTION-CATALOG] options.yaml 选项 {id} 的 risk 非法: {riskText}");
                return new PerceptionOptionDescriptor(
                    id,
                    RequiredScalar(map, "label", "options.yaml"),
                    OptionalScalar(map, "description") ?? string.Empty,
                    risk);
            })
            .ToArray();
    }

    private static IReadOnlyList<PerceptionRuleDescriptor> ParseRules(string yaml) {
        var root = LoadRoot(yaml, "rules.yaml");
        return ReadSequence(root, "rules", "rules.yaml")
            .Select(node => {
                var map = AsMap(node, "rules.yaml rule");
                var id = RequiredScalar(map, "id", "rules.yaml");
                var options = ReadScalarSequence(map, "options", $"rules.yaml rule {id}");
                return new PerceptionRuleDescriptor(
                    id,
                    OptionalScalar(map, "version") ?? "1",
                    OptionalScalar(map, "title") ?? id,
                    OptionalScalar(map, "description") ?? string.Empty,
                    OptionalBool(map, "requireDecision") ?? false,
                    OptionalBool(map, "allowIgnore") ?? true,
                    OptionalScalar(map, "defaultOption") ?? options.FirstOrDefault() ?? string.Empty,
                    options);
            })
            .ToArray();
    }

    private static IReadOnlyList<PerceptionExperimentDescriptor> ParseExperiments(string yaml) {
        var root = LoadRoot(yaml, "experiments.yaml");
        return ReadSequence(root, "experiments", "experiments.yaml")
            .Select(node => {
                var map = AsMap(node, "experiments.yaml experiment");
                var id = RequiredScalar(map, "id", "experiments.yaml");
                return new PerceptionExperimentDescriptor(
                    id,
                    OptionalScalar(map, "version") ?? "1",
                    OptionalBool(map, "enabled") ?? true,
                    RequiredScalar(map, "ruleId", "experiments.yaml"),
                    OptionalScalar(map, "description") ?? string.Empty,
                    ParseVariants(map, $"experiments.yaml experiment {id}"));
            })
            .ToArray();
    }

    private static IReadOnlyList<PerceptionExperimentVariant> ParseVariants(YamlMappingNode map, string source) {
        var variants = ReadSequence(map, "variants", source);
        return variants
            .Select(node => {
                var variantMap = AsMap(node, $"{source} variant");
                var id = RequiredScalar(variantMap, "id", source);
                var order = variantMap.Children.ContainsKey(new YamlScalarNode("optionOrder"))
                    ? ReadScalarSequence(variantMap, "optionOrder", $"{source} variant {id}")
                    : [];
                return new PerceptionExperimentVariant(id, RequiredInt(variantMap, "weight", source), order);
            })
            .ToArray();
    }

    private static YamlMappingNode LoadRoot(string yaml, string source) {
        using var reader = new StringReader(yaml);
        var stream = new YamlStream();
        stream.Load(reader);
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} 根必须是映射");
        var version = OptionalScalar(root, "version");
        if (version != "1")
            throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} version 只支持 '1'，实际为 '{version}'");
        return root;
    }

    private static YamlSequenceNode ReadSequence(YamlMappingNode root, string key, string source) {
        if (!root.Children.TryGetValue(new YamlScalarNode(key), out var node) || node is not YamlSequenceNode sequence)
            throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} 缺少必填序列 '{key}'");
        return sequence;
    }

    private static IReadOnlyList<string> ReadScalarSequence(YamlMappingNode map, string key, string source) {
        if (!map.Children.TryGetValue(new YamlScalarNode(key), out var node) || node is not YamlSequenceNode sequence)
            throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} 缺少必填序列 '{key}'");
        return sequence.Children
            .Select(child => {
                if (child is YamlScalarNode { Value: { } value } && !string.IsNullOrWhiteSpace(value))
                    return value.Trim();
                throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} 的 '{key}' 只能包含非空标量");
            })
            .ToArray();
    }

    private static YamlMappingNode AsMap(YamlNode node, string source) =>
        node as YamlMappingNode ?? throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} 必须是映射");

    private static string RequiredScalar(YamlMappingNode map, string key, string source) {
        var value = OptionalScalar(map, key);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} 缺少必填字段 '{key}'");
        return value;
    }

    private static string? OptionalScalar(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var node) && node is YamlScalarNode scalar
            ? scalar.Value?.Trim()
            : null;

    private static int RequiredInt(YamlMappingNode map, string key, string source) {
        var text = RequiredScalar(map, key, source);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new InvalidOperationException($"[PERCEPTION-CATALOG] {source} 字段 '{key}' 必须是整数，实际为 '{text}'");
    }

    private static bool? OptionalBool(YamlMappingNode map, string key) {
        var text = OptionalScalar(map, key);
        if (string.IsNullOrEmpty(text)) return null;
        return bool.TryParse(text, out var value)
            ? value
            : throw new InvalidOperationException($"[PERCEPTION-CATALOG] 字段 '{key}' 必须是布尔值，实际为 '{text}'");
    }
}