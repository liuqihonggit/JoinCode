namespace JoinCode.Abstractions.Tools;

/// <summary>
/// YAML 与 JSON 的语法树桥接 — 配置文件用户格式为 YAML，内部仍由 source-gen DTO 绑定 JSON。
/// <para>
/// 只做语法树转换，不做对象反序列化（避免反射，满足 AOT 与 ADR 0133）；
/// 任何语法错误、重复键、多文档、锚点别名都 fail-closed 并带行号。
/// </para>
/// <para>放在 Tools 契约层是因为 CLI 节点 exe 也直接读取用户配置，且该层已依赖 YamlDotNet（ADR 0157 依赖墙）。</para>
/// </summary>
public static class YamlJsonBridge {
    /// <summary>把 YAML 文本转换为等价 JSON 文本（单文档，键序保持）。</summary>
    /// <param name="yaml">YAML 全文。</param>
    /// <param name="source">来源标识（错误定位）。</param>
    /// <returns>紧凑 JSON 文本。</returns>
    public static string YamlToJson(string yaml, string source) {
        ArgumentNullException.ThrowIfNull(yaml);

        var stream = new YamlStream();
        try {
            using var reader = new StringReader(yaml);
            stream.Load(reader);
        } catch (YamlException ex) {
            throw new InvalidOperationException(
                $"[CONFIG-YAML] {source}:{ex.Start.Line} 语法错误: {ex.Message}", ex);
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            // YamlDotNet 对重复键直接抛非 YamlException（依版本为 ArgumentException 等），统一包装并保留来源
            throw new InvalidOperationException(
                $"[CONFIG-YAML] {source} 语法错误（常见原因：重复键）: {ex.Message}", ex);
        }

        // 0 个文档 = 全注释/空白文件（首次运行生成的默认模板就是这种）：等价于「无用户覆盖」，不是语法错误。
        if (stream.Documents.Count == 0) return "{}";

        if (stream.Documents.Count > 1) {
            throw new InvalidOperationException(
                $"[CONFIG-YAML] {source} 必须且只能包含一个 YAML 文档，实际 {stream.Documents.Count} 个");
        }

        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        WriteNode(writer, stream.Documents[0].RootNode, source);
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>把 JSON 文本转换为 YAML 文本（2 空格缩进，字符串按需加引号）。</summary>
    /// <param name="json">JSON 全文。</param>
    /// <returns>YAML 文本。</returns>
    public static string JsonToYaml(string json) {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        var builder = new StringBuilder();
        WriteElement(builder, document.RootElement, 0, inline: false);
        return builder.ToString().TrimStart('\n');
    }

    private static void WriteNode(Utf8JsonWriter writer, YamlNode node, string source) {
        switch (node) {
            case YamlMappingNode mapping: {
                writer.WriteStartObject();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var pair in mapping.Children) {
                    if (pair.Key is not YamlScalarNode { Value: { } key }) {
                        throw new InvalidOperationException($"[CONFIG-YAML] {source} 映射键必须是标量");
                    }
                    if (!seen.Add(key)) {
                        throw new InvalidOperationException($"[CONFIG-YAML] {source} 重复键 '{key}'");
                    }
                    writer.WritePropertyName(key);
                    WriteNode(writer, pair.Value, source);
                }
                writer.WriteEndObject();
                break;
            }

            case YamlSequenceNode sequence:
                writer.WriteStartArray();
                foreach (var item in sequence.Children) {
                    WriteNode(writer, item, source);
                }
                writer.WriteEndArray();
                break;

            case YamlScalarNode scalar:
                WriteScalar(writer, scalar);
                break;

            default:
                throw new InvalidOperationException(
                    $"[CONFIG-YAML] {source} 不支持的节点类型 {node.NodeType}（锚点/别名请展开后使用）");
        }
    }

    private static void WriteScalar(Utf8JsonWriter writer, YamlScalarNode scalar) {
        var value = scalar.Value;
        if (value is null) {
            writer.WriteNullValue();
            return;
        }

        // 带引号或块标量一律按字符串处理，避免 "001" / "true" 被误判
        if (scalar.Style != ScalarStyle.Plain) {
            writer.WriteStringValue(value);
            return;
        }

        switch (value) {
            case "" or "~" or "null" or "Null" or "NULL":
                writer.WriteNullValue();
                return;
            case "true" or "True" or "TRUE":
                writer.WriteBooleanValue(true);
                return;
            case "false" or "False" or "FALSE":
                writer.WriteBooleanValue(false);
                return;
        }

        if (IsInteger(value)) {
            writer.WriteNumberValue(long.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture));
            return;
        }

        if (IsDecimal(value)) {
            writer.WriteNumberValue(decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture));
            return;
        }

        writer.WriteStringValue(value);
    }

    private static bool IsInteger(string value) {
        // 拒绝前导零（001）与超长整数，保持为字符串，避免精度/进制歧义
        if (value.Length == 0 || (value.Length > 1 && value[0] == '0')) return false;
        if (value.Length > 19) return false;
        var start = value[0] is '-' or '+' ? 1 : 0;
        if (start == value.Length) return false;
        for (var index = start; index < value.Length; index++) {
            if (!char.IsAsciiDigit(value[index])) return false;
        }
        return true;
    }

    private static bool IsDecimal(string value) {
        if (value.Length > 1 && value[0] == '0' && value[1] is not '.') return false;
        return decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    private static void WriteElement(StringBuilder builder, JsonElement element, int indent, bool inline) {
        switch (element.ValueKind) {
            case JsonValueKind.Object:
                WriteObject(builder, element, indent, inline);
                break;
            case JsonValueKind.Array:
                WriteArray(builder, element, indent, inline);
                break;
            case JsonValueKind.String:
                builder.Append(QuoteString(element.GetString() ?? string.Empty));
                break;
            case JsonValueKind.Number:
                builder.Append(element.GetRawText());
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            default:
                builder.Append("null");
                break;
        }
    }

    private static void WriteObject(StringBuilder builder, JsonElement element, int indent, bool inline) {
        var properties = element.EnumerateObject().ToArray();
        if (properties.Length == 0) {
            builder.Append("{}");
            return;
        }

        var first = true;
        foreach (var property in properties) {
            if (!first || !inline) {
                builder.Append('\n').Append(' ', indent);
            }
            first = false;
            builder.Append(QuoteString(property.Name)).Append(':');

            // 值以换行开头说明是块状子结构（key:\n  child），否则必须补一个空格
            // （`key:[]` / `key: value` 在 YAML 块上下文中缺空格会解析失败）
            var valueBuilder = new StringBuilder();
            WriteElement(valueBuilder, property.Value, indent + 2, inline: false);
            var valueText = valueBuilder.ToString();
            if (!valueText.StartsWith('\n')) {
                builder.Append(' ');
            }
            builder.Append(valueText);
        }
    }

    private static void WriteArray(StringBuilder builder, JsonElement element, int indent, bool inline) {
        var items = element.EnumerateArray().ToArray();
        if (items.Length == 0) {
            builder.Append("[]");
            return;
        }

        var first = true;
        foreach (var item in items) {
            if (!first || !inline) {
                builder.Append('\n').Append(' ', indent);
            }
            first = false;
            builder.Append("- ");
            WriteElement(builder, item, indent + 2, inline: true);
        }
    }

    private static string QuoteString(string value) {
        if (value.Length == 0) return "\"\"";
        var needsQuote =
            value != value.Trim()
            || value.Contains('\n')
            || value.Contains(':')
            || value.Contains('#')
            || value.Contains('\'')
            || value.Contains('"')
            || value.Contains('\\')
            || value.StartsWith('-')
            || value.StartsWith('?')
            || value.StartsWith(':')
            || value.StartsWith(',')
            || value.StartsWith('[')
            || value.StartsWith(']')
            || value.StartsWith('{')
            || value.StartsWith('}')
            || value.StartsWith('#')
            || value.StartsWith('|')
            || value.StartsWith('>')
            || value.StartsWith('%')
            || value.StartsWith('`')
            || value.StartsWith('!')
            || value.StartsWith('&')
            || value.StartsWith('*')
            || value.StartsWith('@')
            || value is "null" or "Null" or "NULL" or "~" or "true" or "True" or "TRUE" or "false" or "False" or "FALSE"
            || IsInteger(value)
            || IsDecimal(value);

        return needsQuote
            ? "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\""
            : value;
    }
}
