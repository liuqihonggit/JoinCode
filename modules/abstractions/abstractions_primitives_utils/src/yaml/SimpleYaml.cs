namespace JoinCode.Abstractions.Utils;

/// <summary>
/// YAML 读取助手 — 基于 YamlDotNet 表示模型（<c>YamlStream</c>），不做 DTO 反射绑定，AOT 安全。
/// <para>
/// 只做三件事：解析根映射、按 key 取标量/序列、错误统一带上 <c>来源:行:列</c>。
/// 之所以统一错误格式，是因为提示词/状态机 yml 解析失败若只报「解析失败」，
/// 在几十个 yml 里定位到具体哪一行代价很高。
/// </para>
/// </summary>
public static class SimpleYaml {
    /// <summary>解析 YAML 文本并要求根节点是映射。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>根映射节点。</returns>
    public static YamlMappingNode ParseRoot(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml ?? string.Empty));
        } catch (YamlException ex) {
            throw FailAt(source, ex.Start, $"YAML 语法错误: {ex.Message}");
        }

        if (stream.Documents.Count == 0) {
            throw FailAt(source, null, "YAML 为空（至少需要一行根映射）");
        }

        if (stream.Documents[0].RootNode is not YamlMappingNode root) {
            throw Fail(source, stream.Documents[0].RootNode,
                $"根节点必须是映射，实际是 {stream.Documents[0].RootNode.GetType().Name}");
        }

        return root;
    }

    /// <summary>按 key 查找子节点的标量值；不存在返回 <see langword="null"/>。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">键名。</param>
    /// <returns>标量值，不存在时返回 <see langword="null"/>。</returns>
    public static string? TryGetScalar(YamlMappingNode map, string key) {
        ArgumentNullException.ThrowIfNull(map);
        return TryGetChild(map, key) is { } node ? ScalarValue(node) : null;
    }

    /// <summary>按 key 取必填标量；缺失或为空直接抛错。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">键名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>非空标量值。</returns>
    public static string RequireScalar(YamlMappingNode map, string key, string source) {
        var value = TryGetScalar(map, key);
        if (string.IsNullOrWhiteSpace(value)) {
            throw Fail(source, map, $"缺少必填字段 '{key}'");
        }
        return value;
    }

    /// <summary>按 key 取可选整数；缺失返回 <see langword="null"/>，非法值抛错。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">键名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>整数值或 <see langword="null"/>。</returns>
    public static int? TryGetInt(YamlMappingNode map, string key, string source) {
        var raw = TryGetScalar(map, key);
        if (raw is null) return null;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) {
            throw Fail(source, TryGetChild(map, key), $"字段 '{key}' 必须是整数，实际为 '{raw}'");
        }
        return value;
    }

    /// <summary>按 key 取标量序列（<c>- item</c>）；缺失返回空列表，非序列抛错。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">键名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>标量值列表（保持声明顺序）。</returns>
    public static IReadOnlyList<string> GetScalarList(YamlMappingNode map, string key, string source) {
        ArgumentNullException.ThrowIfNull(map);
        if (TryGetChild(map, key) is not { } node) {
            return Array.Empty<string>();
        }

        if (node is not YamlSequenceNode sequence) {
            throw Fail(source, node, $"字段 '{key}' 必须是序列，实际是 {node.GetType().Name}");
        }

        var result = new List<string>(sequence.Children.Count);
        foreach (var child in sequence.Children) {
            if (child is not YamlScalarNode) {
                throw Fail(source, child, $"字段 '{key}' 的元素必须是标量");
            }
            var value = ScalarValue(child);
            if (!string.IsNullOrWhiteSpace(value)) {
                result.Add(value);
            }
        }
        return result;
    }

    /// <summary>按 key 取子映射；缺失返回 <see langword="null"/>，非映射抛错。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">键名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>子映射，缺失时返回 <see langword="null"/>。</returns>
    public static YamlMappingNode? TryGetMapping(YamlMappingNode map, string key, string source) {
        ArgumentNullException.ThrowIfNull(map);
        if (TryGetChild(map, key) is not { } node) {
            return null;
        }

        if (node is not YamlMappingNode mapping) {
            throw Fail(source, node, $"字段 '{key}' 必须是映射，实际是 {node.GetType().Name}");
        }

        return mapping;
    }

    /// <summary>按 key 取子序列；缺失返回 <see langword="null"/>，非序列抛错。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">键名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>子序列，缺失时返回 <see langword="null"/>。</returns>
    public static YamlSequenceNode? TryGetSequence(YamlMappingNode map, string key, string source) {
        ArgumentNullException.ThrowIfNull(map);
        if (TryGetChild(map, key) is not { } node) {
            return null;
        }

        if (node is not YamlSequenceNode sequence) {
            throw Fail(source, node, $"字段 '{key}' 必须是序列，实际是 {node.GetType().Name}");
        }

        return sequence;
    }

    /// <summary>枚举映射的标量键值对（保持声明顺序）。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">字段名，仅用于错误信息。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>键值对列表。</returns>
    public static IReadOnlyList<KeyValuePair<string, string>> GetScalarEntries(
        YamlMappingNode map, string key, string source) {
        ArgumentNullException.ThrowIfNull(map);
        var result = new List<KeyValuePair<string, string>>(map.Children.Count);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw Fail(source, pair.Key, $"字段 '{key}' 的键必须是非空标量");
            }

            if (pair.Value is not YamlScalarNode) {
                throw Fail(source, pair.Value, $"字段 '{key}.{keyScalar.Value}' 必须是标量");
            }

            result.Add(new KeyValuePair<string, string>(keyScalar.Value, ScalarValue(pair.Value) ?? string.Empty));
        }
        return result;
    }

    /// <summary>构造统一的解析错误（带 <c>来源:行:列</c>）。</summary>
    /// <param name="source">来源标识。</param>
    /// <param name="node">出错节点，可为 <see langword="null"/>。</param>
    /// <param name="message">错误描述。</param>
    /// <returns>异常实例，由调用方 <c>throw</c>。</returns>
    public static InvalidOperationException Fail(string source, YamlNode? node, string message) =>
        FailAt(source, node?.Start, message);

    /// <summary>构造统一的解析错误（带 <c>来源:行:列</c>）。</summary>
    /// <param name="source">来源标识。</param>
    /// <param name="mark">出错位置，可为 <see langword="null"/>。</param>
    /// <param name="message">错误描述。</param>
    /// <returns>异常实例，由调用方 <c>throw</c>。</returns>
    public static InvalidOperationException FailAt(string source, Mark? mark, string message) {
        var location = mark is { } m && m.Line > 0 ? $":{m.Line}:{m.Column}" : string.Empty;
        return new InvalidOperationException($"[YAML-PARSE] {source}{location} {message}");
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

    private static string? ScalarValue(YamlNode node) =>
        node is YamlScalarNode scalar ? scalar.Value : null;
}
