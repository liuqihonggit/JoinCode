
namespace EnumMetadata.Generator;

/// <summary>
/// 枚举元数据源码生成器 — 扫描 [EnumValue] 特性，自动生成 ToValue/FromValue 映射代码
/// </summary>
[Generator]
public sealed class EnumMetadataGenerator : IIncrementalGenerator {
    private const string EnumValueAttributeFullName = "JoinCode.Abstractions.Attributes.EnumValueAttribute";
    private const string AliasValueAttributeFullName = "JoinCode.Abstractions.Attributes.AliasValueAttribute";
    private const string SubCommandInfoAttributeFullName = "JoinCode.Abstractions.Attributes.SubCommandInfoAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context) {
        var enumInfos = context.CompilationProvider
            .SelectMany(static (compilation, _) => {
                var enumValueAttr = compilation.GetTypeByMetadataName(EnumValueAttributeFullName);
                var aliasValueAttr = compilation.GetTypeByMetadataName(AliasValueAttributeFullName);
                var subCommandInfoAttr = compilation.GetTypeByMetadataName(SubCommandInfoAttributeFullName);

                var results = new List<EnumInfo>();
                if (enumValueAttr is not null) {
                    VisitNamespaces(compilation.GlobalNamespace, compilation.Assembly, enumValueAttr, aliasValueAttr, subCommandInfoAttr, results);
                }
                return results.ToImmutableArray();
            })
            .Collect();

        context.RegisterSourceOutput(enumInfos, static (ctx, enums) => {
            foreach (var enumInfo in enums) {
                GenerateExtensionClass(ctx, enumInfo);
            }
        });
    }

    private static void VisitNamespaces(
        INamespaceSymbol namespaceSymbol,
        IAssemblySymbol currentAssembly,
        INamedTypeSymbol enumValueAttr,
        INamedTypeSymbol? aliasValueAttr,
        INamedTypeSymbol? subCommandInfoAttr,
        List<EnumInfo> results) {
        foreach (var member in namespaceSymbol.GetMembers()) {
            if (member is INamespaceSymbol childNamespace)
                VisitNamespaces(childNamespace, currentAssembly, enumValueAttr, aliasValueAttr, subCommandInfoAttr, results);
            else if (member is INamedTypeSymbol type)
                VisitType(type, currentAssembly, enumValueAttr, aliasValueAttr, subCommandInfoAttr, results);
        }
    }

    /// <summary>收集命名空间下类型的枚举：枚举直接收集，类/结构体递归进嵌套类型（支持 GuiPalette.GuiThemeVariant 这类嵌套枚举）</summary>
    private static void VisitType(
        INamedTypeSymbol type,
        IAssemblySymbol currentAssembly,
        INamedTypeSymbol enumValueAttr,
        INamedTypeSymbol? aliasValueAttr,
        INamedTypeSymbol? subCommandInfoAttr,
        List<EnumInfo> results) {
        if (type.TypeKind == TypeKind.Enum) {
            if (!SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, currentAssembly)) {
                return;
            }
            CollectEnum(type, enumValueAttr, aliasValueAttr, subCommandInfoAttr, results);
        } else if (type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface) {
            foreach (var nested in type.GetTypeMembers())
                VisitType(nested, currentAssembly, enumValueAttr, aliasValueAttr, subCommandInfoAttr, results);
        }
    }

    /// <summary>单个枚举的成员收集（[EnumValue] 为主值，额外实例为别名，兼容 [AliasValue] 与 [SubCommandInfo]）</summary>
    private static void CollectEnum(
        INamedTypeSymbol enumType,
        INamedTypeSymbol enumValueAttr,
        INamedTypeSymbol? aliasValueAttr,
        INamedTypeSymbol? subCommandInfoAttr,
        List<EnumInfo> results) {
        var members = new List<EnumMemberInfo>();
        foreach (var field in enumType.GetMembers().OfType<IFieldSymbol>()) {
            var allAttrs = field.GetAttributes()
                .Where(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, enumValueAttr))
                .ToList();

            if (allAttrs.Count > 0) {
                var value = allAttrs[0].ConstructorArguments.ElementAtOrDefault(0).Value as string ?? field.Name;

                var aliases = ImmutableArray<string>.Empty;
                if (allAttrs.Count > 1) {
                    aliases = allAttrs.Skip(1)
                        .Select(a => a.ConstructorArguments.ElementAtOrDefault(0).Value as string)
                        .Where(a => a is not null)
                        .Cast<string>()
                        .ToImmutableArray();
                } else if (aliasValueAttr is not null) {
                    var aliasAttrs = field.GetAttributes()
                        .Where(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, aliasValueAttr))
                        .Select(a => a.ConstructorArguments.ElementAtOrDefault(0).Value as string)
                        .Where(a => a is not null)
                        .Cast<string>()
                        .ToImmutableArray();
                    aliases = aliasAttrs;
                }

                SubCommandInfo? subCmdInfo = null;
                if (subCommandInfoAttr is not null) {
                    var subCmdAttr = field.GetAttributes()
                        .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, subCommandInfoAttr));
                    if (subCmdAttr is not null) {
                        var desc = subCmdAttr.ConstructorArguments.ElementAtOrDefault(0).Value as string ?? "";
                        var cat = subCmdAttr.ConstructorArguments.ElementAtOrDefault(1).Value as string ?? "";
                        var namedArgs = subCmdAttr.NamedArguments.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
                        var example = namedArgs.TryGetValue("Example", out var exArg) ? exArg.Value as string : null;
                        var isAlias = namedArgs.TryGetValue("IsAlias", out var iaArg) && iaArg.Value is true;
                        var aliasOf = namedArgs.TryGetValue("AliasOf", out var aoArg) ? aoArg.Value as string : null;
                        var isDeprecated = namedArgs.TryGetValue("IsDeprecated", out var idArg) && idArg.Value is true;
                        var selfHelp = namedArgs.TryGetValue("SelfHelp", out var shArg) && shArg.Value is true;
                        subCmdInfo = new SubCommandInfo(desc, cat, example, isAlias, aliasOf, isDeprecated, selfHelp);
                    }
                }

                members.Add(new EnumMemberInfo(field.Name, value, aliases, subCmdInfo));
            }
        }

        if (members.Count > 0) {
            results.Add(new EnumInfo(
                enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                enumType.Name,
                enumType.ContainingNamespace.ToDisplayString(),
                members.ToImmutableArray(),
                enumType.DeclaredAccessibility != Accessibility.Public));
        }
    }

    private static void GenerateExtensionClass(SourceProductionContext context, EnumInfo enumInfo) {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Frozen;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine();
        sb.AppendLine($"namespace {enumInfo.Namespace};");
        sb.AppendLine();

        var accessibility = enumInfo.IsInternal ? "internal" : "public";
        EmitEnumConstantsClass(sb, enumInfo, accessibility);
        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// {enumInfo.Name} 枚举的扩展方法（由源码生成器 EnumMetadataGenerator 生成）");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"{accessibility} static class {enumInfo.Name}Extensions");
        sb.AppendLine("{");
        EmitValueMap(sb, enumInfo);
        EmitReverseMap(sb, enumInfo);
        EmitExtensionMethods(sb, enumInfo, accessibility);
        sb.AppendLine("}");

        var subCmdMembers = enumInfo.Members.Where(m => m.SubCommandInfo is not null).ToList();
        if (subCmdMembers.Count > 0) GenerateSubCommandHelpText(sb, enumInfo, subCmdMembers);
        context.AddSource($"{enumInfo.Name}Extensions.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static void EmitEnumConstantsClass(StringBuilder sb, EnumInfo enumInfo, string accessibility) {
        // 生成 const string 常量类 — 替代手写的 XxxConstants 类
        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// {enumInfo.Name} 枚举成员的字符串值常量（由源码生成器 EnumMetadataGenerator 生成）");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"{accessibility} static class {enumInfo.Name}EnumConstants");
        sb.AppendLine("{");
        foreach (var member in enumInfo.Members) {
            sb.AppendLine("    /// <summary>枚举成员的字符串值</summary>");
            sb.AppendLine($"    public const string {member.Name} = \"{GeneratorStringEscaper.EscapeString(member.Value)}\";");
            foreach (var alias in member.Aliases) {
                sb.AppendLine("    /// <summary>枚举成员的别名常量</summary>");
                sb.AppendLine($"    public const string {member.Name}Alias_{EscapeIdentifier(alias)} = \"{GeneratorStringEscaper.EscapeString(alias)}\";");
            }
        }
        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static void EmitValueMap(StringBuilder sb, EnumInfo enumInfo) {
        // 正向映射: Enum -> string
        sb.AppendLine($"    private static readonly FrozenDictionary<{enumInfo.FullyQualifiedName}, string> __valueMap = new Dictionary<{enumInfo.FullyQualifiedName}, string>");
        sb.AppendLine("    {");
        foreach (var member in enumInfo.Members) {
            sb.AppendLine($"        [{enumInfo.FullyQualifiedName}.{member.Name}] = \"{GeneratorStringEscaper.EscapeString(member.Value)}\",");
        }
        sb.AppendLine("    }.ToFrozenDictionary();");
        sb.AppendLine();
    }

    private static void EmitReverseMap(StringBuilder sb, EnumInfo enumInfo) {
        // 反向映射: string -> Enum（含别名）
        sb.AppendLine($"    private static readonly FrozenDictionary<string, {enumInfo.FullyQualifiedName}> __reverseMap = new Dictionary<string, {enumInfo.FullyQualifiedName}>");
        sb.AppendLine("    {");
        foreach (var member in enumInfo.Members) {
            sb.AppendLine($"        [\"{GeneratorStringEscaper.EscapeString(member.Value)}\"] = {enumInfo.FullyQualifiedName}.{member.Name},");
            foreach (var alias in member.Aliases) {
                sb.AppendLine($"        [\"{GeneratorStringEscaper.EscapeString(alias)}\"] = {enumInfo.FullyQualifiedName}.{member.Name},");
            }
        }
        sb.AppendLine("    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);");
        sb.AppendLine();
    }

    private static void EmitExtensionMethods(StringBuilder sb, EnumInfo enumInfo, string accessibility) {
        // ToValue 扩展方法
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 获取枚举成员的字符串值");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    {accessibility} static string ToValue(this {enumInfo.FullyQualifiedName} value)");
        sb.AppendLine($"        => __valueMap.GetValueOrDefault(value, value.ToString().ToLowerInvariant());");
        sb.AppendLine();

        // FromValue 方法
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 从字符串值解析枚举成员");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    {accessibility} static {enumInfo.FullyQualifiedName}? FromValue(string? value)");
        sb.AppendLine($"        => value is not null && __reverseMap.TryGetValue(value, out var result) ? result : null;");

        // IsDefined 方法
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 判断枚举值是否为已定义的成员");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    {accessibility} static bool IsDefined({enumInfo.FullyQualifiedName} value)");
        sb.AppendLine("        => __valueMap.ContainsKey(value);");
        sb.AppendLine();
    }

    /// <summary>
    /// 生成 SubCommandHelpText 类 — 多级渐进式展开帮助文本
    /// </summary>
    private static void GenerateSubCommandHelpText(StringBuilder sb, EnumInfo enumInfo, List<EnumMemberInfo> subCmdMembers) {
        var accessibility = enumInfo.IsInternal ? "internal" : "public";
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// {enumInfo.Name} 子命令的渐进式帮助文本（由源码生成器 EnumMetadataGenerator 生成）");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"{accessibility} static class {enumInfo.Name}HelpText");
        sb.AppendLine("{");
        EmitSubCommandEntries(sb, subCmdMembers);
        EmitVisibilityAndCategories(sb);
        EmitCategoryAndCommandMethods(sb);
        EmitHelpEntry(sb);
        sb.AppendLine("}");
    }

    private static void EmitSubCommandEntries(StringBuilder sb, List<EnumMemberInfo> subCmdMembers) {
        // 生成 SubCommandEntry 记录
        sb.AppendLine("    /// <summary>子命令条目 — 包含命令名、描述、分类、示例、别名、废弃状态</summary>");
        sb.AppendLine("    public sealed record SubCommandEntry(string Command, string Description, string Category, string? Example, bool IsAlias, string? AliasOf, bool IsDeprecated);");
        sb.AppendLine();

        // 生成 __allEntries 数组
        sb.AppendLine("    private static readonly SubCommandEntry[] __allEntries = new SubCommandEntry[]");
        sb.AppendLine("    {");
        foreach (var m in subCmdMembers) {
            if (m.SubCommandInfo is not { } info) continue;
            sb.AppendLine($"        new(\"{GeneratorStringEscaper.EscapeString(m.Value)}\", \"{GeneratorStringEscaper.EscapeString(info.Description)}\", \"{GeneratorStringEscaper.EscapeString(info.Category)}\", {NullableString(info.Example)}, {(info.IsAlias ? "true" : "false")}, {NullableString(info.AliasOf)}, {(info.IsDeprecated ? "true" : "false")}),");
        }
        sb.AppendLine("    };");
        sb.AppendLine();

        // 生成 __byCommand 字典
        sb.AppendLine("    private static readonly FrozenDictionary<string, SubCommandEntry> __byCommand = __allEntries.ToFrozenDictionary(e => e.Command, StringComparer.OrdinalIgnoreCase);");
        sb.AppendLine();

        // 生成 SelfHelpCommands set — 标记了 SelfHelp = true 的子命令名集合
        var selfHelpValues = subCmdMembers.Where(m => m.SubCommandInfo is { SelfHelp: true }).Select(m => $"\"{GeneratorStringEscaper.EscapeString(m.Value)}\"").ToList();
        sb.AppendLine("    /// <summary>自行处理 --help 的子命令名集合 — 标记了 [SubCommandInfo(SelfHelp = true)] 的子命令, --help 时由子命令自身渲染帮助</summary>");
        sb.AppendLine($"    public static readonly FrozenSet<string> SelfHelpCommands = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, new string[] {{ {string.Join(", ", selfHelpValues)} }});");
        sb.AppendLine();
    }
    private static void EmitVisibilityAndCategories(StringBuilder sb) {
        // __IsVisible — 节点可见性判定（别名跟随主命令，因为别名不是独立节点）
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 节点可见性判定 — 别名跟随其主命令：别名不是独立节点，主命令被裁掉时别名也不该出现。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"e\">子命令条目。</param>");
        sb.AppendLine("    /// <param name=\"isEnabled\">节点门禁；<see langword=\"null\"/> 表示全开。</param>");
        sb.AppendLine("    /// <returns>可见返回 <see langword=\"true\"/>。</returns>");
        sb.AppendLine("    private static bool __IsVisible(SubCommandEntry e, Func<string, bool>? isEnabled)");
        sb.AppendLine("        => isEnabled is null || isEnabled(e.IsAlias ? (e.AliasOf ?? e.Command) : e.Command);");
        sb.AppendLine();

        // GetCategories 方法 — 列出所有分类及数量
        sb.AppendLine("    /// <summary>列出所有分类及命令数量 — jcc -h 的第一级展开</summary>");
        sb.AppendLine("    /// <param name=\"isEnabled\">节点门禁；<see langword=\"null\"/> 表示全开（历史行为）。</param>");
        sb.AppendLine("    /// <param name=\"hint\">可选页脚提示；<see langword=\"null\"/> 时使用命令帮助的默认提示。</param>");
        sb.AppendLine("    /// <returns>分类概览文本。</returns>");
        sb.AppendLine("    public static string GetCategories(Func<string, bool>? isEnabled = null, string? hint = null)");
        sb.AppendLine("    {");
        sb.AppendLine("        var sb = new System.Text.StringBuilder(256);");
        sb.AppendLine("        foreach (var cat in __allEntries.Where(e => !e.IsAlias && __IsVisible(e, isEnabled)).GroupBy(e => e.Category).OrderBy(g => g.Key))");
        sb.AppendLine("        {");
        sb.AppendLine("            sb.AppendLine($\"  {cat.Key} ({cat.Count()} 个)\");");
        sb.AppendLine("        }");
        sb.AppendLine("        sb.AppendLine();");
        sb.AppendLine("        sb.Append(hint ?? \"用 jcc -h <分类> 查看该分类下的命令, 或 jcc -h <命令名> 查看命令详情\");");
        sb.AppendLine("        return sb.ToString();");
        sb.AppendLine("    }");
        sb.AppendLine();
    }
    private static void EmitCategoryAndCommandMethods(StringBuilder sb) {
        // GetByCategory 方法 — 列出某分类下的所有命令
        sb.AppendLine("    /// <summary>列出指定分类下的所有命令 — jcc -h &lt;分类&gt; 的第二级展开</summary>");
        sb.AppendLine("    /// <param name=\"category\">分类名称。</param>");
        sb.AppendLine("    /// <param name=\"isEnabled\">节点门禁；<see langword=\"null\"/> 表示全开。</param>");
        sb.AppendLine("    /// <param name=\"hint\">可选页脚提示；<see langword=\"null\"/> 时使用命令帮助的默认提示。</param>");
        sb.AppendLine("    /// <returns>该分类下所有命令的格式化文本。</returns>");
        sb.AppendLine("    public static string GetByCategory(string category, Func<string, bool>? isEnabled = null, string? hint = null)");
        sb.AppendLine("    {");
        sb.AppendLine("        var sb = new System.Text.StringBuilder(512);");
        sb.AppendLine("        var entries = __allEntries.Where(e => !e.IsAlias && __IsVisible(e, isEnabled) && string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();");
        sb.AppendLine("        if (entries.Count == 0) return $\"未知分类: {category}\\n\\n可用分类:\\n{GetCategories(isEnabled, hint)}\";");
        sb.AppendLine("        sb.AppendLine($\"{category}:\");");
        sb.AppendLine("        sb.AppendLine();");
        sb.AppendLine("        foreach (var e in entries)");
        sb.AppendLine("        {");
        sb.AppendLine("            var dep = e.IsDeprecated ? \" [已废弃]\" : \"\";");
        sb.AppendLine("            sb.AppendLine($\"  {e.Command,-30} {e.Description}{dep}\");");
        sb.AppendLine("        }");
        sb.AppendLine("        sb.AppendLine();");
        sb.AppendLine("        sb.Append(hint ?? \"用 jcc -h <命令名> 查看命令详情\");");
        sb.AppendLine("        return sb.ToString();");
        sb.AppendLine("    }");
        sb.AppendLine();

        // GetByCommand 方法 — 显示某命令的详细帮助
        sb.AppendLine("    /// <summary>显示指定命令的详细帮助 — jcc -h &lt;命令名&gt; 的第二级展开</summary>");
        sb.AppendLine("    /// <param name=\"command\">命令名称。</param>");
        sb.AppendLine("    /// <param name=\"isEnabled\">节点门禁；<see langword=\"null\"/> 表示全开。</param>");
        sb.AppendLine("    /// <returns>命令详情的格式化文本。未启用的命令给出「未启用」而不是「未知」——两者处置方式完全不同。</returns>");
        sb.AppendLine("    public static string GetByCommand(string command, Func<string, bool>? isEnabled = null)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (!__byCommand.TryGetValue(command, out var entry))");
        sb.AppendLine("            return $\"未知命令: {command}\\n\\n可用分类:\\n{GetCategories(isEnabled)}\";");
        sb.AppendLine("        if (!__IsVisible(entry, isEnabled))");
        sb.AppendLine("            return $\"命令 '{entry.Command}' 未在当前 profile 启用（cli-commands 消费点未声明该节点）\\n\\n可用分类:\\n{GetCategories(isEnabled)}\";");
        sb.AppendLine("        var sb = new System.Text.StringBuilder(256);");
        sb.AppendLine("        sb.AppendLine($\"{entry.Command} — {entry.Description}\");");
        sb.AppendLine("        if (entry.IsDeprecated) sb.AppendLine(\"[已废弃]\");");
        sb.AppendLine("        if (entry.IsAlias && entry.AliasOf is not null) sb.AppendLine($\"别名 of: {entry.AliasOf}\");");
        sb.AppendLine("        if (entry.Example is not null)");
        sb.AppendLine("        {");
        sb.AppendLine("            sb.AppendLine();");
        sb.AppendLine("            sb.AppendLine(\"示例:\");");
        sb.AppendLine("            sb.AppendLine($\"  {entry.Example}\");");
        sb.AppendLine("        }");
        sb.AppendLine("        return sb.ToString();");
        sb.AppendLine("    }");
        sb.AppendLine();
    }
    private static void EmitHelpEntry(StringBuilder sb) {
        // GetHelp 方法 — 统一入口, 按 topic 分发
        sb.AppendLine("    /// <summary>统一帮助入口 — 按 topic 分发到不同级别</summary>");
        sb.AppendLine("    /// <param name=\"topic\">null/empty → 分类概览; 分类名 → 该分类命令列表; 命令名 → 命令详情。</param>");
        sb.AppendLine("    /// <param name=\"isEnabled\">节点门禁；<see langword=\"null\"/> 表示全开。</param>");
        sb.AppendLine("    /// <returns>对应级别的帮助文本。</returns>");
        sb.AppendLine("    public static string GetHelp(string? topic = null, Func<string, bool>? isEnabled = null)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (string.IsNullOrWhiteSpace(topic)) return GetCategories(isEnabled);");
        sb.AppendLine("        var topicTrimmed = topic.Trim();");
        sb.AppendLine("        // 分类判定也要用「过滤后」的集合：某分类的命令全被裁掉后，它既不该出现在概览里，");
        sb.AppendLine("        // 也不该继续被当成「已知分类」返回一张空表。");
        sb.AppendLine("        if (__allEntries.Any(e => string.Equals(e.Category, topicTrimmed, StringComparison.OrdinalIgnoreCase) && __IsVisible(e, isEnabled)))");
        sb.AppendLine("            return GetByCategory(topicTrimmed, isEnabled);");
        sb.AppendLine("        return GetByCommand(topicTrimmed, isEnabled);");
        sb.AppendLine("    }");

    }

    private static string NullableString(string? s) => s is null ? "null" : $"\"{GeneratorStringEscaper.EscapeString(s)}\"";


    private static string EscapeIdentifier(string s) {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) {
            if (char.IsLetterOrDigit(c) || c == '_')
                sb.Append(c);
            else
                sb.Append('_');
        }
        return sb.ToString();
    }

    private sealed class EnumInfo {
        public string FullyQualifiedName { get; }
        public string Name { get; }
        public string Namespace { get; }
        public ImmutableArray<EnumMemberInfo> Members { get; }
        public bool IsInternal { get; }

        public EnumInfo(string fullyQualifiedName, string name, string ns, ImmutableArray<EnumMemberInfo> members, bool isInternal) {
            FullyQualifiedName = fullyQualifiedName;
            Name = name;
            Namespace = ns;
            Members = members;
            IsInternal = isInternal;
        }
    }

    private sealed class EnumMemberInfo {
        public string Name { get; }
        public string Value { get; }
        public ImmutableArray<string> Aliases { get; }
        public SubCommandInfo? SubCommandInfo { get; }

        public EnumMemberInfo(string name, string value, ImmutableArray<string> aliases, SubCommandInfo? subCommandInfo = null) {
            Name = name;
            Value = value;
            Aliases = aliases;
            SubCommandInfo = subCommandInfo;
        }
    }

    private sealed class SubCommandInfo {
        public string Description { get; }
        public string Category { get; }
        public string? Example { get; }
        public bool IsAlias { get; }
        public string? AliasOf { get; }
        public bool IsDeprecated { get; }
        public bool SelfHelp { get; }

        public SubCommandInfo(string description, string category, string? example, bool isAlias, string? aliasOf, bool isDeprecated, bool selfHelp) {
            Description = description;
            Category = category;
            Example = example;
            IsAlias = isAlias;
            AliasOf = aliasOf;
            IsDeprecated = isDeprecated;
            SelfHelp = selfHelp;
        }
    }
}
