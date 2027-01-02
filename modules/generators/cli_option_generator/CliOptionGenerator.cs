
namespace CliOption.Generator;

/// <summary>
/// 命令行选项源码生成器 — 扫描 [CliOption] 特性，自动生成 ParseResult + Parser 代码
/// </summary>
[Generator]
public sealed partial class CliOptionGenerator : IIncrementalGenerator {
    private const string CliOptionAttributeFullName = "JoinCode.Abstractions.Attributes.CliOptionAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context) {
        var enumInfos = context.CompilationProvider
            .SelectMany(static (compilation, _) => {
                var cliOptionAttr = compilation.GetTypeByMetadataName(CliOptionAttributeFullName);
                if (cliOptionAttr is null)
                    return ImmutableArray<CliEnumInfo>.Empty;

                var results = new List<CliEnumInfo>();
                VisitNamespaces(compilation.GlobalNamespace, compilation.Assembly, cliOptionAttr, results);
                return results.ToImmutableArray();
            })
            .Collect();

        context.RegisterSourceOutput(enumInfos, static (ctx, enums) => {
            foreach (var enumInfo in enums) {
                GenerateParser(ctx, enumInfo);
            }
        });

        // 协议唯一真相：项目带 resources/protocol/<exe>.yaml 时，CliArg 的参数真相来自 YAML（ADR 0271 / TASK422 P2）。
        var protocolYaml = context.AdditionalTextsProvider
            .Where(static text => string.Equals(Path.GetFileName(text.Path), "jcc.yaml", StringComparison.OrdinalIgnoreCase))
            .Select(static (text, ct) => text.GetText(ct)?.ToString() ?? string.Empty)
            .Collect();

        context.RegisterSourceOutput(protocolYaml, static (ctx, texts) => {
            foreach (var text in texts) {
                GenerateParserFromProtocolYaml(ctx, text);
            }
        });
    }

    private static void VisitNamespaces(
        INamespaceSymbol namespaceSymbol,
        IAssemblySymbol currentAssembly,
        INamedTypeSymbol cliOptionAttr,
        List<CliEnumInfo> results) {
        foreach (var member in namespaceSymbol.GetMembers()) {
            if (member is INamespaceSymbol childNamespace)
                VisitNamespaces(childNamespace, currentAssembly, cliOptionAttr, results);
            else if (member is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType
                     && SymbolEqualityComparer.Default.Equals(enumType.ContainingAssembly, currentAssembly)) {
                var enumInfo = CollectCliEnum(enumType, cliOptionAttr);
                if (enumInfo is not null)
                    results.Add(enumInfo);
            }
        }
    }

    private static CliEnumInfo? CollectCliEnum(INamedTypeSymbol enumType, INamedTypeSymbol cliOptionAttr) {
        var options = new List<CliOptionInfo>();
        foreach (var field in enumType.GetMembers().OfType<IFieldSymbol>()) {
            var attr = field.GetAttributes()
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, cliOptionAttr));
            if (attr is null) continue;

            var ctorArgs = attr.ConstructorArguments;
            var longName = ctorArgs.ElementAtOrDefault(0).Value as string ?? $"--{field.Name.ToLowerInvariant()}";
            var shortName = ctorArgs.ElementAtOrDefault(1).Value as string ?? "";
            var description = ctorArgs.ElementAtOrDefault(2).Value as string ?? field.Name;

            var acceptsValue = false;
            var isNegation = false;
            string? riskLevel = null;
            string? category = null;
            string? example = null;
            string? aliasOf = null;
            string? aliasValue = null;
            string? envVar = null;
            foreach (var named in attr.NamedArguments) {
                if (named.Key == "AcceptsValue") acceptsValue = (bool)(named.Value.Value ?? false);
                if (named.Key == "IsNegation") isNegation = (bool)(named.Value.Value ?? false);
                if (named.Key == "RiskLevel") riskLevel = named.Value.Value as string;
                if (named.Key == "Category") category = named.Value.Value as string;
                if (named.Key == "Example") example = named.Value.Value as string;
                if (named.Key == "AliasOf") aliasOf = named.Value.Value as string;
                if (named.Key == "AliasValue") aliasValue = named.Value.Value as string;
                if (named.Key == "EnvVar") envVar = named.Value.Value as string;
            }

            options.Add(new CliOptionInfo(
                field.Name,
                longName,
                shortName,
                description,
                acceptsValue,
                isNegation,
                riskLevel,
                category,
                example,
                aliasOf,
                aliasValue,
                envVar));
        }

        if (options.Count == 0)
            return null;

        return new CliEnumInfo(
            enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            enumType.Name,
            enumType.ContainingNamespace.ToDisplayString(),
            options.ToImmutableArray(),
            false);
    }

    private static void GenerateParser(SourceProductionContext context, CliEnumInfo enumInfo) {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Frozen;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Text.Json.Serialization;");
        sb.AppendLine();
        sb.AppendLine($"namespace {enumInfo.Namespace};");
        sb.AppendLine();
        if (enumInfo.EmitEnum) {
            sb.AppendLine($"/// <summary>{enumInfo.Name} 命令行参数枚举 — 由 CliOptionGenerator 从协议 YAML 自动生成</summary>");
            sb.AppendLine($"public enum {enumInfo.Name}");
            sb.AppendLine("{");
            foreach (var opt in enumInfo.Options) {
                sb.AppendLine($"    {opt.Name},");
            }
            sb.AppendLine("}");
            sb.AppendLine();
        }

        GenerateResultClass(sb, enumInfo);
        sb.AppendLine();
        GenerateParserClass(sb, enumInfo);
        sb.AppendLine();
        GenerateSchemaClass(sb, enumInfo);
        sb.AppendLine();
        GenerateConstantsClass(sb, enumInfo);

        context.AddSource($"{enumInfo.Name}Parser.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static void GenerateResultClass(StringBuilder sb, CliEnumInfo enumInfo) {
        sb.AppendLine($"/// <summary>{enumInfo.Name} 命令行参数解析结果 — 由 CliOptionGenerator 自动生成</summary>");
        sb.AppendLine($"public sealed class {enumInfo.Name}ParseResult");
        sb.AppendLine("{");

        var nonNegationOptions = enumInfo.Options.Where(o => !o.IsNegation).ToList();
        var negationLongNames = new HashSet<string>(enumInfo.Options.Where(o => o.IsNegation).Select(o => o.LongName));

        foreach (var opt in nonNegationOptions) {
            var fieldName = ToFieldName(opt.Name);
            var hasNegation = negationLongNames.Contains("--no-" + opt.LongName.Substring(2));
            if (opt.AcceptsValue) {
                sb.AppendLine($"    /// <summary>{opt.Description}</summary>");
                sb.AppendLine($"    public string? {fieldName} {{ get; init; }}");
            } else if (hasNegation) {
                sb.AppendLine($"    /// <summary>{opt.Description}</summary>");
                sb.AppendLine($"    public bool? {fieldName} {{ get; init; }}");
            } else {
                sb.AppendLine($"    /// <summary>{opt.Description}</summary>");
                sb.AppendLine($"    public bool {fieldName} {{ get; init; }}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("    /// <summary>解析错误信息</summary>");
        sb.AppendLine("    public string? Error { get; init; }");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>是否有错误</summary>");
        sb.AppendLine("    public bool HasError => !string.IsNullOrEmpty(Error);");

        sb.AppendLine("}");
    }

    private static void GenerateParserClass(StringBuilder sb, CliEnumInfo enumInfo) {
        sb.AppendLine($"/// <summary>{enumInfo.Name} 命令行参数解析器 — 由 CliOptionGenerator 自动生成</summary>");
        sb.AppendLine($"public static class {enumInfo.Name}Parser");
        sb.AppendLine("{");
        GenerateArgMapDictionary(sb, enumInfo);
        GenerateParseMethod(sb, enumInfo);
        sb.AppendLine();
        GenerateApplyEnvVarsMethod(sb, enumInfo);
        sb.AppendLine();
        GenerateHelpTextMethod(sb, enumInfo);
        sb.AppendLine("}");
    }

    private static void GenerateArgMapDictionary(StringBuilder sb, CliEnumInfo enumInfo) {
        // 反向映射字典: string -> Enum
        sb.AppendLine($"    private static readonly FrozenDictionary<string, {enumInfo.FullyQualifiedName}> __argMap = new Dictionary<string, {enumInfo.FullyQualifiedName}>");
        sb.AppendLine("    {");
        foreach (var opt in enumInfo.Options) {
            sb.AppendLine($"        [\"{GeneratorStringEscaper.EscapeString(opt.LongName)}\"] = {enumInfo.FullyQualifiedName}.{opt.Name},");
            if (!string.IsNullOrEmpty(opt.ShortName)) {
                sb.AppendLine($"        [\"{GeneratorStringEscaper.EscapeString(opt.ShortName)}\"] = {enumInfo.FullyQualifiedName}.{opt.Name},");
            }
        }
        sb.AppendLine("    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);");
    }

    private static void GenerateParseSwitch(StringBuilder sb, CliEnumInfo enumInfo) {
        var positiveByLongName = enumInfo.Options.Where(o => !o.IsNegation).ToLookup(o => o.LongName);
        foreach (var opt in enumInfo.Options) {
            var fieldName = ToFieldName(opt.Name);
            var camelName = ToCamelCase(fieldName);

            sb.AppendLine($"                case {enumInfo.FullyQualifiedName}.{opt.Name}:");

            if (opt.IsNegation) {
                var positiveOpt = positiveByLongName["--" + opt.LongName.Substring(5)].FirstOrDefault();
                var positiveCamel = positiveOpt != null ? ToCamelCase(positiveOpt.Name) : ToCamelCase(ToPascalCaseFromKebab(opt.LongName.Substring(5)));
                sb.AppendLine($"                    {positiveCamel} = false;");
            } else if (opt.AcceptsValue) {
                // 缺值判定：末尾、或下一个 token 本身是已注册选项。
                // 后者防止 `-p --await 5` 把 `--await` 当成提示词，错误位置指向真正的缺值选项。
                sb.AppendLine($"                    if (i + 1 >= args.Length) {{ error = $\"{{args[i]}} 需要一个值\"; break; }}");
                sb.AppendLine($"                    if (__argMap.ContainsKey(args[i + 1])) {{ error = $\"{{args[i]}} 需要一个值（下一个参数 {{args[i + 1]}} 是选项）\"; break; }}");
                sb.AppendLine($"                    {camelName} = args[++i];");
            } else {
                sb.AppendLine($"                    {camelName} = true;");
            }

            sb.AppendLine("                    break;");
            sb.AppendLine();
        }
    }

    private static void GenerateParseMethod(StringBuilder sb, CliEnumInfo enumInfo) {
        // Parse 方法
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 解析命令行参数");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    public static {enumInfo.Name}ParseResult Parse(string[] args)");
        sb.AppendLine("    {");
        sb.AppendLine("        ArgumentNullException.ThrowIfNull(args);");
        sb.AppendLine();

        // 声明局部变量
        var nonNegationOptions = enumInfo.Options.Where(o => !o.IsNegation).ToList();
        var negationLongNames = new HashSet<string>(enumInfo.Options.Where(o => o.IsNegation).Select(o => o.LongName));
        foreach (var opt in nonNegationOptions) {
            var fieldName = ToFieldName(opt.Name);
            var hasNegation = negationLongNames.Contains("--no-" + opt.LongName.Substring(2));
            if (opt.AcceptsValue) {
                sb.AppendLine($"        string? {ToCamelCase(fieldName)} = null;");
            } else if (hasNegation) {
                sb.AppendLine($"        bool? {ToCamelCase(fieldName)} = null;");
            } else {
                sb.AppendLine($"        var {ToCamelCase(fieldName)} = false;");
            }
        }
        sb.AppendLine("        string? error = null;");
        sb.AppendLine();

        // 解析循环
        sb.AppendLine("        for (var i = 0; i < args.Length; i++)");
        sb.AppendLine("        {");
        sb.AppendLine($"            if (!__argMap.TryGetValue(args[i], out var cliArg)) {{ if (args[i].StartsWith('-')) {{ error = $\"未知选项: {{args[i]}}\"; break; }} continue; }}");
        sb.AppendLine();
        sb.AppendLine("            switch (cliArg)");
        sb.AppendLine("            {");
        GenerateParseSwitch(sb, enumInfo);
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();

        GenerateAliasExpansion(sb, enumInfo);

        // 构造结果
        sb.AppendLine($"        return new {enumInfo.Name}ParseResult");
        sb.AppendLine("        {");
        foreach (var opt in nonNegationOptions) {
            var fieldName = ToFieldName(opt.Name);
            var camelName = ToCamelCase(fieldName);
            sb.AppendLine($"            {fieldName} = {camelName},");
        }
        sb.AppendLine("            Error = error,");
        sb.AppendLine("        };");

        sb.AppendLine("    }");
    }

    private static void GenerateHelpTextMethod(StringBuilder sb, CliEnumInfo enumInfo) {
        // 分层 Help: Short / Categorized / Examples
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 生成分层帮助文本");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"level\">帮助级别: short/categorized/examples</param>");
        sb.AppendLine("    public static string GetHelpText(string level = \"categorized\")");
        sb.AppendLine("    {");
        sb.AppendLine("        return level switch");
        sb.AppendLine("        {");
        sb.AppendLine("            \"short\" => GetShortHelp(),");
        sb.AppendLine("            \"examples\" => GetExamplesHelp(),");
        sb.AppendLine("            _ => GetCategorizedHelp()");
        sb.AppendLine("        };");
        sb.AppendLine("    }");
        sb.AppendLine();
        EmitShortHelp(sb, enumInfo);
        EmitCategorizedHelp(sb, enumInfo);
        EmitExamplesHelp(sb, enumInfo);
    }

    private static void EmitShortHelp(StringBuilder sb, CliEnumInfo enumInfo) {
        // Short Help — 5-10词，动词开头
        sb.AppendLine("    private static string GetShortHelp()");
        sb.AppendLine("    {");
        var shortSb = new StringBuilder();
        shortSb.AppendLine($"用法: {enumInfo.Name.ToLowerInvariant()} [选项]");
        shortSb.AppendLine();
        foreach (var opt in enumInfo.Options.Where(o => !o.IsNegation)) {
            var label = string.IsNullOrEmpty(opt.ShortName)
                ? $"{opt.LongName}"
                : $"{opt.ShortName}/{opt.LongName}";
            if (opt.AcceptsValue) label += " <值>";
            shortSb.AppendLine($"  {PadDisplayWidth(label, 24)} {opt.Description.Split('。')[0].Split(',')[0]}");
        }
        WriteReturnString(sb, shortSb.ToString());
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private static void EmitCategorizedHelp(StringBuilder sb, CliEnumInfo enumInfo) {
        // Categorized Help — 按分类分组
        sb.AppendLine("    private static string GetCategorizedHelp()");
        sb.AppendLine("    {");
        var catSb = new StringBuilder();
        catSb.AppendLine($"用法: {enumInfo.Name.ToLowerInvariant()} [选项]");
        catSb.AppendLine();

        var categories = enumInfo.Options
            .Where(o => !o.IsNegation)
            .GroupBy(o => o.Category ?? "其他")
            .OrderBy(g => g.Key);

        foreach (var cat in categories) {
            catSb.AppendLine($"  {cat.Key}:");
            foreach (var opt in cat) {
                var label = string.IsNullOrEmpty(opt.ShortName)
                    ? $"    {opt.LongName}"
                    : $"    {opt.ShortName}, {opt.LongName}";
                if (opt.AcceptsValue) label += " <值>";
                // 按显示宽度补齐：`<值>` 里的全角字符占两列，用 string.PadRight 会少补一格，
                // 导致同一分类里「带值 / 不带值」两行描述列错开，长帮助页看起来是乱的。
                label = PadDisplayWidth(label, 40);
                var riskLabel = opt.RiskLevel switch {
                    "read" => "只读",
                    "write" => "写",
                    "dangerous" => "危险",
                    _ => opt.RiskLevel
                };
                var riskTag = string.IsNullOrEmpty(riskLabel) ? "" : $" [{riskLabel}]";
                catSb.AppendLine($"{label}{opt.Description}{riskTag}");
            }
            catSb.AppendLine();
        }
        WriteReturnString(sb, catSb.ToString());
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private static void EmitExamplesHelp(StringBuilder sb, CliEnumInfo enumInfo) {
        // Examples Help — 展示示例
        sb.AppendLine("    private static string GetExamplesHelp()");
        sb.AppendLine("    {");
        var exSb = new StringBuilder();
        exSb.AppendLine("示例:");
        exSb.AppendLine();
        foreach (var opt in enumInfo.Options.Where(o => !string.IsNullOrEmpty(o.Example))) {
            exSb.AppendLine($"  # {opt.Description.Split('。')[0].Split(',')[0]}");
            exSb.AppendLine($"  {opt.Example}");
            exSb.AppendLine();
        }
        WriteReturnString(sb, exSb.ToString());
        sb.AppendLine("    }");
    }

    /// <summary>
    /// 生成别名展开代码 — 在 Parse 方法内、构造 ParseResult 之前调用
    /// 自动从 [CliOption(AliasOf=..., AliasValue=...)] 声明生成，消除 ParseArgs 中手动 if 链
    /// 规则: 显式设置优先于别名展开（bool→string 别名检查目标 is null）
    /// </summary>
    private static void GenerateAliasExpansion(StringBuilder sb, CliEnumInfo enumInfo) {
        var aliasOptions = enumInfo.Options
            .Where(o => !o.IsNegation && !string.IsNullOrEmpty(o.AliasOf))
            .ToList();

        if (aliasOptions.Count == 0)
            return;

        sb.AppendLine("        // 别名展开 — AliasOf/AliasValue 自动展开（显式设置优先）");
        var optionsByLongName = enumInfo.Options.ToLookup(o => o.LongName);
        foreach (var opt in aliasOptions) {
            var sourceCamel = ToCamelCase(ToFieldName(opt.Name));
            var aliasOf = opt.AliasOf;
            var targetOpt = aliasOf is not null ? optionsByLongName[aliasOf].FirstOrDefault() : null;
            if (targetOpt is null)
                continue;
            var targetCamel = ToCamelCase(ToFieldName(targetOpt.Name));

            if (string.IsNullOrEmpty(opt.AliasValue)) {
                // bool→bool 别名: if (source) target = true;
                sb.AppendLine($"        if ({sourceCamel}) {targetCamel} = true;");
            } else {
                // bool→string 别名: if (source && target is null) target = "value";
                sb.AppendLine($"        if ({sourceCamel} && {targetCamel} is null) {targetCamel} = \"{GeneratorStringEscaper.EscapeString(opt.AliasValue!)}\";");
            }
        }
        sb.AppendLine();
    }

    /// <summary>
    /// 生成 ApplyEnvVars 方法 — 将已解析的选项值同步到环境变量
    /// 自动从 [CliOption(EnvVar=...)] 声明生成，消除 ParseArgs 中手动 SetEnvironmentVariable
    /// 值选项设为实际值，bool 选项设为 "1"
    /// </summary>
    private static void GenerateApplyEnvVarsMethod(StringBuilder sb, CliEnumInfo enumInfo) {
        var envVarOptions = enumInfo.Options
            .Where(o => !o.IsNegation && !string.IsNullOrEmpty(o.EnvVar))
            .ToList();

        if (envVarOptions.Count == 0)
            return;

        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 将已解析的选项值同步到环境变量 — 自动从 [CliOption(EnvVar=...)] 声明生成");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    public static void ApplyEnvVars({enumInfo.Name}ParseResult result)");
        sb.AppendLine("    {");
        sb.AppendLine("        ArgumentNullException.ThrowIfNull(result);");
        sb.AppendLine();
        foreach (var opt in envVarOptions) {
            var fieldName = ToFieldName(opt.Name);
            if (opt.AcceptsValue) {
                sb.AppendLine($"        if (!string.IsNullOrEmpty(result.{fieldName}))");
                sb.AppendLine($"            System.Environment.SetEnvironmentVariable(\"{GeneratorStringEscaper.EscapeString(opt.EnvVar!)}\", result.{fieldName});");
            } else {
                sb.AppendLine($"        if (result.{fieldName})");
                sb.AppendLine($"            System.Environment.SetEnvironmentVariable(\"{GeneratorStringEscaper.EscapeString(opt.EnvVar!)}\", \"1\");");
            }
        }
        sb.AppendLine("    }");
    }

    private static void WriteReturnString(StringBuilder sb, string content) {
        var lines = content.Split('\n');
        sb.AppendLine("        return");
        var isFirst = true;
        foreach (var line in lines) {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Length > 0) {
                sb.AppendLine($"            {(isFirst ? "" : "+ ")}\"{GeneratorStringEscaper.EscapeString(trimmed)}\\n\"");
                isFirst = false;
            }
        }
        sb.AppendLine("            ;");
    }

    private static string ToFieldName(string enumMemberName) {
        if (enumMemberName.Length <= 1) return enumMemberName;
        return enumMemberName;
    }

    private static string ToCamelCase(string name) {
        if (name.Length <= 1) return name.ToLowerInvariant();
        var result = char.ToLowerInvariant(name[0]) + name.Substring(1);
        return IsCSharpKeyword(result) ? "@" + result : result;
    }

    private static readonly HashSet<string> CSharpKeywords = new(System.StringComparer.Ordinal) {
        "abstract",
        "as",
        "base",
        "bool",
        "break",
        "byte",
        "case",
        "catch",
        "char",
        "checked",
        "class",
        "const",
        "continue",
        "decimal",
        "default",
        "delegate",
        "do",
        "double",
        "else",
        "enum",
        "event",
        "explicit",
        "extern",
        "false",
        "finally",
        "fixed",
        "float",
        "for",
        "foreach",
        "goto",
        "if",
        "implicit",
        "in",
        "int",
        "interface",
        "internal",
        "is",
        "lock",
        "long",
        "namespace",
        "new",
        "null",
        "object",
        "operator",
        "out",
        "override",
        "params",
        "private",
        "protected",
        "public",
        "readonly",
        "ref",
        "return",
        "sbyte",
        "sealed",
        "short",
        "sizeof",
        "stackalloc",
        "static",
        "string",
        "struct",
        "switch",
        "this",
        "throw",
        "true",
        "try",
        "typeof",
        "uint",
        "ulong",
        "unchecked",
        "unsafe",
        "ushort",
        "using",
        "virtual",
        "void",
        "volatile",
        "while",
    };

    private static bool IsCSharpKeyword(string name) => CSharpKeywords.Contains(name);

    private static string ToPascalCaseFromKebab(string kebab) {
        var parts = kebab.Split('-');
        var sb2 = new StringBuilder();
        foreach (var part in parts) {
            if (part.Length == 0) continue;
            sb2.Append(char.ToUpperInvariant(part[0]));
            sb2.Append(part.Substring(1));
        }
        return sb2.ToString();
    }


    /// <summary>
    /// 生成 Schema 类 — 自动从 [CliOption] 特性生成 CLI 参数定义
    /// 对齐架构指南可发现性：Agent 可动态查询参数定义、类型、权限
    /// </summary>
    private static void GenerateSchemaClass(StringBuilder sb, CliEnumInfo enumInfo) {
        sb.AppendLine($"/// <summary>{enumInfo.Name} CLI 参数 schema 属性定义 — 由 CliOptionGenerator 自动生成</summary>");
        sb.AppendLine($"public sealed class {enumInfo.Name}SchemaProperty");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>参数长名（如 --debug）</summary>");
        sb.AppendLine("    public string Name { get; init; } = \"\";");
        sb.AppendLine("    /// <summary>参数短名（如 -d），无短名时为空字符串</summary>");
        sb.AppendLine("    public string ShortName { get; init; } = \"\";");
        sb.AppendLine("    /// <summary>参数描述文本</summary>");
        sb.AppendLine("    public string Description { get; init; } = \"\";");
        sb.AppendLine("    /// <summary>参数类型（boolean 或 string）</summary>");
        sb.AppendLine("    public string Type { get; init; } = \"boolean\";");
        sb.AppendLine("    /// <summary>是否接受值参数</summary>");
        sb.AppendLine("    public bool AcceptsValue { get; init; }");
        sb.AppendLine("    /// <summary>风险等级（可选），用于权限管控</summary>");
        sb.AppendLine("    public string? RiskLevel { get; init; }");
        sb.AppendLine("    /// <summary>参数分类（可选），用于帮助文本分组</summary>");
        sb.AppendLine("    public string? Category { get; init; }");
        sb.AppendLine("    /// <summary>用法示例（可选）</summary>");
        sb.AppendLine("    public string? Example { get; init; }");
        sb.AppendLine("}");
        sb.AppendLine();

        sb.AppendLine($"/// <summary>{enumInfo.Name} CLI 参数 schema 定义集合 — 由 CliOptionGenerator 自动生成</summary>");
        sb.AppendLine($"public static class {enumInfo.Name}Schema");
        sb.AppendLine("{");

        // 生成 Properties 数组
        sb.AppendLine($"    /// <summary>所有参数属性定义数组</summary>");
        sb.AppendLine($"    public static readonly {enumInfo.Name}SchemaProperty[] Properties =");
        sb.AppendLine("    {");
        foreach (var opt in enumInfo.Options.Where(o => !o.IsNegation)) {
            var type = opt.AcceptsValue ? "\"string\"" : "\"boolean\"";
            var riskLevelStr = !string.IsNullOrEmpty(opt.RiskLevel) ? $"\"{GeneratorStringEscaper.EscapeString(opt.RiskLevel!)}\"" : "null";
            var categoryStr = !string.IsNullOrEmpty(opt.Category) ? $"\"{GeneratorStringEscaper.EscapeString(opt.Category!)}\"" : "null";
            var exampleStr = !string.IsNullOrEmpty(opt.Example) ? $"\"{GeneratorStringEscaper.EscapeString(opt.Example!)}\"" : "null";
            var shortNameStr = !string.IsNullOrEmpty(opt.ShortName) ? $"\"{GeneratorStringEscaper.EscapeString(opt.ShortName!)}\"" : "\"\"";

            sb.AppendLine($"        new() {{ Name = \"{GeneratorStringEscaper.EscapeString(opt.LongName)}\", ShortName = {shortNameStr}, Description = \"{GeneratorStringEscaper.EscapeString(opt.Description)}\", Type = {type}, AcceptsValue = {opt.AcceptsValue.ToString().ToLowerInvariant()}, RiskLevel = {riskLevelStr}, Category = {categoryStr}, Example = {exampleStr} }},");
        }
        sb.AppendLine("    };");
        sb.AppendLine();

        AppendSchemaToJsonMethod(sb);

        sb.AppendLine("}");
    }

    private static void AppendSchemaToJsonMethod(StringBuilder sb) {
        // 生成 ToJson() 方法 — Utf8JsonWriter 直接写 JSON，AOT 兼容，无需 JsonContext
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 将 Properties 序列化为 JSON 字符串 — Utf8JsonWriter 直接写，AOT 兼容");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static string ToJson()");
        sb.AppendLine("    {");
        sb.AppendLine("        using var stream = new System.IO.MemoryStream();");
        sb.AppendLine("        using var writer = new System.Text.Json.Utf8JsonWriter(stream, new System.Text.Json.JsonWriterOptions");
        sb.AppendLine("        {");
        sb.AppendLine("            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping");
        sb.AppendLine("        });");
        sb.AppendLine("        writer.WriteStartArray();");
        sb.AppendLine("        foreach (var p in Properties)");
        sb.AppendLine("        {");
        sb.AppendLine("            writer.WriteStartObject();");
        sb.AppendLine("            writer.WriteString(\"name\", p.Name);");
        sb.AppendLine("            writer.WriteString(\"shortName\", p.ShortName);");
        sb.AppendLine("            writer.WriteString(\"description\", p.Description);");
        sb.AppendLine("            writer.WriteString(\"type\", p.Type);");
        sb.AppendLine("            writer.WriteBoolean(\"acceptsValue\", p.AcceptsValue);");
        sb.AppendLine("            if (p.RiskLevel is not null) writer.WriteString(\"riskLevel\", p.RiskLevel);");
        sb.AppendLine("            if (p.Category is not null) writer.WriteString(\"category\", p.Category);");
        sb.AppendLine("            if (p.Example is not null) writer.WriteString(\"example\", p.Example);");
        sb.AppendLine("            writer.WriteEndObject();");
        sb.AppendLine("        }");
        sb.AppendLine("        writer.WriteEndArray();");
        sb.AppendLine("        writer.Flush();");
        sb.AppendLine("        return System.Text.Encoding.UTF8.GetString(stream.ToArray());");
        sb.AppendLine("    }");
    }

    private static void GenerateConstantsClass(StringBuilder sb, CliEnumInfo enumInfo) {
        sb.AppendLine($"/// <summary>{enumInfo.Name} 选项名常量定义 — 由 CliOptionGenerator 自动生成</summary>");
        sb.AppendLine($"public static class {enumInfo.Name}CliOptionConstants");
        sb.AppendLine("{");

        foreach (var opt in enumInfo.Options) {
            var constName = opt.Name + "LongName";
            sb.AppendLine($"    /// <summary>{opt.Description} 长选项名</summary>");
            sb.AppendLine($"    public const string {constName} = \"{GeneratorStringEscaper.EscapeString(opt.LongName)}\";");

            if (!string.IsNullOrEmpty(opt.ShortName)) {
                var shortConstName = opt.Name + "ShortName";
                sb.AppendLine($"    /// <summary>{opt.Description} 短选项名</summary>");
                sb.AppendLine($"    public const string {shortConstName} = \"{GeneratorStringEscaper.EscapeString(opt.ShortName)}\";");
            }
        }

        GenerateBooleanFlagsSet(sb, enumInfo);
        GenerateAllOptionNamesSet(sb, enumInfo);

        sb.AppendLine("}");
    }

    /// <summary>
    /// 生成 BooleanFlags FrozenSet — AcceptsValue=false 选项的长名+短名，用于参数解析时避免布尔标志误吞下一个 token
    /// </summary>
    private static void GenerateBooleanFlagsSet(StringBuilder sb, CliEnumInfo enumInfo) {
        var booleanFlags = enumInfo.Options.Where(o => !o.AcceptsValue).ToList();
        if (booleanFlags.Count == 0)
            return;

        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 布尔标志集合 — 所有 AcceptsValue=false 选项的长名+短名，用于参数解析时避免布尔标志误吞下一个 token");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    public static readonly FrozenSet<string> BooleanFlags = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, new string[]");
        sb.AppendLine("    {");
        foreach (var opt in booleanFlags) {
            sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.LongName)}\",");
            if (!string.IsNullOrEmpty(opt.ShortName))
                sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.ShortName)}\",");
        }
        sb.AppendLine("    });");
    }

    /// <summary>
    /// 生成 AllOptionNames FrozenSet — 所有选项的长名+短名，用于未知标志检测。
    /// 总是生成（即使无布尔标志），供 DetectUnknownOptions 合并子命令白名单。
    /// </summary>
    private static void GenerateAllOptionNamesSet(StringBuilder sb, CliEnumInfo enumInfo) {
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 全选项名集合 — 所有选项的长名+短名，用于未知标志检测");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    public static readonly FrozenSet<string> AllOptionNames = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, new string[]");
        sb.AppendLine("    {");
        foreach (var opt in enumInfo.Options) {
            sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.LongName)}\",");
            if (!string.IsNullOrEmpty(opt.ShortName))
                sb.AppendLine($"        \"{GeneratorStringEscaper.EscapeString(opt.ShortName)}\",");
        }
        sb.AppendLine("    });");
    }

    private sealed class CliEnumInfo {
        public string FullyQualifiedName { get; }
        public string Name { get; }
        public string Namespace { get; }
        public ImmutableArray<CliOptionInfo> Options { get; }
        public bool EmitEnum { get; }

        public CliEnumInfo(string fullyQualifiedName, string name, string ns, ImmutableArray<CliOptionInfo> options, bool emitEnum) {
            FullyQualifiedName = fullyQualifiedName;
            Name = name;
            Namespace = ns;
            Options = options;
            EmitEnum = emitEnum;
        }
    }

    /// <summary>按终端显示宽度右补空格 — 全角字符（CJK、全角标点）按两列计。</summary>
    private static string PadDisplayWidth(string text, int width) {
        var actual = 0;
        foreach (var c in text)
            actual += IsWideChar(c) ? 2 : 1;
        return actual >= width ? text : text + new string(' ', width - actual);
    }

    /// <summary>是否为双宽字符（终端占两列）— 覆盖 CJK、谚文、全角形式等常用区段。</summary>
    private static bool IsWideChar(char c) =>
        c is >= (char)0x1100 and <= (char)0x115F   // 谚文字母
            or >= (char)0x2E80 and <= (char)0xA4CF // CJK 部首/汉字/日文假名等
            or >= (char)0xAC00 and <= (char)0xD7A3 // 谚文音节
            or >= (char)0xF900 and <= (char)0xFAFF // CJK 兼容汉字
            or >= (char)0xFE30 and <= (char)0xFE6F // CJK 兼容形式
            or >= (char)0xFF00 and <= (char)0xFF60 // 全角 ASCII/标点
            or >= (char)0xFFE0 and <= (char)0xFFE6;

    private sealed class CliOptionInfo {
        public string Name { get; }
        public string LongName { get; }
        public string ShortName { get; }
        public string Description { get; }
        public bool AcceptsValue { get; }
        public bool IsNegation { get; }
        public string? RiskLevel { get; }
        public string? Category { get; }
        public string? Example { get; }
        public string? AliasOf { get; }
        public string? AliasValue { get; }
        public string? EnvVar { get; }

        public CliOptionInfo(string name, string longName, string shortName, string description, bool acceptsValue, bool isNegation, string? riskLevel = null, string? category = null, string? example = null, string? aliasOf = null, string? aliasValue = null, string? envVar = null) {
            Name = name;
            LongName = longName;
            ShortName = shortName;
            Description = description;
            AcceptsValue = acceptsValue;
            IsNegation = isNegation;
            RiskLevel = riskLevel;
            Category = category;
            Example = example;
            AliasOf = aliasOf;
            AliasValue = aliasValue;
            EnvVar = envVar;
        }
    }
}