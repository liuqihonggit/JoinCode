namespace NativeTui.Core;

/// <summary>
/// TUI 可调参数目录 — 内嵌 <c>native_tui/resources/tui_params.yml</c>。
/// <para>
/// 与 <see cref="Repl.PrimaryInputData"/> 同口径：NativeTui.Core 不引用任何域项目，
/// 故此处用 YamlDotNet 表示模型直接解析（AOT 安全），保持渲染框架的项目级零依赖；
/// 解析失败即抛错（fail-closed），不静默降级。
/// </para>
/// <para>
/// 运行时覆盖：环境变量 <c>JCC_TUI_PARAM_&lt;KEY 大写下划线&gt;</c>
/// （例如 <c>JCC_TUI_PARAM_SPINNER_GLYPHFRAMEMS=100</c>）。
/// </para>
/// </summary>
public static class TuiParams {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "NativeTui.Core.tui_params.yml";

    /// <summary>环境变量覆盖前缀。</summary>
    public const string EnvPrefix = "JCC_TUI_PARAM_";

    private static readonly Lazy<FrozenDictionary<string, TuiParamDefinition>> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认目录（解析后的参数定义表）。</summary>
    internal static FrozenDictionary<string, TuiParamDefinition> Default => SharedLazy.Value;

    /// <summary>读取 int 参数（未登记 / 类型不符 / 值非法即抛错）。</summary>
    /// <param name="key">YAML 中的参数 key。</param>
    /// <returns>参数值。</returns>
    public static int GetInt(string key) {
        var raw = Raw(key, "int");
        if (!int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value)) {
            throw InvalidValue(key, raw, "int");
        }
        return value;
    }

    /// <summary>读取 long 参数（未登记 / 类型不符 / 值非法即抛错）。</summary>
    /// <param name="key">YAML 中的参数 key。</param>
    /// <returns>参数值。</returns>
    public static long GetLong(string key) {
        var raw = Raw(key, "long");
        if (!long.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value)) {
            throw InvalidValue(key, raw, "long");
        }
        return value;
    }

    /// <summary>读取 double 参数（未登记 / 类型不符 / 值非法即抛错）。</summary>
    /// <param name="key">YAML 中的参数 key。</param>
    /// <returns>参数值。</returns>
    public static double GetDouble(string key) {
        var raw = Raw(key, "double");
        if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)) {
            throw InvalidValue(key, raw, "double");
        }
        return value;
    }

    /// <summary>环境变量名（key 大写下划线，前缀 <see cref="EnvPrefix"/>）。</summary>
    /// <param name="key">参数 key。</param>
    /// <returns>环境变量名。</returns>
    public static string EnvNameOf(string key) => EnvPrefix + key.ToUpperInvariant().Replace('.', '_');

    private static string Raw(string key, string expectedType) {
        if (string.IsNullOrWhiteSpace(key) || !Default.TryGetValue(key, out var definition)) {
            throw new InvalidOperationException(
                $"[TUI-PARAM-UNKNOWN] 未登记参数 '{key}'；请在 native_tui/resources/tui_params.yml 中声明");
        }
        if (!string.Equals(definition.Type, expectedType, StringComparison.Ordinal)) {
            throw new InvalidOperationException(
                $"[TUI-PARAM-TYPE] 参数 '{key}' 声明类型为 {definition.Type}，读取方要求 {expectedType}");
        }
        var overridden = Environment.GetEnvironmentVariable(EnvNameOf(key));
        return string.IsNullOrWhiteSpace(overridden) ? definition.DefaultValue : overridden.Trim();
    }

    private static InvalidOperationException InvalidValue(string key, string raw, string expectedType) =>
        new($"[TUI-PARAM-INVALID] 参数 '{key}' 的值 '{raw}' 不是合法 {expectedType}");

    private static FrozenDictionary<string, TuiParamDefinition> Load() {
        var assembly = typeof(TuiParams).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 NativeTui.Core.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>参数定义表。</returns>
    internal static FrozenDictionary<string, TuiParamDefinition> Parse(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml ?? string.Empty));
        } catch (YamlException ex) {
            throw new InvalidOperationException($"[YAML-PARSE] {source} YAML 语法错误: {ex.Message}");
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) {
            throw new InvalidOperationException($"[YAML-PARSE] {source} 根节点必须是非空映射");
        }

        if (TryGetChild(root, "params") is not YamlSequenceNode section || section.Children.Count == 0) {
            throw new InvalidOperationException($"[YAML-PARSE] {source} 缺少非空序列 'params'");
        }

        var map = new Dictionary<string, TuiParamDefinition>(StringComparer.Ordinal);
        foreach (var item in section.Children) {
            if (item is not YamlMappingNode entry) {
                throw new InvalidOperationException($"[YAML-PARSE] {source} params 的每一项必须是映射");
            }
            var key = RequireScalar(entry, "key", source);
            var type = RequireScalar(entry, "type", source);
            var defaultValue = RequireScalar(entry, "default", source);
            var description = (TryGetChild(entry, "description") as YamlScalarNode)?.Value ?? string.Empty;
            if (type is not ("int" or "long" or "double")) {
                throw new InvalidOperationException($"[YAML-PARSE] {source} 参数 '{key}' 的 type 非法: {type}（仅支持 int/long/double）");
            }
            if (!IsValidLiteral(type, defaultValue)) {
                throw new InvalidOperationException($"[YAML-PARSE] {source} 参数 '{key}' 的 default '{defaultValue}' 不是合法 {type}");
            }
            if (!map.TryAdd(key, new TuiParamDefinition(key, type, defaultValue, description))) {
                throw new InvalidOperationException($"[YAML-PARSE] {source} 参数 '{key}' 重复");
            }
        }
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static bool IsValidLiteral(string type, string raw) => type switch {
        "int" => int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _),
        "long" => long.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _),
        _ => double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _),
    };

    private static string RequireScalar(YamlMappingNode entry, string field, string source) {
        var value = (TryGetChild(entry, field) as YamlScalarNode)?.Value;
        if (string.IsNullOrWhiteSpace(value)) {
            throw new InvalidOperationException($"[YAML-PARSE] {source} params 条目缺少必填字段 '{field}'");
        }
        return value.Trim();
    }

    private static YamlNode? TryGetChild(YamlMappingNode map, string key) {
        foreach (var pair in map.Children) {
            if (pair.Key is YamlScalarNode scalar &&
                string.Equals(scalar.Value, key, StringComparison.Ordinal)) {
                return pair.Value;
            }
        }
        return null;
    }
}

/// <summary>TUI 可调参数定义（YAML 条目形态）。</summary>
/// <param name="Key">参数 key。</param>
/// <param name="Type">类型：int/long/double。</param>
/// <param name="DefaultValue">默认值（字符串，读取时按类型解析）。</param>
/// <param name="Description">说明。</param>
internal sealed record TuiParamDefinition(string Key, string Type, string DefaultValue, string Description);
