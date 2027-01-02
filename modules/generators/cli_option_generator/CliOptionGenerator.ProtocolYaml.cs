namespace CliOption.Generator;

/// <summary>从 jcc.yaml 的 root.parameters 生成 CliArg 枚举与解析器 — 参数唯一真相归协议 YAML（ADR 0271 / TASK422 P2）。</summary>
public sealed partial class CliOptionGenerator {
    private static void GenerateParserFromProtocolYaml(SourceProductionContext context, string yamlText) {
        if (string.IsNullOrWhiteSpace(yamlText))
            return;
        YamlNode document;
        try {
            document = new YamlLiteParser().Parse(yamlText);
        } catch (YamlParseException) {
            // 语法/字段错误由 JccProtocol.Generator 报 JCCPxxx 编译诊断（带 YAML 行号）。
            return;
        }
        if (document is not YamlMapping docMap)
            return;
        var root = FindNode(docMap, "root") as YamlMapping;
        if (root is null)
            return;
        if (FindNode(root, "parameters") is not YamlSequence sequence)
            return;

        var options = new List<CliOptionInfo>();
        foreach (var item in sequence.Items) {
            if (item is not YamlMapping param)
                continue;
            if (BoolValue(param, "early") == true)
                continue;
            var id = TextValue(param, "id");
            if (string.IsNullOrEmpty(id))
                continue;
            var name = TextValue(param, "name") ?? "";
            var shortName = TextValue(param, "shortName") ?? "";
            var valueKind = TextValue(param, "type") ?? "String";
            var acceptsValue = !string.Equals(valueKind, "Bool", StringComparison.Ordinal);
            options.Add(new CliOptionInfo(
                id!,
                name,
                shortName,
                TextValue(param, "summary") ?? "",
                acceptsValue,
                BoolValue(param, "isNegation") ?? false,
                TextValue(param, "riskLevel"),
                TextValue(param, "category"),
                TextValue(param, "example"),
                TextValue(param, "aliasOf"),
                TextValue(param, "aliasValue"),
                TextValue(param, "envVar")));
        }
        if (options.Count == 0)
            return;
        GenerateParser(context, new CliEnumInfo(
            "global::JoinCode.CliArg",
            "CliArg",
            "JoinCode",
            options.ToImmutableArray(),
            true));
    }

    private static YamlNode? FindNode(YamlMapping map, string key) {
        foreach (var pair in map.Entries) {
            if (pair.Key == key)
                return pair.Value;
        }
        return null;
    }

    private static string? TextValue(YamlMapping map, string key) {
        var node = FindNode(map, key) as YamlScalar;
        return node is null ? null : node.Text;
    }

    private static bool? BoolValue(YamlMapping map, string key) {
        var text = TextValue(map, key);
        if (text == "true") return true;
        if (text == "false") return false;
        return null;
    }
}
