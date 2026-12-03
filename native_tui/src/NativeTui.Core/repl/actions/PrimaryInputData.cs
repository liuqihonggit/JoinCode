namespace NativeTui.Core.Repl;

/// <summary>
/// 工具主参数映射数据 — 从内嵌 <c>native_tui/resources/primary_input.yml</c> 读取。
/// <para>
/// NativeTui.Core 不引用任何域项目，故此处用 YamlDotNet 表示模型直接解析（AOT 安全），
/// 保持渲染框架的项目级零依赖；解析失败即抛错（fail-closed），不静默降级。
/// </para>
/// </summary>
internal sealed class PrimaryInputData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "NativeTui.Core.primary_input.yml";

    private static readonly Lazy<PrimaryInputData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PrimaryInputData(FrozenDictionary<string, ToolPrimaryInput> primaryInputs) {
        PrimaryInputs = primaryInputs;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PrimaryInputData Default => SharedLazy.Value;

    /// <summary>归一工具名 → 主参数描述。</summary>
    internal FrozenDictionary<string, ToolPrimaryInput> PrimaryInputs { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PrimaryInputData Parse(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml ?? string.Empty));
        } catch (YamlException ex) {
            throw Fail(source, ex.Start, $"YAML 语法错误: {ex.Message}");
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) {
            throw Fail(source, (Mark?)null, "根节点必须是非空映射");
        }

        var section = TryGetChild(root, "primary_inputs") as YamlMappingNode
            ?? throw Fail(source, root, "缺少必填字段 'primary_inputs'");
        if (section.Children.Count == 0) {
            throw Fail(source, section, "'primary_inputs' 不能为空");
        }

        var map = new Dictionary<string, ToolPrimaryInput>(StringComparer.Ordinal);
        foreach (var pair in section.Children) {
            var rawName = (pair.Key as YamlScalarNode)?.Value;
            if (string.IsNullOrWhiteSpace(rawName)) {
                throw Fail(source, pair.Key, "'primary_inputs' 的工具名必须是非空标量");
            }

            if (pair.Value is not YamlMappingNode entry) {
                throw Fail(source, pair.Value, $"primary_inputs.{rawName} 必须是映射");
            }

            var label = RequireScalar(entry, "label", source, rawName);
            var stringFields = ReadStringList(entry, "string_fields", source, rawName);
            var arrayField = (TryGetChild(entry, "array_field") as YamlScalarNode)?.Value;
            if (entry.Children.Count != 0 && stringFields.Count == 0 && string.IsNullOrWhiteSpace(arrayField)) {
                throw Fail(source, entry, $"primary_inputs.{rawName} 至少需要 string_fields 或 array_field");
            }

            var normalized = Normalize(rawName);
            if (!map.TryAdd(normalized, new ToolPrimaryInput(label, stringFields, arrayField))) {
                throw Fail(source, pair.Key, $"primary_inputs 的工具 '{rawName}' 归一后重复");
            }
        }
        return new PrimaryInputData(map.ToFrozenDictionary(StringComparer.Ordinal));
    }

    private static IReadOnlyList<string> ReadStringList(
        YamlMappingNode entry, string key, string source, string tool) {
        if (TryGetChild(entry, key) is not { } node) {
            return Array.Empty<string>();
        }
        if (node is not YamlSequenceNode sequence) {
            throw Fail(source, node, $"primary_inputs.{tool}.{key} 必须是序列");
        }

        var list = new List<string>(sequence.Children.Count);
        foreach (var child in sequence.Children) {
            var value = (child as YamlScalarNode)?.Value;
            if (string.IsNullOrWhiteSpace(value)) {
                throw Fail(source, child, $"primary_inputs.{tool}.{key} 的元素必须是非空标量");
            }
            list.Add(value);
        }
        return list;
    }

    private static string RequireScalar(YamlMappingNode entry, string key, string source, string tool) {
        var value = (TryGetChild(entry, key) as YamlScalarNode)?.Value;
        if (string.IsNullOrWhiteSpace(value)) {
            throw Fail(source, entry, $"primary_inputs.{tool} 缺少必填字段 '{key}'");
        }
        return value;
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

    /// <summary>工具名归一 — 小写 + 去下划线/连字符（与消费方查表口径一致）。</summary>
    private static string Normalize(string toolName) =>
        toolName.Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();

    private static InvalidOperationException Fail(string source, YamlNode? node, string message) =>
        Fail(source, node?.Start, message);

    private static InvalidOperationException Fail(string source, Mark? mark, string message) {
        var location = mark is { } m && m.Line > 0 ? $":{m.Line}:{m.Column}" : string.Empty;
        return new InvalidOperationException($"[YAML-PARSE] {source}{location} {message}");
    }

    private static PrimaryInputData Load() {
        var assembly = typeof(PrimaryInputData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 NativeTui.Core.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}

/// <summary>工具主参数描述（映射值形态）。</summary>
/// <param name="Label">主参数标签（path/command/pattern/url/query/prompt）。</param>
/// <param name="StringFields">字符串字段名集合（依序查找首个命中）。</param>
/// <param name="ArrayField">数组字段名（null = 无数组特例）。</param>
internal sealed record ToolPrimaryInput(string Label, IReadOnlyList<string> StringFields, string? ArrayField = null);
