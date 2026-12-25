namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 开关/阈值定义 — ADR 0213。
/// <para>默认值、环境变量名、分组与说明的唯一来源是 <c>resources/config/feature_flags/</c> 分域目录（原单文件按 group 拆分）。</para>
/// </summary>
/// <param name="Key">C# 侧键名（与 <c>JccFeatureFlag</c> 成员名一致，枚举定义在 Configuration 程序集）。</param>
/// <param name="Env">环境变量名（部署覆盖）。</param>
/// <param name="Type">类型：bool/int/long/double/float/decimal。</param>
/// <param name="DefaultValue">默认值（字符串，运行时按类型解析）。</param>
/// <param name="FailSafe">无法解析时是否按默认值处理（true=不因拼错关闭防护）。</param>
/// <param name="Group">分组：safety/behavior/debug。</param>
/// <param name="Description">说明。</param>
/// <param name="Parent">可选总开关 key：子开关仅在父级开启时生效（多级开关，JCC-A 第十三条）。</param>
public sealed record FeatureFlagDefinition(
    string Key,
    string Env,
    string Type,
    string DefaultValue,
    bool FailSafe,
    string Group,
    string Description,
    string? Parent = null);

/// <summary>
/// 安全开关与阈值目录 — 从内嵌的 <c>resources/config/feature_flags/*.yaml</c> 分域文件合并读取。
/// <para>解析失败即抛错（fail-closed）；未知字段直接判非法；跨文件 key 重复即抛错。</para>
/// </summary>
public static class FeatureFlagCatalog {
    /// <summary>内嵌资源名前缀（LogicalName 为 前缀 + 文件名，如 flags.yaml / params-llm.yaml）。</summary>
    public const string ResourceNamePrefix = "JoinCode.Configuration.feature_flags.";

    private static readonly Lazy<FeatureFlagCatalogData> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认目录。</summary>
    public static FeatureFlagCatalogData Default => SharedLazy.Value;

    /// <summary>解析 YAML 文本（便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>解析结果。</returns>
    public static FeatureFlagCatalogData Parse(string yaml, string source) {
        var root = ParseRoot(yaml, source);
        var schemaVersion = ReadScalar(root, "schema_version") ?? "1";
        if (schemaVersion != "1") {
            throw Fail(source, root, $"schema_version 只支持 '1'，实际为 '{schemaVersion}'");
        }

        var flags = ParseSection(root, "flags", source).ToFrozenDictionary(StringComparer.Ordinal);
        var thresholds = ParseSection(root, "thresholds", source).ToFrozenDictionary(StringComparer.Ordinal);
        // parameters 段（ADR 0213 扩展）：可选，缺失时为空，兼容旧 YAML。
        var parameters = root.Children.TryGetValue(new YamlScalarNode("parameters"), out var paramNode)
            && paramNode is YamlSequenceNode paramSeq && paramSeq.Children.Count > 0
                ? ParseSection(root, "parameters", source).ToFrozenDictionary(StringComparer.Ordinal)
                : FrozenDictionary<string, FeatureFlagDefinition>.Empty;
        return new FeatureFlagCatalogData(flags, thresholds, parameters);
    }

    private static Dictionary<string, FeatureFlagDefinition> ParseSection(
        YamlMappingNode root, string sectionName, string source) {
        if (!root.Children.TryGetValue(new YamlScalarNode(sectionName), out var node)
            || node is not YamlSequenceNode sequence || sequence.Children.Count == 0) {
            throw Fail(source, root, $"缺少必填序列 '{sectionName}'（不允许为空）");
        }

        var result = new Dictionary<string, FeatureFlagDefinition>(StringComparer.Ordinal);
        foreach (var child in sequence.Children) {
            if (child is not YamlMappingNode map) {
                throw Fail(source, child, $"'{sectionName}' 的元素必须是映射");
            }
            ValidateKeys(map, source);
            var definition = new FeatureFlagDefinition(
                RequireScalar(map, "key", source),
                RequireScalar(map, "env", source),
                RequireScalar(map, "type", source),
                RequireScalar(map, "default", source),
                ReadBool(map, "fail_safe", source),
                RequireScalar(map, "group", source),
                RequireScalar(map, "description", source),
                ReadScalar(map, "parent"));
            if (!AllowedTypes.Contains(definition.Type)) {
                throw Fail(source, map, $"'{definition.Key}' 的 type '{definition.Type}' 不是合法值");
            }
            if (!result.TryAdd(definition.Key, definition)) {
                throw Fail(source, map, $"'{sectionName}' 中 key '{definition.Key}' 重复");
            }
        }
        return result;
    }

    private static FeatureFlagCatalogData Load() {
        var assembly = typeof(FeatureFlagCatalog).Assembly;
        var names = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames()) {
            if (name.StartsWith(ResourceNamePrefix, StringComparison.Ordinal)
                && name.EndsWith(".yaml", StringComparison.Ordinal)) {
                names.Add(name);
            }
        }
        names.Sort(StringComparer.Ordinal);
        if (names.Count == 0) {
            throw new InvalidOperationException(
                $"[FEATURE-FLAG-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceNamePrefix}*.yaml'；检查 Abstractions.Primitives.Shared.csproj 的 EmbeddedResource 声明");
        }

        var flags = new Dictionary<string, FeatureFlagDefinition>(StringComparer.Ordinal);
        var thresholds = new Dictionary<string, FeatureFlagDefinition>(StringComparer.Ordinal);
        var parameters = new Dictionary<string, FeatureFlagDefinition>(StringComparer.Ordinal);
        foreach (var resourceName in names) {
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException(
                    $"[FEATURE-FLAG-RESOURCE-MISSING] 未找到内嵌资源 '{resourceName}'；检查 Abstractions.Primitives.Shared.csproj 的 EmbeddedResource 声明");
            using var reader = new StreamReader(stream);
            var (fragmentFlags, fragmentThresholds, fragmentParameters) =
                ParseFragment(reader.ReadToEnd(), "embedded:" + resourceName);
            MergeSection(flags, fragmentFlags, "flags", resourceName);
            MergeSection(thresholds, fragmentThresholds, "thresholds", resourceName);
            MergeSection(parameters, fragmentParameters, "parameters", resourceName);
        }
        if (flags.Count == 0 || thresholds.Count == 0) {
            throw new InvalidOperationException(
                "[FEATURE-FLAG-CONFIG] 分域目录合并后 flags/thresholds 不得为空");
        }
        return new FeatureFlagCatalogData(
            flags.ToFrozenDictionary(StringComparer.Ordinal),
            thresholds.ToFrozenDictionary(StringComparer.Ordinal),
            parameters.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>解析单个分域文件：至少含一个段，缺失的段视为空。</summary>
    private static (Dictionary<string, FeatureFlagDefinition> Flags,
        Dictionary<string, FeatureFlagDefinition> Thresholds,
        Dictionary<string, FeatureFlagDefinition> Parameters) ParseFragment(string yaml, string source) {
        var root = ParseRoot(yaml, source);
        var schemaVersion = ReadScalar(root, "schema_version") ?? "1";
        if (schemaVersion != "1") {
            throw Fail(source, root, $"schema_version 只支持 '1'，实际为 '{schemaVersion}'");
        }
        var flags = ParseOptionalSection(root, "flags", source);
        var thresholds = ParseOptionalSection(root, "thresholds", source);
        var parameters = ParseOptionalSection(root, "parameters", source);
        if (flags.Count == 0 && thresholds.Count == 0 && parameters.Count == 0) {
            throw Fail(source, root, "分域文件至少要包含 flags/thresholds/parameters 之一且非空");
        }
        return (flags, thresholds, parameters);
    }

    private static Dictionary<string, FeatureFlagDefinition> ParseOptionalSection(
        YamlMappingNode root, string sectionName, string source) {
        if (!root.Children.TryGetValue(new YamlScalarNode(sectionName), out var node)) {
            return new Dictionary<string, FeatureFlagDefinition>(StringComparer.Ordinal);
        }
        if (node is not YamlSequenceNode sequence || sequence.Children.Count == 0) {
            throw Fail(source, node, $"'{sectionName}' 必须是非空序列");
        }
        return ParseSection(root, sectionName, source);
    }

    private static void MergeSection(
        Dictionary<string, FeatureFlagDefinition> target,
        Dictionary<string, FeatureFlagDefinition> fragment,
        string sectionName,
        string resourceName) {
        foreach (var pair in fragment) {
            if (!target.TryAdd(pair.Key, pair.Value)) {
                throw new InvalidOperationException(
                    $"[FEATURE-FLAG-CONFIG] {resourceName}: '{sectionName}' 中 key '{pair.Key}' 与其他分域文件重复");
            }
        }
    }

    /// <summary>按强类型开关标记读取布尔开关（低层唯一入口，禁止写开关名字面量；DSG076）。</summary>
    /// <param name="flag">开关标识。</param>
    /// <returns>布尔值。</returns>
    public static bool GetBool(JccFeatureFlag flag) {
        var key = flag.ToString();
        if (!Default.Flags.ContainsKey(key)) {
            throw new ArgumentOutOfRangeException(nameof(flag), flag,
                $"未在 resources/config/feature_flags/ 分域目录登记的功能开关 '{key}'");
        }
        return GetBool(key);
    }

    /// <summary>读取布尔开关：环境变量优先，未设置/非法回退 YAML 默认值；子开关受父级总开关约束。</summary>
    /// <param name="key">开关键名。</param>
    /// <returns>布尔值。</returns>
    public static bool GetBool(string key) {
        return GetBoolCore(key, new HashSet<string>(StringComparer.Ordinal));
    }

    /// <summary>读取已登记布尔开关自身值（不递归父级开关）— 供在途蜜蜂安全守卫在总开关关闭后仍保持 fail-safe。</summary>
    /// <param name="flag">枚举开关。</param>
    /// <returns>自身环境变量或 YAML 默认值。</returns>
    public static bool GetBoolOwnValue(JccFeatureFlag flag) {
        var key = flag.ToString();
        if (!Default.Flags.ContainsKey(key)) {
            throw new ArgumentOutOfRangeException(nameof(flag), flag,
                $"未在 resources/config/feature_flags/ 分域目录登记的功能开关 '{key}'");
        }
        return GetBoolOwnValue(key);
    }

    /// <summary>读取布尔开关自身值（不递归父级开关）。</summary>
    /// <param name="key">开关键名。</param>
    /// <returns>自身环境变量或 YAML 默认值。</returns>
    public static bool GetBoolOwnValue(string key) {
        var definition = RequireDefinition(Default.Flags, key, "flags");
        var raw = Environment.GetEnvironmentVariable(definition.Env);
        if (!string.IsNullOrWhiteSpace(raw)) {
            var normalized = raw.Trim().ToLowerInvariant();
            if (normalized is "1" or "true" or "yes" or "on") return true;
            if (normalized is "0" or "false" or "no" or "off") return false;
        }
        return bool.TryParse(definition.DefaultValue, out var fallback) && fallback;
    }

    private static bool GetBoolCore(string key, HashSet<string> visiting) {
        var definition = RequireDefinition(Default.Flags, key, "flags");
        if (definition.Parent is { Length: > 0 } parent) {
            if (!visiting.Add(key)) {
                throw new InvalidOperationException(
                    $"[FEATURE-FLAG-CONFIG] flags '{key}' 的 parent 链存在循环（当前父级 '{parent}'）");
            }
            if (!GetBoolCore(parent, visiting)) return false;
            visiting.Remove(key);
        }
        var raw = Environment.GetEnvironmentVariable(definition.Env);
        if (!string.IsNullOrWhiteSpace(raw)) {
            var normalized = raw.Trim().ToLowerInvariant();
            if (normalized is "1" or "true" or "yes" or "on") return true;
            if (normalized is "0" or "false" or "no" or "off") return false;
        }
        return bool.TryParse(definition.DefaultValue, out var fallback) && fallback;
    }

    /// <summary>读取整型参数：环境变量优先，未设置/非法回退 YAML 默认值。同时查 thresholds 与 parameters 段。</summary>
    /// <param name="key">参数键名。</param>
    /// <returns>整数值。</returns>
    public static int GetInt(string key) {
        var definition = RequireNumber(key, "int");
        var raw = Environment.GetEnvironmentVariable(definition.Env);
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) {
            return value;
        }
        return int.TryParse(definition.DefaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fallback)
            ? fallback
            : 0;
    }

    /// <summary>读取长整型参数：环境变量优先，未设置/非法回退 YAML 默认值。同时查 thresholds 与 parameters 段。</summary>
    /// <param name="key">参数键名。</param>
    /// <returns>长整数值。</returns>
    public static long GetLong(string key) {
        var definition = RequireNumber(key, "long");
        var raw = Environment.GetEnvironmentVariable(definition.Env);
        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) {
            return value;
        }
        return long.TryParse(definition.DefaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fallback)
            ? fallback
            : 0;
    }

    /// <summary>读取时长参数（YAML 中 type 为 long、单位毫秒）：环境变量优先，未设置/非法回退 YAML 默认值。</summary>
    /// <param name="key">参数键名（约定以 Ms 结尾，便于 /doctor 单位化显示）。</param>
    /// <returns>时长。</returns>
    public static TimeSpan GetTimeSpan(string key) => TimeSpan.FromMilliseconds(GetLong(key));

    /// <summary>在 thresholds 与 parameters 两段查找数值定义，按期望类型校验。</summary>
    /// <param name="key">参数键名。</param>
    /// <param name="expectedType">期望类型（int/long/decimal）。</param>
    /// <returns>定义。</returns>
    private static FeatureFlagDefinition RequireNumber(string key, string expectedType) {
        var data = Default;
        FeatureFlagDefinition? definition = null;
        if (data.Thresholds.TryGetValue(key, out var t)) definition = t;
        else if (data.Parameters.TryGetValue(key, out var p)) definition = p;
        if (definition is null) {
            throw new InvalidOperationException(
                $"[FEATURE-FLAG-CONFIG] thresholds/parameters 均未登记 '{key}'；请在 resources/config/feature_flags/ 对应分域文件补充定义");
        }
        if (definition.Type != expectedType) {
            throw new InvalidOperationException(
                $"[FEATURE-FLAG-CONFIG] 参数 '{key}' 的 type 是 '{definition.Type}'，期望 '{expectedType}'");
        }
        return definition;
    }

    private static FeatureFlagDefinition RequireDefinition(
        FrozenDictionary<string, FeatureFlagDefinition> source, string key, string section) {
        return source.TryGetValue(key, out var definition)
            ? definition
            : throw new InvalidOperationException(
                $"[FEATURE-FLAG-CONFIG] {section} 未登记 '{key}'；请在 resources/config/feature_flags/ 对应分域文件补充定义");
    }

    /// <summary>读取浮点参数：环境变量优先，未设置/非法回退 YAML 默认值。</summary>
    /// <param name="key">参数键名。</param>
    /// <returns>双精度值。</returns>
    public static double GetDouble(string key) {
        var definition = RequireParameter(key, "double");
        var raw = Environment.GetEnvironmentVariable(definition.Env);
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) {
            return value;
        }
        return double.TryParse(definition.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var fallback)
            ? fallback
            : 0d;
    }

    /// <summary>读取单精度参数：环境变量优先，未设置/非法回退 YAML 默认值。</summary>
    /// <param name="key">参数键名。</param>
    /// <returns>单精度值。</returns>
    public static float GetFloat(string key) => (float)GetDouble(key);

    /// <summary>读取十进制参数（金额/费率等）：环境变量优先，未设置/非法回退 YAML 默认值。</summary>
    /// <param name="key">参数键名。</param>
    /// <returns>十进制值。</returns>
    public static decimal GetDecimal(string key) {
        var definition = RequireNumber(key, "decimal");
        var raw = Environment.GetEnvironmentVariable(definition.Env);
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) {
            return value;
        }
        return decimal.TryParse(definition.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var fallback)
            ? fallback
            : 0m;
    }

    private static FeatureFlagDefinition RequireParameter(string key, string expectedType) {
        var parameters = Default.Parameters;
        if (!parameters.TryGetValue(key, out var definition)) {
            throw new InvalidOperationException(
                $"[FEATURE-FLAG-CONFIG] parameters 未登记 '{key}'；请在 resources/config/feature_flags/ 对应分域文件补充定义");
        }
        // double 与 float 在读取侧都用 double 解析，互相兼容。
        var compatible = expectedType == definition.Type
            || (expectedType is "double" or "float" && definition.Type is "double" or "float");
        if (!compatible) {
            throw new InvalidOperationException(
                $"[FEATURE-FLAG-CONFIG] 参数 '{key}' 的 type 是 '{definition.Type}'，期望 '{expectedType}'");
        }
        return definition;
    }

    private static readonly FrozenSet<string> AllowedTypes = new[] { "bool", "int", "long", "double", "float", "decimal" }
        .ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> AllowedKeys = new[] {
        "key", "env", "type", "default", "fail_safe", "group", "description", "parent",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static void ValidateKeys(YamlMappingNode map, string source) {
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode key || string.IsNullOrWhiteSpace(key.Value)) {
                throw Fail(source, pair.Key, "字段名必须是非空标量");
            }
            if (!AllowedKeys.Contains(key.Value)) {
                throw Fail(source, pair.Key, $"未知字段 '{key.Value}'（协议外字段直接判非法）");
            }
        }
    }

    private static YamlMappingNode ParseRoot(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml ?? string.Empty));
        } catch (YamlException ex) {
            throw Fail(source, null, $"YAML 语法错误: {ex.Message}");
        }
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) {
            throw Fail(source, null, "根节点必须是映射");
        }
        return root;
    }

    private static string? ReadScalar(YamlMappingNode map, string key) {
        if (!map.Children.TryGetValue(new YamlScalarNode(key), out var node) || node is not YamlScalarNode scalar) {
            return null;
        }
        return string.IsNullOrWhiteSpace(scalar.Value) ? null : scalar.Value;
    }

    private static string RequireScalar(YamlMappingNode map, string key, string source) =>
        ReadScalar(map, key) ?? throw Fail(source, map, $"缺少必填字段 '{key}'");

    private static bool ReadBool(YamlMappingNode map, string key, string source) {
        var raw = ReadScalar(map, key);
        if (raw is null) return false;
        return raw.Trim().ToLowerInvariant() switch {
            "true" or "1" or "yes" or "on" => true,
            "false" or "0" or "no" or "off" => false,
            _ => throw Fail(source, map, $"字段 '{key}' 必须是布尔值，实际为 '{raw}'"),
        };
    }

    private static InvalidOperationException Fail(string source, YamlNode? node, string message) {
        var location = node?.Start.ToString() ?? "?";
        return new InvalidOperationException($"[FEATURE-FLAG-CONFIG] {source}:{location}: {message}");
    }
}

/// <summary>开关/阈值/参数目录数据（不可变）。</summary>
public sealed class FeatureFlagCatalogData {
    /// <summary>创建数据快照。</summary>
    /// <param name="flags">布尔开关。</param>
    /// <param name="thresholds">数值阈值。</param>
    /// <param name="parameters">可调参数（ADR 0213 扩展）。</param>
    public FeatureFlagCatalogData(
        FrozenDictionary<string, FeatureFlagDefinition> flags,
        FrozenDictionary<string, FeatureFlagDefinition> thresholds,
        FrozenDictionary<string, FeatureFlagDefinition>? parameters = null) {
        Flags = flags;
        Thresholds = thresholds;
        Parameters = parameters ?? FrozenDictionary<string, FeatureFlagDefinition>.Empty;
    }

    /// <summary>布尔开关。</summary>
    public FrozenDictionary<string, FeatureFlagDefinition> Flags { get; }

    /// <summary>数值阈值。</summary>
    public FrozenDictionary<string, FeatureFlagDefinition> Thresholds { get; }

    /// <summary>可调参数（含 double/float）。</summary>
    public FrozenDictionary<string, FeatureFlagDefinition> Parameters { get; }
}