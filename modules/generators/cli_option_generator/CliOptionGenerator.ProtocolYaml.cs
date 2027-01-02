namespace CliOption.Generator;

/// <summary>从 jcc.yaml 的 root.parameters 生成 CliArg 枚举与解析器 — 参数唯一真相归协议 YAML（ADR 0271 / TASK424 P2）。</summary>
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

        GenerateRootArgParser(context, root);
        GenerateSubCommandConstants(context, root);
    }

    private static void GenerateRootArgParser(SourceProductionContext context, YamlMapping root) {
        if (FindNode(root, "parameters") is not YamlSequence sequence)
            return;

        var options = new List<CliOptionInfo>();
        foreach (var item in sequence.Items) {
            if (item is not YamlMapping param)
                continue;
            if (BoolValue(param, "early") == true)
                continue;
            var id = TextValue(param, "id") ?? "";
            if (id.Length == 0)
                continue;
            var name = TextValue(param, "name") ?? "";
            var shortName = TextValue(param, "shortName") ?? "";
            var valueKind = TextValue(param, "type") ?? "String";
            var acceptsValue = !string.Equals(valueKind, "Bool", StringComparison.Ordinal);
            options.Add(new CliOptionInfo(
                id,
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

    // 子命令名 → 旧 CliOption 枚举前缀。P14 起这些子命令的参数真相迁入 jcc.yaml，
    // 旧枚举源码归档；这里只补发消费点仍在引用的「选项名常量」类，不再生成 Parser/Result/Schema。
    private static readonly Dictionary<string, string> SubCommandConstantsPrefix = new(StringComparer.Ordinal) {
        ["mcp_list"] = "McpListArg",
        ["mcp_serve"] = "McpServeArg",
        ["mcp_call"] = "ToolCallArg",
        ["slash_call"] = "ToolCallArg",
    };

    private static void GenerateSubCommandConstants(SourceProductionContext context, YamlMapping root) {
        if (FindNode(root, "subCommands") is not YamlSequence subCommands)
            return;

        var emittedPrefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in subCommands.Items) {
            if (item is not YamlMapping subCommand)
                continue;
            var commandName = TextValue(subCommand, "name");
            if (commandName is null || !SubCommandConstantsPrefix.TryGetValue(commandName, out var prefix))
                continue;
            if (!emittedPrefixes.Add(prefix))
                continue;
            if (FindNode(subCommand, "parameters") is not YamlSequence sequence)
                continue;

            var options = new List<CliOptionInfo>();
            foreach (var paramItem in sequence.Items) {
                if (paramItem is not YamlMapping param)
                    continue;
                var id = TextValue(param, "id") ?? "";
                if (id.Length == 0)
                    continue;
                var valueKind = TextValue(param, "type") ?? "String";
                var acceptsValue = !string.Equals(valueKind, "Bool", StringComparison.Ordinal);
                options.Add(new CliOptionInfo(
                    id,
                    TextValue(param, "name") ?? "",
                    TextValue(param, "shortName") ?? "",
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
                continue;
            EmitConstantsOnly(context, prefix, options);
        }
    }

    private static void EmitConstantsOnly(SourceProductionContext context, string prefix, List<CliOptionInfo> options) {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Frozen;");
        sb.AppendLine();
        sb.AppendLine("namespace JoinCode;");
        sb.AppendLine();
        sb.AppendLine($"/// <summary>{prefix} 选项名常量定义 — 由 CliOptionGenerator 从协议 YAML 自动生成</summary>");
        sb.AppendLine($"public static class {prefix}CliOptionConstants");
        sb.AppendLine("{");

        foreach (var opt in options) {
            sb.AppendLine($"    /// <summary>{opt.Description} 长选项名</summary>");
            sb.AppendLine($"    public const string {opt.Name}LongName = \"{GeneratorStringEscaper.EscapeString(opt.LongName)}\";");
            if (!string.IsNullOrEmpty(opt.ShortName)) {
                sb.AppendLine($"    /// <summary>{opt.Description} 短选项名</summary>");
                sb.AppendLine($"    public const string {opt.Name}ShortName = \"{GeneratorStringEscaper.EscapeString(opt.ShortName)}\";");
            }
        }

        var booleanFlags = options.Where(static o => !o.AcceptsValue).ToList();
        if (booleanFlags.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("    /// <summary>布尔标志集合 — AcceptsValue=false 选项的长名+短名，避免误吞下一个 token。</summary>");
            sb.AppendLine("    public static readonly FrozenSet<string> BooleanFlags = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, new string[]");
            sb.AppendLine("    {");
            foreach (var opt in booleanFlags) {
                sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.LongName)}\",");
                if (!string.IsNullOrEmpty(opt.ShortName))
                    sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.ShortName)}\",");
            }
            sb.AppendLine("    });");
        }

        sb.AppendLine();
        sb.AppendLine("    /// <summary>全选项名集合 — 所有选项的长名+短名，用于未知标志检测。</summary>");
        sb.AppendLine("    public static readonly FrozenSet<string> AllOptionNames = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, new string[]");
        sb.AppendLine("    {");
        foreach (var opt in options) {
            sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.LongName)}\",");
            if (!string.IsNullOrEmpty(opt.ShortName))
                sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.ShortName)}\",");
        }
        sb.AppendLine("    });");
        sb.AppendLine("}");

        context.AddSource($"{prefix}CliOptionConstants.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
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
