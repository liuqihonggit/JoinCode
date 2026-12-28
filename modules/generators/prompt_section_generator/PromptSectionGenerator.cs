

namespace PromptSection.Generator;

/// <summary>
/// 提示词 Section 源码生成器 — 扫描 [PromptSection] 特性，自动生成：
/// 1. UserPromptKeywordType 枚举（从 Keywords 自动收集）
/// 2. UserPromptKeywordResult 结果类
/// 3. UserPromptKeywordAnalyzer 检测类（正则 + AnalyzeInput + Matches 方法）
/// 4. KeywordSectionMapper 映射代码
/// 5. PromptSectionRegistration 注册代码
/// </summary>
[Generator]
public sealed class PromptSectionGenerator : IIncrementalGenerator {
    private const string PromptSectionAttributeFullName = "JoinCode.Abstractions.Attributes.PromptSectionAttribute";

    /// <summary>注册名未在顺序 YAML 中声明 — 显式设计不允许「没登记就按默认顺序蒙混过关」。</summary>
    private static readonly DiagnosticDescriptor MissingOrderEntry = new(
        "JCCGEN001",
        "注册名缺少显式顺序",
        "提示词段落 '{0}' 未在 sections.yaml 中登记顺序，无法确定它在系统提示词中的位置",
        "Generator",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context) {
        var sectionInfos = context.CompilationProvider
            .SelectMany(static (compilation, _) => {
                var types = AttributeScanner.ScanTypesWithAttribute(compilation, PromptSectionAttributeFullName);
                var attrSymbol = compilation.GetTypeByMetadataName(PromptSectionAttributeFullName);
                if (attrSymbol is null)
                    return ImmutableArray<PromptSectionInfo>.Empty;

                var results = new List<PromptSectionInfo>();
                foreach (var typeSymbol in types) {
                    var attr = AttributeScanner.GetAttribute(typeSymbol, attrSymbol);
                    if (attr is null) continue;

                    var info = ExtractSectionInfo(typeSymbol, attr);
                    if (info is not null)
                        results.Add(info);
                }
                return results.ToImmutableArray();
            })
            .Collect();

        var orderFiles = context.AdditionalTextsProvider
            .Where(static file => string.Equals(Path.GetFileName(file.Path), "sections.yaml", StringComparison.OrdinalIgnoreCase))
            .Collect();

        // 触发规则（keywords / regex）的唯一来源是 resources/prompts/sections/**/*.yml 的 triggers 块
        var triggerFiles = context.AdditionalTextsProvider
            .Where(static file => file.Path.Replace('\\', '/').Contains("/resources/prompts/sections/", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetExtension(file.Path), ".yml", StringComparison.OrdinalIgnoreCase))
            .Collect();

        context.RegisterSourceOutput(sectionInfos.Combine(orderFiles).Combine(triggerFiles), static (ctx, pair) => {
            var orderText = pair.Left.Right.Length > 0 ? pair.Left.Right[0].GetText()?.ToString() ?? "" : "";
            var triggers = ParseTriggers(pair.Right);
            var withTriggers = pair.Left.Left.Select(info => info.WithTriggers(triggers)).ToImmutableArray();
            var ordered = ApplyExplicitOrder(ctx, withTriggers, OrderYaml.ParseNames(orderText));
            GenerateKeywordEnum(ctx, ordered);
            GenerateKeywordResult(ctx);
            GenerateKeywordAnalyzer(ctx, ordered);
            GenerateSectionMapper(ctx, ordered);
            GenerateProviderRegistration(ctx, ordered);
        });
    }

    /// <summary>解析 sections yml 的 triggers 块（name → keywords + regex）。</summary>
    private static Dictionary<string, (ImmutableArray<string> Keywords, string Regex)> ParseTriggers(
        ImmutableArray<Microsoft.CodeAnalysis.AdditionalText> files) {
        var result = new Dictionary<string, (ImmutableArray<string>, string)>(StringComparer.Ordinal);
        foreach (var file in files) {
            var text = file.GetText()?.ToString();
            if (text is null || text.Trim().Length == 0) continue;

            var lines = text.Replace("\r\n", "\n").Split('\n');
            var name = "";
            var keywords = ImmutableArray.CreateBuilder<string>();
            var regexLines = new List<string>();
            var mode = 0; // 0=无 1=keywords 2=regex

            foreach (var raw in lines) {
                if (raw.Length == 0) continue;
                var trimmed = raw.TrimStart();
                if (trimmed.StartsWith("#", StringComparison.Ordinal)) continue;
                var indent = raw.Length - trimmed.Length;
                if (indent == 0) {
                    mode = 0;
                    if (trimmed.StartsWith("name:", StringComparison.Ordinal)) {
                        name = trimmed.Substring("name:".Length).Trim().Trim('"', '\'');
                    }
                    continue;
                }

                var value = trimmed.TrimEnd();
                if (value.StartsWith("triggers:", StringComparison.Ordinal)) { mode = 0; continue; }
                if (value.StartsWith("keywords:", StringComparison.Ordinal)) { mode = 1; continue; }
                if (value.StartsWith("regex:", StringComparison.Ordinal)) { mode = 2; continue; }

                if (mode == 1 && value.StartsWith("- ", StringComparison.Ordinal)) {
                    var keyword = value.Substring(2).Trim().Trim('"', '\'');
                    if (keyword.Length > 0) keywords.Add(keyword);
                } else if (mode == 2 && indent >= 4) {
                    regexLines.Add(raw.Substring(4));
                } else if (mode != 0 && value.EndsWith(":", StringComparison.Ordinal)) {
                    mode = 0;
                }
            }

            if (name.Length == 0) continue;
            if (keywords.Count > 0 || regexLines.Count > 0) {
                result[name] = (keywords.ToImmutable(), string.Join("\n", regexLines));
            }
        }
        return result;
    }

    /// <summary>按 YAML 里注册名的先后排序；没登记的段落直接报生成期错误。</summary>
    private static IReadOnlyList<PromptSectionInfo> ApplyExplicitOrder(
        SourceProductionContext context,
        ImmutableArray<PromptSectionInfo> sections,
        IReadOnlyList<string> order) {
        foreach (var section in sections) {
            if (OrderYaml.IndexOf(order, section.SectionName) == int.MaxValue)
                context.ReportDiagnostic(Diagnostic.Create(MissingOrderEntry, Location.None, section.SectionName));
        }
        return sections
            .OrderBy(section => OrderYaml.IndexOf(order, section.SectionName))
            .ThenBy(section => section.SectionName, StringComparer.Ordinal)
            .ToArray();
    }

    private static PromptSectionInfo? ExtractSectionInfo(INamedTypeSymbol typeSymbol, AttributeData attr) {
        var name = AttributeScanner.GetStringNamedArg(attr, "Name");
        var injectOn = AttributeScanner.GetIntNamedArg(attr, "InjectOn");
        var isDynamic = AttributeScanner.GetBoolNamedArg(attr, "IsDynamic");

        if (name is not { Length: > 0 })
            return null;

        var hasGetContent = AttributeScanner.HasParameterlessStaticMethod(typeSymbol, "GetContent");
        var hasCreate = AttributeScanner.HasParameterlessStaticMethod(typeSymbol, "Create");

        if (!hasGetContent && !hasCreate)
            return null;

        return new PromptSectionInfo(
            typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            typeSymbol.Name,
            typeSymbol.ContainingNamespace.ToDisplayString(),
            name,
            ImmutableArray<string>.Empty,
            "",
            injectOn,
            isDynamic,
            hasGetContent);
    }

    private static void GenerateKeywordEnum(SourceProductionContext context, IReadOnlyList<PromptSectionInfo> sections) {
        var keywordSections = sections
            .Where(s => s.Keywords.Length > 0 || !string.IsNullOrEmpty(s.RegexPattern))
            .ToList();

        if (keywordSections.Count == 0)
            return;

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using JoinCode.Abstractions.Attributes;");
        sb.AppendLine();
        sb.AppendLine("namespace Core.Prompts.Utils;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// 用户提示词关键词类型枚举 — 由 PromptSectionGenerator 从 [PromptSection] 特性自动生成。");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public enum UserPromptKeywordType");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>无匹配关键词。</summary>");
        sb.AppendLine("    [EnumValue(\"none\")] None,");

        for (var i = 0; i < keywordSections.Count; i++) {
            var s = keywordSections[i];
            var enumValue = ToCamelCase(s.SectionName);
            var enumName = ToPascalCase(s.SectionName);
            var comma = i < keywordSections.Count - 1 ? "," : "";
            sb.AppendLine($"    /// <summary>{s.SectionName} 关键词类型。</summary>");
            sb.AppendLine($"    [EnumValue(\"{enumValue}\")]{enumName}{comma}");
        }

        sb.AppendLine("}");

        context.AddSource("UserPromptKeywordType.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static void GenerateKeywordResult(SourceProductionContext context) {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace Core.Prompts.Utils;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// 用户提示词关键词分析结果 — 由 PromptSectionGenerator 自动生成。");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public sealed class UserPromptKeywordResult");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>匹配到的关键词类型。</summary>");
        sb.AppendLine("    public UserPromptKeywordType Type { get; init; }");
        sb.AppendLine("    /// <summary>匹配到的原始关键词文本。</summary>");
        sb.AppendLine("    public string MatchedKeyword { get; init; } = \"\";");
        sb.AppendLine("    /// <summary>针对该关键词建议的提示词内容。</summary>");
        sb.AppendLine("    public string SuggestedPrompt { get; init; } = \"\";");
        sb.AppendLine("    /// <summary>是否检测到提示词注入（Type 非 None 时为 true）。</summary>");
        sb.AppendLine("    public bool HasPromptInjection => Type != UserPromptKeywordType.None;");
        sb.AppendLine("}");

        context.AddSource("UserPromptKeywordResult.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static void GenerateKeywordAnalyzer(SourceProductionContext context, IReadOnlyList<PromptSectionInfo> sections) {
        var keywordSections = sections
            .Where(s => s.Keywords.Length > 0 || !string.IsNullOrEmpty(s.RegexPattern))
            .ToList();

        if (keywordSections.Count == 0)
            return;

        var sb = new StringBuilder();
        WriteKeywordAnalyzerHeader(sb);

        var regexSections = keywordSections.Where(s => !string.IsNullOrEmpty(s.RegexPattern)).ToList();
        var keywordOnlySections = keywordSections.Where(s => s.Keywords.Length > 0).ToList();
        var allKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        WriteKeywordAnalyzerFields(sb, regexSections, keywordOnlySections, allKeywords);
        WriteAnalyzeInputMethod(sb, regexSections, keywordOnlySections, allKeywords);
        WriteMatchesMethods(sb, keywordSections);
        WriteKeywordPromptConstants(sb, keywordSections);
        sb.AppendLine("}");
        context.AddSource("UserPromptKeywordAnalyzer.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static void WriteKeywordAnalyzerHeader(StringBuilder sb) {
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System.Text.RegularExpressions;");
        sb.AppendLine();
        sb.AppendLine("namespace Core.Prompts.Utils;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// 用户提示词关键词分析器 — 由 PromptSectionGenerator 从 [PromptSection] 特性自动生成。");
        sb.AppendLine("/// 提供正则匹配与分词匹配，识别用户输入中的关键词并返回对应提示词。");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static partial class UserPromptKeywordAnalyzer");
        sb.AppendLine("{");
    }
    private static void WriteKeywordAnalyzerFields(StringBuilder sb, List<PromptSectionInfo> regexSections, List<PromptSectionInfo> keywordOnlySections, HashSet<string> allKeywords) {
        foreach (var s in regexSections) {
            var fieldName = $"s_{ToCamelCase(s.SectionName)}Regex";
            sb.AppendLine($"    private static readonly Regex {fieldName} = new(");
            sb.AppendLine($"        @\"{EscapeVerbatimString(s.RegexPattern)}\",");
            sb.AppendLine("        RegexOptions.IgnoreCase | RegexOptions.Compiled);");
            sb.AppendLine();
        }

        foreach (var s in keywordOnlySections) {
            var dictFieldName = $"s_{ToCamelCase(s.SectionName)}Keywords";
            sb.AppendLine($"    private static readonly HashSet<string> {dictFieldName} = new(StringComparer.OrdinalIgnoreCase)");
            sb.AppendLine("    {");
            for (var i = 0; i < s.Keywords.Length; i++) {
                var comma = i < s.Keywords.Length - 1 ? "," : "";
                sb.AppendLine($"        \"{EscapeString(s.Keywords[i])}\"{comma}");
                allKeywords.Add(s.Keywords[i]);
            }
            sb.AppendLine("    };");
            sb.AppendLine();
        }

        if (allKeywords.Count > 0) {
            sb.AppendLine("    private static readonly HashSet<string> s_allKeywords = new(StringComparer.OrdinalIgnoreCase)");
            sb.AppendLine("    {");
            var allKwList = allKeywords.ToList();
            for (var i = 0; i < allKwList.Count; i++) {
                var comma = i < allKwList.Count - 1 ? "," : "";
                sb.AppendLine($"        \"{EscapeString(allKwList[i])}\"{comma}");
            }
            sb.AppendLine("    };");
            sb.AppendLine();
        }
    }
    private static void WriteAnalyzeInputMethod(StringBuilder sb, List<PromptSectionInfo> regexSections, List<PromptSectionInfo> keywordOnlySections, HashSet<string> allKeywords) {
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 分析用户输入，检测是否包含已知关键词，返回匹配结果。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"input\">用户原始输入文本。</param>");
        sb.AppendLine("    /// <returns>关键词分析结果，无匹配时 Type 为 None。</returns>");
        sb.AppendLine("    public static UserPromptKeywordResult AnalyzeInput(string input)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (string.IsNullOrWhiteSpace(input))");
        sb.AppendLine("            return new UserPromptKeywordResult { Type = UserPromptKeywordType.None };");
        sb.AppendLine();

        foreach (var s in regexSections) {
            var regexFieldName = $"s_{ToCamelCase(s.SectionName)}Regex";
            var enumName = $"UserPromptKeywordType.{ToPascalCase(s.SectionName)}";
            var promptConst = $"{ToPascalCase(s.SectionName)}KeywordPrompt";
            sb.AppendLine($"        var {ToCamelCase(s.SectionName)}Match = {regexFieldName}.Match(input);");
            sb.AppendLine($"        if ({ToCamelCase(s.SectionName)}Match.Success)");
            sb.AppendLine($"            return new UserPromptKeywordResult {{ Type = {enumName}, MatchedKeyword = {ToCamelCase(s.SectionName)}Match.Value, SuggestedPrompt = {promptConst} }};");
            sb.AppendLine();
        }

        if (allKeywords.Count > 0) {
            sb.AppendLine("        var tokens = InputTokenizer.Tokenize(input, s_allKeywords);");
            sb.AppendLine();
        }

        foreach (var s in keywordOnlySections) {
            var dictFieldName = $"s_{ToCamelCase(s.SectionName)}Keywords";
            var enumName = $"UserPromptKeywordType.{ToPascalCase(s.SectionName)}";
            var promptConst = $"{ToPascalCase(s.SectionName)}KeywordPrompt";

            sb.AppendLine($"        foreach (var token in tokens)");
            sb.AppendLine($"        {{");
            sb.AppendLine($"            if ({dictFieldName}.Contains(token))");
            sb.AppendLine($"                return new UserPromptKeywordResult {{ Type = {enumName}, MatchedKeyword = token, SuggestedPrompt = {promptConst} }};");
            sb.AppendLine($"        }}");
            sb.AppendLine();
        }

        sb.AppendLine("        return new UserPromptKeywordResult { Type = UserPromptKeywordType.None };");
        sb.AppendLine("    }");
        sb.AppendLine();
    }
    private static void WriteMatchesMethods(StringBuilder sb, List<PromptSectionInfo> keywordSections) {
        foreach (var s in keywordSections) {
            var methodName = $"Matches{ToPascalCase(s.SectionName)}Keyword";
            var hasRegex = !string.IsNullOrEmpty(s.RegexPattern);
            var hasKeywords = s.Keywords.Length > 0;

            sb.AppendLine($"    /// <summary>");
            sb.AppendLine($"    /// 判断输入是否包含 {s.SectionName} 关键词。");
            sb.AppendLine($"    /// </summary>");
            sb.AppendLine($"    /// <param name=\"input\">待检测文本。</param>");
            sb.AppendLine($"    /// <returns>包含返回 true，否则 false。</returns>");
            sb.AppendLine($"    public static bool {methodName}(string input)");
            sb.AppendLine($"    {{");
            sb.AppendLine($"        if (string.IsNullOrWhiteSpace(input)) return false;");

            if (hasRegex) {
                var regexFieldName = $"s_{ToCamelCase(s.SectionName)}Regex";
                sb.AppendLine($"        if ({regexFieldName}.IsMatch(input)) return true;");
            }

            if (hasKeywords) {
                var dictFieldName = $"s_{ToCamelCase(s.SectionName)}Keywords";
                sb.AppendLine($"        var tokens = InputTokenizer.Tokenize(input, s_allKeywords);");
                sb.AppendLine($"        foreach (var token in tokens)");
                sb.AppendLine($"        {{");
                sb.AppendLine($"            if ({dictFieldName}.Contains(token)) return true;");
                sb.AppendLine($"        }}");
            }

            sb.AppendLine($"        return false;");
            sb.AppendLine($"    }}");
            sb.AppendLine();
        }
    }
    private static void WriteKeywordPromptConstants(StringBuilder sb, List<PromptSectionInfo> keywordSections) {
        foreach (var s in keywordSections) {
            var constName = $"{ToPascalCase(s.SectionName)}KeywordPrompt";
            sb.AppendLine($"    private static readonly string {constName} = global::Core.Prompts.Sections.{s.TypeName}.GetContent();");
            sb.AppendLine();
        }
    }

    private static void GenerateSectionMapper(SourceProductionContext context, IReadOnlyList<PromptSectionInfo> sections) {
        var keywordSections = sections
            .Where(s => s.Keywords.Length > 0 || !string.IsNullOrEmpty(s.RegexPattern))
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace Core.Prompts.Utils;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// 关键词到 Section 内容的映射器 — 由 PromptSectionGenerator 自动生成。");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class KeywordSectionMapper");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 按关键词类型获取对应的 Section 内容。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"type\">关键词类型。</param>");
        sb.AppendLine("    /// <returns>Section 内容字符串，无匹配时为 null。</returns>");
        sb.AppendLine("    public static string? GetSectionContentForKeywordType(UserPromptKeywordType type) => type switch");
        sb.AppendLine("    {");

        foreach (var s in keywordSections) {
            var enumName = $"UserPromptKeywordType.{ToPascalCase(s.SectionName)}";
            sb.AppendLine($"        {enumName} => global::Core.Prompts.Sections.{s.TypeName}.GetContent(),");
        }

        sb.AppendLine("        _ => null");
        sb.AppendLine("    };");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 按 Section 名称获取对应的 Section 内容。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"name\">Section 名称（大小写不敏感）。</param>");
        sb.AppendLine("    /// <returns>Section 内容字符串，无匹配时为 null。</returns>");
        sb.AppendLine("    public static string? GetSectionContentForName(string name) => name.ToLowerInvariant() switch");
        sb.AppendLine("    {");

        foreach (var s in keywordSections) {
            var lowerName = s.SectionName.ToLowerInvariant();
            sb.AppendLine($"        \"{lowerName}\" => global::Core.Prompts.Sections.{s.TypeName}.GetContent(),");
        }

        sb.AppendLine("        _ => null");
        sb.AppendLine("    };");
        sb.AppendLine("}");

        context.AddSource("KeywordSectionMapper.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static void GenerateProviderRegistration(SourceProductionContext context, IReadOnlyList<PromptSectionInfo> sections) {
        var orderedSections = sections;

        var alwaysSections = orderedSections.Where(s => s.InjectOn == 0 && s.Keywords.Length == 0 && string.IsNullOrEmpty(s.RegexPattern)).ToList();
        var agentModeSections = orderedSections.Where(s => (s.InjectOn & 2) != 0).ToList();
        var coordinatorModeSections = orderedSections.Where(s => (s.InjectOn & 4) != 0).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using JoinCode.Abstractions.Prompts;");
        sb.AppendLine();
        sb.AppendLine("namespace Core.Prompts;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// 提示词 Section 注册表 — 由 PromptSectionGenerator 从 [PromptSection] 特性自动生成。");
        sb.AppendLine("/// 按注入模式（Always/Agent/Coordinator）分组提供 Section 序列。");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static partial class PromptSectionRegistration");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>全部已登记段落名（按 sections.yaml 声明顺序）。</summary>");
        sb.AppendLine("    public static IReadOnlyList<string> AllSectionNames { get; } = new string[] {");
        sb.AppendLine("        " + string.Join(", ", orderedSections.Select(s => $"\"{s.SectionName}\"")));
        sb.AppendLine("    };");
        sb.AppendLine();

        if (alwaysSections.Count > 0)
            AppendModeSectionBlock(sb, "GetAlwaysSections",
                "    /// 获取始终注入的 Section 集合（InjectOn=0 且无关键词）。",
                "    /// <returns>始终注入的 Section 序列。</returns>",
                alwaysSections);

        if (agentModeSections.Count > 0)
            AppendModeSectionBlock(sb, "GetAgentModeSections",
                "    /// 获取 Agent 模式下注入的 Section 集合（InjectOn 含位 2）。",
                "    /// <returns>Agent 模式 Section 序列。</returns>",
                agentModeSections);

        if (coordinatorModeSections.Count > 0)
            AppendModeSectionBlock(sb, "GetCoordinatorModeSections",
                "    /// 获取 Coordinator 模式下注入的 Section 集合（InjectOn 含位 4）。",
                "    /// <returns>Coordinator 模式 Section 序列。</returns>",
                coordinatorModeSections);

        sb.AppendLine("}");

        context.AddSource("PromptSectionRegistration.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static void AppendModeSectionBlock(
        StringBuilder sb,
        string methodName,
        string summaryLine,
        string returnsLine,
        List<PromptSectionInfo> sections) {
        sb.AppendLine("    /// <summary>");
        sb.AppendLine(summaryLine);
        sb.AppendLine("    /// </summary>");
        sb.AppendLine(returnsLine);
        sb.AppendLine($"    public static IEnumerable<SystemPromptSection> {methodName}()");
        sb.AppendLine("    {");
        foreach (var s in sections) {
            if (s.IsDynamic && s.HasGetContent)
                sb.AppendLine($"        yield return SystemPromptSection.Dynamic(\"{s.SectionName}\", () => global::Core.Prompts.Sections.{s.TypeName}.GetContent());");
            else
                sb.AppendLine($"        yield return global::Core.Prompts.Sections.{s.TypeName}.Create();");
        }
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private static string EscapeVerbatimString(string s) {
        return s.Replace("\"", "\"\"");
    }

    private static string EscapeString(string s) {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) {
            if (c == '\\') sb.Append("\\\\");
            else if (c == '"') sb.Append("\\\"");
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static string ToCamelCase(string s) {
        if (string.IsNullOrEmpty(s)) return s;
        var pascal = ToPascalCase(s);
        if (pascal.Length == 1) return pascal.ToLowerInvariant();
        return char.ToLowerInvariant(pascal[0]) + pascal.Substring(1);
    }

    private static string ToPascalCase(string s) {
        if (string.IsNullOrEmpty(s)) return s;
        var parts = s.Split('_');
        var sb = new StringBuilder();
        foreach (var part in parts) {
            if (string.IsNullOrEmpty(part)) continue;
            sb.Append(char.ToUpperInvariant(part[0]));
            sb.Append(part.Substring(1));
        }
        return sb.ToString();
    }

    private sealed class PromptSectionInfo {
        public string FullyQualifiedName { get; }
        public string TypeName { get; }
        public string Namespace { get; }
        public string SectionName { get; }
        public ImmutableArray<string> Keywords { get; }
        public string RegexPattern { get; }
        public int InjectOn { get; }
        public bool IsDynamic { get; }
        public bool HasGetContent { get; }

        public PromptSectionInfo(
            string fullyQualifiedName,
            string typeName,
            string ns,
            string sectionName,
            ImmutableArray<string> keywords,
            string regexPattern,
            int injectOn,
            bool isDynamic,
            bool hasGetContent) {
            FullyQualifiedName = fullyQualifiedName;
            TypeName = typeName;
            Namespace = ns;
            SectionName = sectionName;
            Keywords = keywords;
            RegexPattern = regexPattern;
            InjectOn = injectOn;
            IsDynamic = isDynamic;
            HasGetContent = hasGetContent;
        }

        /// <summary>用 yml triggers 覆盖触发规则；未声明的段落保持无触发。</summary>
        public PromptSectionInfo WithTriggers(
            IReadOnlyDictionary<string, (ImmutableArray<string> Keywords, string Regex)> triggers) =>
            triggers.TryGetValue(SectionName, out var trigger)
                ? new PromptSectionInfo(FullyQualifiedName, TypeName, Namespace, SectionName,
                    trigger.Keywords, trigger.Regex, InjectOn, IsDynamic, HasGetContent)
                : this;
    }
}
