
namespace McpToolDispatch.Generator;

[Generator]
public sealed class McpToolDispatchGenerator : IIncrementalGenerator {
    private const string HandlerAttributeFullName = "JoinCode.Abstractions.Attributes.McpToolDispatchAttribute";
    private const string ToolAttributeFullName = "JoinCode.Abstractions.Attributes.McpToolAttribute";
    private const string ParamAttributeFullName = "JoinCode.Abstractions.Attributes.McpToolParameterAttribute";
    private const string OptionsAttributeFullName = "JoinCode.Abstractions.Attributes.McpToolOptionsAttribute";
    private const string WellKnownParamEnumFullName = "JoinCode.Abstractions.Utils.WellKnownParam";
    private const string ParamMetaAttrFullName = "JoinCode.Abstractions.Attributes.ParamMetaAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context) {
        var handlerTypes = context.CompilationProvider
            .Select(static (compilation, _) => {
                var assemblyName = compilation.AssemblyName ?? "Unknown";
                return assemblyName;
            })
            .Combine(context.CompilationProvider
            .SelectMany(static (compilation, _) => {
                var handlerAttr = compilation.GetTypeByMetadataName(HandlerAttributeFullName);
                var toolAttr = compilation.GetTypeByMetadataName(ToolAttributeFullName);
                var paramAttr = compilation.GetTypeByMetadataName(ParamAttributeFullName);
                var optionsAttr = compilation.GetTypeByMetadataName(OptionsAttributeFullName);
                var wellKnownParamEnum = compilation.GetTypeByMetadataName(WellKnownParamEnumFullName);
                var paramMetaAttr = compilation.GetTypeByMetadataName(ParamMetaAttrFullName);
                if (handlerAttr is null)
                    return ImmutableArray<HandlerInfo>.Empty;

                var results = new List<HandlerInfo>();
                var visited = new HashSet<string>(StringComparer.Ordinal);
                VisitNamespaces(compilation, compilation.GlobalNamespace, handlerAttr, toolAttr, paramAttr, optionsAttr, wellKnownParamEnum, paramMetaAttr, results, visited);
                return results.ToImmutableArray();
            })
            .Collect());

        context.RegisterSourceOutput(handlerTypes, static (ctx, pair) => {
            var assemblyName = pair.Left;
            var handlers = pair.Right;
            GenerateRegistrationCode(ctx, handlers, assemblyName);
        });
    }

    private static void VisitNamespaces(
        Compilation compilation,
        INamespaceSymbol namespaceSymbol,
        INamedTypeSymbol handlerAttr,
        INamedTypeSymbol? toolAttr,
        INamedTypeSymbol? paramAttr,
        INamedTypeSymbol? optionsAttr,
        INamedTypeSymbol? wellKnownParamEnum,
        INamedTypeSymbol? paramMetaAttr,
        List<HandlerInfo> results,
        HashSet<string> visited) {
        foreach (var member in namespaceSymbol.GetMembers()) {
            if (member is INamespaceSymbol childNamespace)
                VisitNamespaces(compilation, childNamespace, handlerAttr, toolAttr, paramAttr, optionsAttr, wellKnownParamEnum, paramMetaAttr, results, visited);
            else if (member is INamedTypeSymbol typeSymbol) {
                var attribute = typeSymbol.GetAttributes()
                    .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, handlerAttr));
                if (attribute is not null) {
                    var fullyQualifiedName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    if (!visited.Add(fullyQualifiedName))
                        continue;

                    var displayName = attribute.ConstructorArguments.FirstOrDefault().Value as string ?? typeSymbol.Name;
                    var optional = false;
                    // 默认 mcp（修复：默认 system 致全部工具全量 schema 466KB 巨型请求被超时撞断 —
                    // 两阶段工具加载：核心工具须显式 [McpToolDispatch(Kind = ToolKind.System)]，
                    // 对齐基准 Claude Code 核心工具集 Read/Write/Edit/Grep/Glob/Bash/Task）
                    var kind = "mcp";
                    string? groupName = null;
                    foreach (var namedArg in attribute.NamedArguments) {
                        if (namedArg.Key == "Optional" && namedArg.Value.Value is bool b)
                            optional = b;
                        else if (namedArg.Key == "CategoryEnum" && namedArg.Value.Value is int enumValue) {
                            var resolved = TryResolveEnumValue(compilation, enumValue);
                            if (resolved is not null)
                                displayName = resolved;
                        } else if (namedArg.Key == "Kind" && namedArg.Value.Value is int kindValue) {
                            kind = TryResolveToolKindValue(compilation, kindValue) ?? "mcp";
                        } else if (namedArg.Key == "GroupName" && namedArg.Value.Value is string gn) {
                            groupName = gn;
                        }
                    }

                    var tools = new List<ToolMethodInfo>();
                    if (toolAttr is not null) {
                        foreach (var method in typeSymbol.GetMembers().OfType<IMethodSymbol>()) {
                            var toolAttribute = method.GetAttributes()
                                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, toolAttr));
                            if (toolAttribute is not null) {
                                var toolName = toolAttribute.ConstructorArguments.ElementAtOrDefault(0).Value as string ?? method.Name;
                                var toolDescription = toolAttribute.ConstructorArguments.ElementAtOrDefault(1).Value as string ?? method.Name;
                                var hasExplicitCategory = toolAttribute.ConstructorArguments.Length > 2;
                                var toolCategory = hasExplicitCategory
                                    ? (toolAttribute.ConstructorArguments.ElementAtOrDefault(2).Value as string ?? "other")
                                    : null;

                                var concurrencySafe = false;
                                var toolKind = (string?)null;
                                var toolGroupName = (string?)null;
                                foreach (var named in toolAttribute.NamedArguments) {
                                    if (named.Key == "ConcurrencySafe" && named.Value.Value is bool cs)
                                        concurrencySafe = cs;
                                    else if (named.Key == "Kind" && named.Value.Value is int tkValue && tkValue >= 0)
                                        toolKind = TryResolveToolKindValue(compilation, tkValue);
                                    else if (named.Key == "GroupName" && named.Value.Value is string tgn)
                                        toolGroupName = tgn;
                                }

                                var parameters = new List<ParamInfo>();
                                var optionsTypeNames = new Dictionary<string, string>();
                                var hasProgressCallback = false;
                                foreach (var param in method.Parameters) {
                                    var paramTypeName = param.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                                    if (IsCancellationToken(paramTypeName))
                                        continue;
                                    // 跳过 ToolProgressCallback? 参数 — 对齐 TS onProgress，由生成器自动传递
                                    if (IsToolProgressCallback(paramTypeName)) {
                                        hasProgressCallback = true;
                                        continue;
                                    }

                                    // 检测 [McpToolOptions] 参数 — 展开其属性为工具参数
                                    var optionsAttrInstance = optionsAttr is not null
                                        ? param.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, optionsAttr))
                                        : null;

                                    if (optionsAttrInstance is not null && param.Type is INamedTypeSymbol optionsType) {
                                        var optionsParamName = param.Name ?? "options";
                                        optionsTypeNames[optionsParamName] = paramTypeName;

                                        foreach (var property in optionsType.GetMembers().OfType<IPropertySymbol>()) {
                                            var propAttrInstance = property.GetAttributes()
                                                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, paramAttr));

                                            if (propAttrInstance is null)
                                                continue;

                                            var propDesc = propAttrInstance.ConstructorArguments.ElementAtOrDefault(0).Value as string ?? property.Name;
                                            var propRequired = true;
                                            var propDefault = (string?)null;
                                            var propEnum = (string[]?)null;

                                            var propWellKnownMeta = TryGetWellKnownParamMeta(wellKnownParamEnum, paramMetaAttr, propAttrInstance);
                                            if (propWellKnownMeta is { } wkMeta) {
                                                propDesc = wkMeta.Description;
                                                propRequired = wkMeta.Required;
                                                if (wkMeta.DefaultValue is not null)
                                                    propDefault = wkMeta.DefaultValue;
                                            }

                                            foreach (var named in propAttrInstance.NamedArguments) {
                                                if (named.Key == "Required" && named.Value.Value is bool r)
                                                    propRequired = r;
                                                else if (named.Key == "DefaultValue" && named.Value.Value is string dv)
                                                    propDefault = dv;
                                                else if (named.Key == "EnumValues" && named.Value.Values.Length > 0)
                                                    propEnum = named.Value.Values.Select(v => v.Value as string ?? "").ToArray();
                                            }

                                            var propTypeName = property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                                            var propJsonType = MapTypeToJsonType(property.Type);
                                            var propIsNullable = propTypeName.EndsWith("?") || propTypeName.StartsWith("System.Nullable<") || property.Type.NullableAnnotation == NullableAnnotation.Annotated;
                                            parameters.Add(new ParamInfo(
                                                property.Name,
                                                propTypeName,
                                                propJsonType,
                                                propDesc,
                                                propRequired,
                                                propIsNullable,
                                                false,
                                                propDefault,
                                                propEnum,
                                                optionsParamName));
                                        }
                                        continue;
                                    }

                                    var paramAttrInstance = param.GetAttributes()
                                        .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, paramAttr));

                                    var paramDesc = paramAttrInstance?.ConstructorArguments.ElementAtOrDefault(0).Value as string ?? param.Name ?? "";
                                    var paramRequired = true;
                                    var paramDefault = (string?)null;
                                    var paramEnum = (string[]?)null;
                                    var paramAliases = (string[]?)null;

                                    if (paramAttrInstance is not null) {
                                        var paramWellKnownMeta = TryGetWellKnownParamMeta(wellKnownParamEnum, paramMetaAttr, paramAttrInstance);
                                        if (paramWellKnownMeta is { } wkMeta) {
                                            paramDesc = wkMeta.Description;
                                            paramRequired = wkMeta.Required;
                                            if (wkMeta.DefaultValue is not null)
                                                paramDefault = wkMeta.DefaultValue;
                                        }

                                        foreach (var named in paramAttrInstance.NamedArguments) {
                                            if (named.Key == "Required" && named.Value.Value is bool r)
                                                paramRequired = r;
                                            else if (named.Key == "DefaultValue" && named.Value.Value is string dv)
                                                paramDefault = dv;
                                            else if (named.Key == "EnumValues" && named.Value.Values.Length > 0)
                                                paramEnum = named.Value.Values.Select(v => v.Value as string ?? "").ToArray();
                                            else if (named.Key == "Aliases" && named.Value.Values.Length > 0)
                                                paramAliases = named.Value.Values.Select(v => v.Value as string ?? "").Where(a => !string.IsNullOrEmpty(a)).ToArray();
                                        }
                                    }

                                    if (param.HasExplicitDefaultValue) {
                                        paramRequired = false;
                                        if (paramDefault is null && param.ExplicitDefaultValue is not null)
                                            paramDefault = param.ExplicitDefaultValue.ToString();
                                    }

                                    var jsonType = MapTypeToJsonType(param.Type);
                                    var isNullable = paramTypeName.EndsWith("?") || paramTypeName.StartsWith("System.Nullable<") || param.Type.NullableAnnotation == NullableAnnotation.Annotated;
                                    parameters.Add(new ParamInfo(
                                        param.Name ?? $"arg{parameters.Count}",
                                        paramTypeName,
                                        jsonType,
                                        paramDesc,
                                        paramRequired,
                                        isNullable,
                                        param.HasExplicitDefaultValue,
                                        paramDefault,
                                        paramEnum,
                                        null,
                                        paramAliases));
                                }

                                var returnTypeName = method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                                tools.Add(new ToolMethodInfo(toolName, toolDescription, toolCategory, method.Name, parameters, returnTypeName, optionsTypeNames, hasProgressCallback, concurrencySafe, toolKind, toolGroupName));
                            }
                        }
                    }

                    results.Add(new HandlerInfo(
                        typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        typeSymbol.Name,
                        displayName,
                        optional,
                        kind,
                        groupName,
                        DetectTimeoutPolicy(typeSymbol, compilation),
                        tools));
                }
            }
        }
    }

    private static bool IsCancellationToken(string typeName)
        => typeName == "System.Threading.CancellationToken"
        || typeName == "global::System.Threading.CancellationToken";

    /// <summary>
    /// 从 [McpToolParameter] 特性实例中检测 WellKnownParam 枚举值，
    /// 查找对应的 [ParamMeta] 描述/必填/默认值。
    /// </summary>
    private static (string Description, bool Required, string? DefaultValue)? TryGetWellKnownParamMeta(
        INamedTypeSymbol? wellKnownParamEnum,
        INamedTypeSymbol? paramMetaAttr,
        AttributeData paramAttrInstance) {
        if (wellKnownParamEnum is null || paramMetaAttr is null)
            return null;

        int? enumValue = null;

        if (paramAttrInstance.ConstructorArguments.Length > 0) {
            var arg = paramAttrInstance.ConstructorArguments[0];
            if (arg.Type is not null && SymbolEqualityComparer.Default.Equals(arg.Type, wellKnownParamEnum) && arg.Value is int ev)
                enumValue = ev;
        }

        if (enumValue is null) {
            foreach (var named in paramAttrInstance.NamedArguments) {
                if (named.Key == "WellKnown" && named.Value.Type is not null && SymbolEqualityComparer.Default.Equals(named.Value.Type, wellKnownParamEnum) && named.Value.Value is int ev2) {
                    enumValue = ev2;
                    break;
                }
            }
        }

        if (enumValue is not int targetValue)
            return null;

        foreach (var member in wellKnownParamEnum.GetMembers()) {
            if (member is not IFieldSymbol field || !field.HasConstantValue)
                continue;
            if ((int)field.ConstantValue != targetValue)
                continue;

            var metaAttr = field.GetAttributes()
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, paramMetaAttr));
            if (metaAttr is null || metaAttr.ConstructorArguments.Length == 0)
                return null;

            var desc = metaAttr.ConstructorArguments[0].Value as string;
            if (desc is null)
                return null;

            var required = true;
            string? defaultValue = null;
            foreach (var named in metaAttr.NamedArguments) {
                if (named.Key == "Required" && named.Value.Value is bool r)
                    required = r;
                else if (named.Key == "DefaultValue" && named.Value.Value is string dv)
                    defaultValue = dv;
            }
            return (desc, required, defaultValue);
        }
        return null;
    }

    /// <summary>
    /// 检测工具处理组的超时策略 — 遍历基类链查找 OneShotCommandGroup / LongRunningGroup
    /// 用 SymbolEqualityComparer 做类型符号比较，避免字符串名称误匹配
    /// 返回值须与 ToolTimeoutPolicy 静态字段名一致（生成代码中引用 ToolTimeoutPolicy.XXX）
    /// </summary>
    private static string DetectTimeoutPolicy(INamedTypeSymbol typeSymbol, Compilation compilation) {
        var oneShotSymbol = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Tools.OneShotCommandGroup");
        var longRunningSymbol = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Tools.LongRunningGroup");

        var baseType = typeSymbol.BaseType;
        while (baseType is not null) {
            if (SymbolEqualityComparer.Default.Equals(baseType, oneShotSymbol))
                return "AbsoluteThreeMinutes";
            if (SymbolEqualityComparer.Default.Equals(baseType, longRunningSymbol))
                return "None";
            baseType = baseType.BaseType;
        }
        return "None";
    }

    /// <summary>
    /// 检测是否为 ToolProgressCallback? 类型 — 对齐 TS onProgress 参数
    /// </summary>
    private static bool IsToolProgressCallback(string typeName)
        => typeName == "JoinCode.Abstractions.Tools.ToolProgressCallback"
        || typeName == "global::JoinCode.Abstractions.Tools.ToolProgressCallback"
        || typeName == "JoinCode.Abstractions.Tools.ToolProgressCallback?"
        || typeName == "global::JoinCode.Abstractions.Tools.ToolProgressCallback?";

    private static bool IsArrayType(string typeName, out string elementType) {
        // 匹配 string[], string[]?, global::System.String[], global::System.String[]?
        if (typeName.EndsWith("[]") || typeName.EndsWith("[]?")) {
            var baseName = typeName.EndsWith("[]?")
                ? typeName.Substring(0, typeName.Length - 3)
                : typeName.Substring(0, typeName.Length - 2);
            elementType = baseName;
            return true;
        }
        // 匹配 List<T>, List<T>?, IList<T>, IEnumerable<T>, IReadOnlyList<T> 等泛型集合
        var listElement = ExtractListElementType(typeName);
        if (listElement != null) {
            elementType = listElement;
            return true;
        }
        elementType = "";
        return false;
    }

    /// <summary>
    /// 从 List&lt;T&gt;/IList&lt;T&gt;/IEnumerable&lt;T&gt; 等类型名中提取元素类型 T。
    /// 返回 null 表示不是泛型集合类型。
    /// </summary>
    private static string? ExtractListElementType(string typeName) {
        // 去除 nullable 后缀
        var baseName = typeName.EndsWith("?") ? typeName.Substring(0, typeName.Length - 1) : typeName;

        // 检查是否是 List<T>/IList<T>/IEnumerable<T>/IReadOnlyList<T>/ICollection<T> 等
        var listTypePrefixes = new[]
        {
            "System.Collections.Generic.List<",
            "global::System.Collections.Generic.List<",
            "System.Collections.Generic.IList<",
            "global::System.Collections.Generic.IList<",
            "System.Collections.Generic.IEnumerable<",
            "global::System.Collections.Generic.IEnumerable<",
            "System.Collections.Generic.IReadOnlyList<",
            "global::System.Collections.Generic.IReadOnlyList<",
            "System.Collections.Generic.ICollection<",
            "global::System.Collections.Generic.ICollection<",
            "System.Collections.Generic.IReadOnlyCollection<",
            "global::System.Collections.Generic.IReadOnlyCollection<",
        };

        foreach (var prefix in listTypePrefixes) {
            if (baseName.StartsWith(prefix, StringComparison.Ordinal)) {
                // 提取 <T> 中的 T
                var innerStart = prefix.Length;
                if (innerStart < baseName.Length && baseName.EndsWith(">")) {
                    return baseName.Substring(innerStart, baseName.Length - innerStart - 1);
                }
            }
        }
        return null;
    }

    private static string GetSimpleTypeName(string typeName) {
        // 将 global::System.String → string, global::System.Int32 → int 等
        return typeName switch {
            "global::System.String" or "global::System.String?" => typeName.EndsWith("?") ? "string?" : "string",
            "global::System.Int32" or "global::System.Int32?" => typeName.EndsWith("?") ? "int?" : "int",
            "global::System.Int64" or "global::System.Int64?" => typeName.EndsWith("?") ? "long?" : "long",
            "global::System.Int16" or "global::System.Int16?" => typeName.EndsWith("?") ? "short?" : "short",
            "global::System.Byte" or "global::System.Byte?" => typeName.EndsWith("?") ? "byte?" : "byte",
            "global::System.Double" or "global::System.Double?" => typeName.EndsWith("?") ? "double?" : "double",
            "global::System.Single" or "global::System.Single?" => typeName.EndsWith("?") ? "float?" : "float",
            "global::System.Decimal" or "global::System.Decimal?" => typeName.EndsWith("?") ? "decimal?" : "decimal",
            "global::System.Boolean" or "global::System.Boolean?" => typeName.EndsWith("?") ? "bool?" : "bool",
            _ => typeName
        };
    }

    private static string MapTypeToJsonType(ITypeSymbol type) {
        var typeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var simplified = GetSimpleTypeName(typeName);

        if (simplified == "string" || simplified == "string?")
            return "string";
        if (simplified == "int" || simplified == "long" || simplified == "short" || simplified == "byte"
            || simplified == "int?" || simplified == "long?" || simplified == "short?" || simplified == "byte?")
            return "integer";
        if (simplified == "double" || simplified == "float" || simplified == "decimal"
            || simplified == "double?" || simplified == "float?" || simplified == "decimal?")
            return "number";
        if (simplified == "bool" || simplified == "bool?")
            return "boolean";
        if (IsArrayType(typeName, out var elementType)) {
            var simplifiedElement = GetSimpleTypeName(elementType);
            if (simplifiedElement == "string" || simplifiedElement == "string?")
                return "array:string";
            if (simplifiedElement == "int" || simplifiedElement == "long")
                return "array:integer";
            if (simplifiedElement == "double" || simplifiedElement == "float")
                return "array:number";
            if (simplifiedElement == "bool")
                return "array:boolean";
            if (IsDictionaryOfJsonElement(elementType))
                return "array:object";
            return "array:object";
        }

        return "string";
    }

    /// <summary>参数查找键链：显式别名（如 Grep 短旗标 "-B"）→ snake_case（规范名）→ camelCase（TS 基准模型习惯）。
    /// TASK071 工具参数兼容 — 单点消除"模型按 ClaudeCode 习惯传参被静默丢弃"。</summary>
    private static string BuildLookupExpr(ParamInfo param, string tempVar) {
        var keys = new List<string>();
        if (param.Aliases is { Length: > 0 } aliases) {
            keys.AddRange(aliases);
        }

        var snake = ToSnakeCase(param.Name);
        keys.Add(snake);
        var camel = ToCamelCase(param.Name);
        if (camel != snake) {
            keys.Add(camel);
        }

        var parts = new List<string>();
        for (var i = 0; i < keys.Count; i++) {
            parts.Add(i == 0
                ? "args.TryGetValue(\"" + EscapeString(keys[i]) + "\", out var " + tempVar + ")"
                : "args.TryGetValue(\"" + EscapeString(keys[i]) + "\", out " + tempVar + ")");
        }

        return string.Join(" || ", parts);
    }

    private static string ToCamelCase(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);

    private static string GenerateArgExtractor(ParamInfo param) {
        var name = param.Name;
        var typeName = param.TypeName;
        var snakeName = ToSnakeCase(name);
        var simplified = GetSimpleTypeName(typeName);

        // 处理数组/集合类型
        if (IsArrayType(typeName, out var elementType)) {
            var simplifiedElement = GetSimpleTypeName(elementType);
            var isDictElement = IsDictionaryOfJsonElement(elementType);
            var isListType = typeName.Contains("List<") || typeName.Contains("IList<") || typeName.Contains("IEnumerable<") || typeName.Contains("IReadOnlyList<") || typeName.Contains("ICollection<") || typeName.Contains("IReadOnlyCollection<");
            var isSimpleElement = simplifiedElement is "string" or "string?" or "int" or "int?" or "long" or "long?" or "double" or "double?" or "float" or "float?" or "bool" or "bool?";
            var elementExtractor = simplifiedElement switch {
                "string" or "string?" => $"{JsonElementToStringExpr("e")} ?? \"\"",
                "int" or "int?" => "e.GetInt32()",
                "long" or "long?" => "e.GetInt64()",
                "double" or "double?" => "e.GetDouble()",
                "float" or "float?" => "e.GetSingle()",
                "bool" or "bool?" => "e.GetBoolean()",
                _ => isDictElement
                    ? "e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value)"
                    : isSimpleElement
                        ? $"{JsonElementToStringExpr("e")} ?? \"\""
                        : $"({elementType.TrimEnd('?')})System.Text.Json.JsonSerializer.Deserialize(e.GetRawText(), typeof({elementType.TrimEnd('?')}), JoinCode.Abstractions.Models.McpToolJsonContext.Default)!"
            };
            var collectionMethod = isListType ? "ToList()" : "ToArray()";
            var emptyDefault = isListType
                ? $"new System.Collections.Generic.List<{GetSimpleTypeName(elementType).TrimEnd('?')}>()"
                : $"Array.Empty<{GetSimpleTypeName(elementType).TrimEnd('?')}>()";
            var nullableSuffix = param.IsNullable ? "null" : emptyDefault;
            return $"{BuildLookupExpr(param, "__" + name + "El")} && __{name}El.ValueKind == System.Text.Json.JsonValueKind.Array ? __{name}El.EnumerateArray().Select(e => {elementExtractor}).{collectionMethod} : {nullableSuffix}";
        }

        // 处理 Dictionary<string, JsonElement> 类型（非数组元素）
        if (IsDictionaryOfJsonElement(typeName)) {
            if (param.IsNullable || !param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} && __{name}El.ValueKind == System.Text.Json.JsonValueKind.Object ? __{name}El.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()) : null";
            return $"{BuildLookupExpr(param, "__" + name + "El")} && __{name}El.ValueKind == System.Text.Json.JsonValueKind.Object ? __{name}El.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()) : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }

        // 使用简化类型名匹配，结合 IsNullable 判断
        var isNullableType = simplified.EndsWith("?") || param.IsNullable;
        var baseType = simplified.EndsWith("?") ? simplified.Substring(0, simplified.Length - 1) : simplified;

        if (baseType == "string") {
            var elExpr = JsonElementToStringExpr($"__{name}El");
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} ?? \"{EscapeString(param.DefaultValue)}\" : \"{EscapeString(param.DefaultValue)}\"";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} ?? \"\" : \"\"";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} ?? \"\" : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "int") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (int?)__{name}El.GetInt32() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt32() : {param.DefaultValue}";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt32() : 0";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt32() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "long") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (long?)__{name}El.GetInt64() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt64() : {param.DefaultValue}L";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt64() : 0L";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt64() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "double") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (double?)__{name}El.GetDouble() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetDouble() : {param.DefaultValue}";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetDouble() : 0.0";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetDouble() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "float") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (float?)__{name}El.GetSingle() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetSingle() : {param.DefaultValue}f";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetSingle() : 0.0f";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetSingle() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "bool") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (bool?)__{name}El.GetBoolean() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetBoolean() : {param.DefaultValue.ToLowerInvariant()}";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetBoolean() : false";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetBoolean() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }

        // 可选参数有默认值时，不传则用默认值
        if (param.HasDefaultValue)
            return $"default({typeName})";

        // 非必需参数不传时返回默认值而非抛异常
        if (!param.Required)
            return $"default({typeName})";

        return $"{BuildLookupExpr(param, "__" + name + "El")} ? {JsonElementToStringExpr($"__{name}El")} ?? \"\" : \"\"";
    }

    /// <summary>
    /// 生成 JsonElement → string? 转换表达式，处理所有 ValueKind（String/True/False/Number/Null/Object/Array）。
    /// 对齐 McpCommand.ParseValueToJsonElement — "true" 传入时 JsonElement.ValueKind==True，GetString() 会抛异常。
    /// </summary>
    private static string JsonElementToStringExpr(string varName)
        => $"({varName}.ValueKind == System.Text.Json.JsonValueKind.String ? {varName}.GetString() : {varName}.ValueKind == System.Text.Json.JsonValueKind.Null ? null : {varName}.GetRawText())";

    /// <summary>
    /// 判断类型名是否为 Dictionary&lt;string, JsonElement&gt;
    /// </summary>
    private static bool IsDictionaryOfJsonElement(string typeName)
        => typeName.Contains("Dictionary") && typeName.Contains("JsonElement");

    private static string ToSnakeCase(string name) {
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++) {
            var c = name[i];
            if (char.IsUpper(c) && i > 0)
                sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static void GenerateRegistrationCode(SourceProductionContext context, ImmutableArray<HandlerInfo> handlers, string assemblyName) {
        var validHandlers = handlers.OrderBy(h => h.DisplayName).ToList();

        if (validHandlers.Count == 0)
            return;

        var suffix = SanitizeAssemblyName(assemblyName);
        var className = $"GeneratedToolHandlerRegistration_{suffix}";
        var fileName = $"GeneratedToolHandlerRegistration_{suffix}.g.cs";

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Concurrent;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Linq;");
        sb.AppendLine("using System.Threading;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine("using Microsoft.Extensions.DependencyInjection;");
        sb.AppendLine("using Microsoft.Extensions.Logging;");
        sb.AppendLine("using JoinCode.Abstractions.Mcp.Registry;");
        sb.AppendLine("using JoinCode.Abstractions.Tools;");
        sb.AppendLine("using JoinCode.Abstractions.Utils.Diagnostics;");
        sb.AppendLine();
        sb.AppendLine("namespace McpToolDispatch;");
        sb.AppendLine();
        sb.AppendLine($"internal static partial class {className}");
        sb.AppendLine("{");

        GenerateAddSingletonsMethod(sb, validHandlers);
        sb.AppendLine();
        GenerateRegisterAllMethod(sb, validHandlers);
        sb.AppendLine();
        GeneratePerHandlerRegisterMethods(sb, validHandlers);
        sb.AppendLine();
        GenerateToolCategoriesMethod(sb, validHandlers);
        sb.AppendLine();
        GenerateVisibleToolCategoriesMethod(sb, validHandlers);
        sb.AppendLine();
        GenerateConcurrencyCacheMethod(sb, validHandlers);

        sb.AppendLine("}");

        context.AddSource(fileName, SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static string SanitizeAssemblyName(string assemblyName) {
        var sb = new StringBuilder(assemblyName.Length);
        foreach (var c in assemblyName) {
            if (char.IsLetterOrDigit(c))
                sb.Append(c);
            else if (c == '.' || c == '-' || c == '_')
                sb.Append('_');
        }
        return sb.ToString();
    }

    private static void GenerateAddSingletonsMethod(StringBuilder sb, List<HandlerInfo> handlers) {
        sb.AppendLine("    internal static IServiceCollection AddMcpToolDispatchSingletons(this IServiceCollection services)");
        sb.AppendLine("    {");

        foreach (var handler in handlers) {
            sb.AppendLine($"        services.AddSingleton<{handler.FullyQualifiedName}>();");
        }

        sb.AppendLine("        return services;");
        sb.AppendLine("    }");
    }

    private static void GenerateRegisterAllMethod(StringBuilder sb, List<HandlerInfo> handlers) {
        const int BatchCount = 16;
        var batchSize = (handlers.Count + BatchCount - 1) / BatchCount;

        sb.AppendLine($"    public static async Task<IMcpToolRegistry> RegisterAllMcpToolDispatchAsync(");
        sb.AppendLine("        this IMcpToolRegistry registry,");
        sb.AppendLine("        IServiceProvider serviceProvider,");
        sb.AppendLine("        CancellationToken cancellationToken = default,");
        sb.AppendLine("        Func<string, bool>? toolFilter = null)");
        sb.AppendLine("    {");
        sb.AppendLine("        var logger = serviceProvider.GetService<ILogger<IMcpToolRegistry>>();");
        sb.AppendLine("        var sw0 = PerfTimer.Start(\"  GetCount(初始)\");");
        sb.AppendLine("        var initialCount = await registry.GetCountAsync(cancellationToken);");
        sb.AppendLine("        sw0?.Stop();");
        sb.AppendLine();
        sb.AppendLine("        // 16 批并行收集 IToolHandler（DI 解析 + schema 构造并行，无锁竞争）");
        sb.AppendLine("        var allHandlers = new ConcurrentBag<IToolHandler>();");
        sb.AppendLine("        var sw1 = PerfTimer.Start(\"  DI解析+WhenAll\");");
        sb.AppendLine("        var batchTasks = new Task[]");
        sb.AppendLine("        {");

        for (var i = 0; i < BatchCount && i * batchSize < handlers.Count; i++) {
            sb.AppendLine($"            BatchRegister{i}Async(allHandlers, serviceProvider, logger, cancellationToken, toolFilter),");
        }

        sb.AppendLine("        };");
        sb.AppendLine("        await Task.WhenAll(batchTasks).ConfigureAwait(false);");
        sb.AppendLine("        sw1?.Stop();");
        sb.AppendLine("        PerfTimer.Mark($\"  DI解析+WhenAll: {allHandlers.Count} handlers\");");
        sb.AppendLine();
        sb.AppendLine("        // 过滤工具 — toolFilter 非 null 时只保留匹配的工具（如 SkipChatServices 只注册 gh_*）");
        sb.AppendLine("        var handlersToRegister = toolFilter is not null");
        sb.AppendLine("            ? allHandlers.Where(h => toolFilter(h.Name)).ToList()");
        sb.AppendLine("            : allHandlers.ToList();");
        sb.AppendLine("        PerfTimer.Mark($\"  过滤后: {handlersToRegister.Count} 个工具\");");
        sb.AppendLine();
        sb.AppendLine("        // 单次批量注册 — 消除 N 次锁获取与 async 状态机开销");
        sb.AppendLine("        var sw2 = PerfTimer.Start(\"  注册(Batch)\");");
        sb.AppendLine("        await registry.RegisterToolsBatchAsync(handlersToRegister, cancellationToken).ConfigureAwait(false);");
        sb.AppendLine("        sw2?.Stop();");
        sb.AppendLine();
        sb.AppendLine("        var sw3 = PerfTimer.Start(\"  GetCount(最终)\");");
        sb.AppendLine("        var finalCount = await registry.GetCountAsync(cancellationToken);");
        sb.AppendLine("        sw3?.Stop();");
        sb.AppendLine("        var totalRegistered = finalCount - initialCount;");
        sb.AppendLine("        logger?.LogInformation(\"MCP Tool Handlers 注册完成，共 {TotalCount} 个工具\", totalRegistered);");
        sb.AppendLine();
        sb.AppendLine("        return registry;");
        sb.AppendLine("    }");

        for (var i = 0; i < BatchCount && i * batchSize < handlers.Count; i++) {
            var start = i * batchSize;
            var end = Math.Min(start + batchSize, handlers.Count);

            sb.AppendLine();
            sb.AppendLine($"    private static async Task BatchRegister{i}Async(");
            sb.AppendLine("        ConcurrentBag<IToolHandler> handlers,");
            sb.AppendLine("        IServiceProvider serviceProvider,");
            sb.AppendLine("        ILogger<IMcpToolRegistry>? logger,");
            sb.AppendLine("        CancellationToken cancellationToken,");
            sb.AppendLine("        Func<string, bool>? toolFilter)");
            sb.AppendLine("    {");

            for (var j = start; j < end; j++) {
                var handler = handlers[j];
                var optionalArg = handler.Optional ? "true" : "false";
                var toolNames = handler.Tools.Select(t => t.Name).ToList();
                if (toolNames.Count > 0) {
                    var filterChecks = string.Join(" || ", toolNames.Select(n => $"toolFilter(\"{n}\")"));
                    sb.AppendLine($"        if (toolFilter is null || {filterChecks})");
                    sb.AppendLine($"            await Register{handler.TypeName}ToolsAsync(handlers, serviceProvider, logger, cancellationToken, {optionalArg}).ConfigureAwait(false);");
                } else {
                    sb.AppendLine($"        await Register{handler.TypeName}ToolsAsync(handlers, serviceProvider, logger, cancellationToken, {optionalArg}).ConfigureAwait(false);");
                }
            }

            sb.AppendLine("    }");
        }
    }

    private static void GeneratePerHandlerRegisterMethods(StringBuilder sb, List<HandlerInfo> handlers) {
        foreach (var handler in handlers) {
            GenerateSingleHandlerMethod(sb, handler);
            sb.AppendLine();
        }
    }

    private static void GenerateSingleHandlerMethod(StringBuilder sb, HandlerInfo handler) {
        sb.AppendLine($"    private static async Task Register{handler.TypeName}ToolsAsync(");
        sb.AppendLine("        ConcurrentBag<IToolHandler> handlers,");
        sb.AppendLine("        IServiceProvider serviceProvider,");
        sb.AppendLine("        ILogger<IMcpToolRegistry>? logger,");
        sb.AppendLine("        CancellationToken cancellationToken,");
        sb.AppendLine("        bool optional)");
        sb.AppendLine("    {");
        sb.AppendLine("        // 宿主已在关闭时不再尝试解析 —— 插件加载是后台跑的，进程退出时");
        sb.AppendLine("        // 这一步与宿主 Dispose 赛跑，赛输就会拿到 ObjectDisposedException，");
        sb.AppendLine("        // 既白跑一遍 DI，又容易被误读成「配置缺失」（TASK090）");
        sb.AppendLine("        if (cancellationToken.IsCancellationRequested)");
        sb.AppendLine("            return;");
        sb.AppendLine();

        // handler 实例的解析策略：
        //   optional → 仍急切解析：注册期必须知道「服务在不在」才能决定是否对外宣告该工具。
        //   其余      → 懒解析：启动路径只登记描述符，handler 及其依赖链推迟到工具真正被调用。
        //
        // 为什么必须用 object + 局部函数，而不是直接写 `T? handler;`：
        //   JIT 编译一个方法时，会解析其方法体里出现的全部类型令牌。只要该方法体内出现 handler 类型
        //   （局部变量声明、泛型实参、强转都算），该类型所在程序集就会在**注册期**被加载，紧接着
        //   CLR 还要解析它的整条构造函数依赖链 —— 373 个 handler 全量实例化实测占启动 568ms，
        //   冷态下还要叠加每个程序集的首次读盘与 JIT。
        //   把类型引用关进局部函数（首次调用才 JIT）后，注册方法体里只剩 object/IServiceProvider，
        //   启动时不再触发这 373 次加载。
        if (handler.Optional) {
            sb.AppendLine($"        {handler.FullyQualifiedName}? handler;");
            sb.AppendLine("        try");
            sb.AppendLine("        {");
            sb.AppendLine($"            handler = serviceProvider.GetService<{handler.FullyQualifiedName}>();");
            sb.AppendLine("        }");
            sb.AppendLine("        catch (InvalidOperationException __ex)");
            sb.AppendLine("        {");
            sb.AppendLine("            // ObjectDisposedException : InvalidOperationException —— 退出竞态，不是缺依赖。");
            sb.AppendLine("            // 把两者混在一起报「依赖服务未注册」，用户会拿着一堆假故障去查配置（真机实测 45 组噪音）。");
            sb.AppendLine("            if (__ex is ObjectDisposedException || cancellationToken.IsCancellationRequested)");
            sb.AppendLine("            {");
            sb.AppendLine($"                logger?.LogDebug(\"  ⊙ {handler.DisplayName}: 宿主已开始关闭，跳过注册\");");
            sb.AppendLine("                return;");
            sb.AppendLine("            }");
            sb.AppendLine();
            sb.AppendLine("            logger?.LogDebug(\"  ⊙ " + EscapeString(handler.DisplayName) + ": 依赖服务未注册，已跳过\");");
            sb.AppendLine("            return;");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        if (handler == null)");
            sb.AppendLine("        {");
            sb.AppendLine($"            logger?.LogDebug(\"  \u25CB {handler.DisplayName}: 服务未注册，已跳过\");");
            sb.AppendLine("            return;");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine();

            foreach (var tool in handler.Tools) {
                GenerateToolRegistration(sb, handler, tool, "handler");
            }
        } else {
            sb.AppendLine("        // 懒解析：注册期只登记描述符；handler 类型引用被关在 Lazy 工厂里，首次调用才 JIT。");
            sb.AppendLine("        // Lazy（ExecutionAndPublication）保证并发工具调用只解析一次，不会因竞态造出两个实例。");
            sb.AppendLine($"        var __handler = new Lazy<object>(() => serviceProvider.GetService<{handler.FullyQualifiedName}>()");
            sb.AppendLine($"            ?? throw new InvalidOperationException(\"{EscapeString(handler.DisplayName)} 的 handler 未在 DI 中注册\"));");
            sb.AppendLine();

            foreach (var tool in handler.Tools) {
                GenerateToolRegistration(sb, handler, tool, $"(({handler.FullyQualifiedName})__handler.Value)");
            }
        }

        sb.AppendLine($"        logger?.LogInformation(\"  \u2713 {handler.DisplayName}: {handler.Tools.Count} 个\");");
        sb.AppendLine("    }");
    }

    /// <param name="handlerExpr">调用 handler 方法的表达式 — 急切路径为 <c>handler</c>，懒解析路径为解析调用。</param>
    private static void GenerateToolRegistration(StringBuilder sb, HandlerInfo handler, ToolMethodInfo tool, string handlerExpr) {
        sb.AppendLine("        {");
        sb.AppendLine($"            var __schema = new ToolSchema");
        sb.AppendLine("            {");
        sb.AppendLine("                Type = \"object\",");
        sb.AppendLine("                Properties = new Dictionary<string, ToolSchemaProperty>");
        sb.AppendLine("                {");

        foreach (var param in tool.Parameters) {
            var jsonType = param.JsonType;
            var isArray = jsonType.StartsWith("array:");
            var actualType = isArray ? jsonType.Substring(6) : jsonType;

            sb.AppendLine($"                    [\"{ToSnakeCase(param.Name)}\"] = new ToolSchemaProperty");
            sb.AppendLine("                    {");
            sb.AppendLine($"                        Type = \"{(isArray ? "array" : actualType)}\",");
            sb.AppendLine($"                        Description = \"{EscapeString(param.Description)}\",");
            if (isArray) {
                sb.AppendLine($"                        Items = new ToolSchemaProperty {{ Type = \"{actualType}\" }},");
            }
            if (param.EnumValues is not null && param.EnumValues.Length > 0) {
                sb.AppendLine($"                        Enum = new List<string> {{ {string.Join(", ", param.EnumValues.Select(e => $"\"{EscapeString(e)}\""))} }},");
            }
            if (param.DefaultValue is not null) {
                sb.AppendLine($"                        Default = \"{EscapeString(param.DefaultValue)}\",");
            }
            sb.AppendLine("                    },");

            // TASK071 工具参数兼容 — 别名属性同 schema 呈现（optional；模型按 TS 习惯传别名可命中）
            if (param.Aliases is { Length: > 0 } schemaAliases) {
                foreach (var alias in schemaAliases) {
                    sb.AppendLine($"                    [\"{EscapeString(alias)}\"] = new ToolSchemaProperty");
                    sb.AppendLine("                    {");
                    sb.AppendLine($"                        Type = \"{(isArray ? "array" : actualType)}\",");
                    sb.AppendLine($"                        Description = \"alias of {ToSnakeCase(param.Name)} — {EscapeString(param.Description)}\",");
                    if (isArray) {
                        sb.AppendLine($"                        Items = new ToolSchemaProperty {{ Type = \"{actualType}\" }},");
                    }
                    sb.AppendLine("                    },");
                }
            }
        }

        sb.AppendLine("                },");
        var requiredParams = tool.Parameters.Where(p => p.Required).ToList();
        if (requiredParams.Count > 0) {
            sb.AppendLine($"                Required = new List<string> {{ {string.Join(", ", requiredParams.Select(p => $"\"{ToSnakeCase(p.Name)}\""))} }},");
        }
        sb.AppendLine("            };");
        sb.AppendLine();

        var argExtractors = tool.Parameters.Select(p => GenerateArgExtractor(p)).ToList();
        var argsList = string.Join(", ", argExtractors);

        // 处理 [McpToolOptions] 参数：将展开的属性参数合并为对象初始化器
        if (tool.OptionsTypeNames.Count > 0) {
            var invocationArgs = new List<string>();
            var i = 0;
            while (i < tool.Parameters.Count) {
                var param = tool.Parameters[i];
                if (param.OptionsParamName is not null) {
                    // 收集同一 [McpToolOptions] 参数的所有展开属性
                    var optionsName = param.OptionsParamName;
                    var optionsParams = new List<(ParamInfo Param, string Extractor)>();
                    while (i < tool.Parameters.Count && tool.Parameters[i].OptionsParamName == optionsName) {
                        optionsParams.Add((tool.Parameters[i], argExtractors[i]));
                        i++;
                    }
                    // 生成对象初始化器: new TypeName { Prop1 = extractor1, Prop2 = extractor2, ... }
                    var typeName = tool.OptionsTypeNames[optionsName];
                    var propertyInitializers = optionsParams.Select(p => $"{p.Param.Name} = {p.Extractor}");
                    invocationArgs.Add($"new {typeName} {{ {string.Join(", ", propertyInitializers)} }}");
                } else {
                    invocationArgs.Add(argExtractors[i]);
                    i++;
                }
            }
            argsList = string.Join(", ", invocationArgs);
        }

        if (tool.Parameters.Any(p => p.Name == "cancellationToken") == false) {
            argsList = string.IsNullOrEmpty(argsList) ? "ct" : argsList + ", ct";
        }

        // 对齐 TS onProgress: 仅当方法签名包含 ToolProgressCallback? 时才传递 onProgress
        if (tool.HasProgressCallback) {
            argsList = string.IsNullOrEmpty(argsList) ? "onProgress" : argsList + ", onProgress";
        }

        sb.AppendLine($"            handlers.Add(new DelegateToolHandler(\"{tool.Name}\", \"{EscapeString(tool.Description)}\", __schema,");
        sb.AppendLine($"                async (__name, args, ct, onProgress) => await {handlerExpr}.{tool.MethodName}({argsList}),");
        var effectiveKind = tool.Kind ?? handler.Kind;
        var effectiveGroupName = tool.GroupName ?? handler.GroupName;
        var groupNameArg = effectiveGroupName is not null ? $"\"{EscapeString(effectiveGroupName)}\"" : "null";
        var effectiveCategory = tool.Category ?? handler.DisplayName;
        var timeoutPolicyArg = handler.TimeoutPolicy;
        sb.AppendLine($"                ToolKindExtensions.FromValue(\"{EscapeString(effectiveKind)}\") ?? ToolKind.System, {groupNameArg}, ToolTimeoutPolicy.{timeoutPolicyArg}, \"{EscapeString(effectiveCategory)}\"));");
        sb.AppendLine("        }");
    }

    private static string EscapeString(string s) {
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static void GenerateToolCategoriesMethod(StringBuilder sb, List<HandlerInfo> handlers) {
        sb.AppendLine($"    public static Dictionary<string, List<ToolCategoryEntry>> GetAvailableToolCategories()");
        sb.AppendLine("    {");
        sb.AppendLine("        var categories = new Dictionary<string, List<ToolCategoryEntry>>(StringComparer.OrdinalIgnoreCase);");
        sb.AppendLine();

        foreach (var handler in handlers) {
            if (handler.Tools.Count == 0) continue;

            var displayName = EscapeString(handler.DisplayName);
            var handlerKind = EscapeString(handler.Kind);

            foreach (var tool in handler.Tools) {
                var toolName = EscapeString(tool.Name);
                var toolDesc = EscapeString(tool.Description);
                var effectiveKind = tool.Kind ?? handlerKind;
                var effectiveGroupName = tool.GroupName ?? handler.GroupName;
                var groupNameStr = effectiveGroupName is not null ? $"\"{EscapeString(effectiveGroupName)}\"" : "null";
                var kindExpr = $"ToolKindExtensions.FromValue(\"{EscapeString(effectiveKind)}\") ?? ToolKind.System";
                var effectiveCategory = EscapeString(tool.Category ?? handler.DisplayName);
                sb.AppendLine($"        if (!categories.ContainsKey(\"{effectiveCategory}\")) categories[\"{effectiveCategory}\"] = new List<ToolCategoryEntry>();");
                sb.AppendLine($"        categories[\"{effectiveCategory}\"].Add(new ToolCategoryEntry {{ Name = \"{toolName}\", Description = \"{toolDesc}\", Kind = {kindExpr}, GroupName = {groupNameStr} }});");
            }

            sb.AppendLine();
        }

        sb.AppendLine("        return categories;");
        sb.AppendLine("    }");
    }

    private static void GenerateVisibleToolCategoriesMethod(StringBuilder sb, List<HandlerInfo> handlers) {
        sb.AppendLine($"    public static Dictionary<string, List<ToolCategoryEntry>> GetVisibleToolCategories()");
        sb.AppendLine("    {");
        sb.AppendLine("        var all = GetAvailableToolCategories();");
        sb.AppendLine("        var visible = new Dictionary<string, List<ToolCategoryEntry>>(StringComparer.OrdinalIgnoreCase);");
        sb.AppendLine("        foreach (var kvp in all)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (kvp.Value.Count > 0) visible[kvp.Key] = kvp.Value;");
        sb.AppendLine("        }");
        sb.AppendLine("        return visible;");
        sb.AppendLine("    }");
    }

    private static void GenerateConcurrencyCacheMethod(StringBuilder sb, List<HandlerInfo> handlers) {
        var safeTools = handlers
            .SelectMany(h => h.Tools)
            .Where(t => t.ConcurrencySafe)
            .Select(t => t.Name)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// 并发安全工具名称集合 — 由源码生成器从 [McpTool(ConcurrencySafe = true)] 自动生成");
        sb.AppendLine("    /// 对齐 TS StreamingToolExecutor.isConcurrencySafe: 不在此集合中的工具默认非并发安全");
        sb.AppendLine("    /// </summary>");
        if (safeTools.Count > 0) {
            sb.AppendLine($"    public static System.Collections.Frozen.FrozenSet<string> SafeToolNames {{ get; }} = System.Collections.Frozen.FrozenSet.Create<string>(");
            sb.AppendLine("        System.StringComparer.OrdinalIgnoreCase,");
            sb.AppendLine("        [");
            foreach (var name in safeTools) {
                sb.AppendLine($"            \"{EscapeString(name)}\",");
            }
            sb.AppendLine("        ]);");
        } else {
            sb.AppendLine($"    public static System.Collections.Frozen.FrozenSet<string> SafeToolNames {{ get; }} = System.Collections.Frozen.FrozenSet<string>.Empty;");
        }
    }

    private sealed class HandlerInfo {
        public string FullyQualifiedName { get; }
        public string TypeName { get; }
        public string DisplayName { get; }
        public bool Optional { get; }
        public string Kind { get; }
        public string? GroupName { get; }
        public string TimeoutPolicy { get; }
        public List<ToolMethodInfo> Tools { get; }

        public HandlerInfo(string fullyQualifiedName, string typeName, string displayName, bool optional, string kind, string? groupName, string timeoutPolicy, List<ToolMethodInfo> tools) {
            FullyQualifiedName = fullyQualifiedName;
            TypeName = typeName;
            DisplayName = displayName;
            Optional = optional;
            Kind = kind;
            GroupName = groupName;
            TimeoutPolicy = timeoutPolicy;
            Tools = tools;
        }
    }

    private sealed class ToolMethodInfo {
        public string Name { get; }
        public string Description { get; }
        public string? Category { get; }
        public string MethodName { get; }
        public List<ParamInfo> Parameters { get; }
        public string ReturnTypeName { get; }
        /// <summary>
        /// [McpToolOptions] 参数名 → 完全限定类型名的映射
        /// </summary>
        public Dictionary<string, string> OptionsTypeNames { get; }
        /// <summary>
        /// 方法签名是否包含 ToolProgressCallback? 参数 — 对齐 TS onProgress
        /// </summary>
        public bool HasProgressCallback { get; }
        /// <summary>
        /// 工具是否并发安全 — 对齐 TS isConcurrencySafe()
        /// </summary>
        public bool ConcurrencySafe { get; }
        /// <summary>
        /// 工具类型 — 方法级覆盖类级 Kind，null 时继承类级
        /// </summary>
        public string? Kind { get; }
        /// <summary>
        /// 二级分组名 — 方法级覆盖类级 GroupName，null 时继承类级
        /// </summary>
        public string? GroupName { get; }

        public ToolMethodInfo(string name, string description, string? category, string methodName, List<ParamInfo> parameters, string returnTypeName, Dictionary<string, string> optionsTypeNames, bool hasProgressCallback, bool concurrencySafe, string? kind, string? groupName) {
            Name = name;
            Description = description;
            Category = category;
            MethodName = methodName;
            Parameters = parameters;
            ReturnTypeName = returnTypeName;
            OptionsTypeNames = optionsTypeNames;
            HasProgressCallback = hasProgressCallback;
            ConcurrencySafe = concurrencySafe;
            Kind = kind;
            GroupName = groupName;
        }
    }

    private sealed class ParamInfo {
        public string Name { get; }
        public string TypeName { get; }
        public string JsonType { get; }
        public string Description { get; }
        public bool Required { get; }
        public bool IsNullable { get; }
        public bool HasDefaultValue { get; }
        public string? DefaultValue { get; }
        public string[]? EnumValues { get; }
        /// <summary>显式参数别名（TASK071 — [McpToolParameter(Aliases=...)]：如 Grep 短旗标 "-B"）。</summary>
        public string[]? Aliases { get; }
        /// <summary>
        /// 如果该参数从 [McpToolOptions] 参数的属性展开而来，记录原始方法参数名；否则为 null
        /// </summary>
        public string? OptionsParamName { get; }

        public ParamInfo(string name, string typeName, string jsonType, string description, bool required, bool isNullable, bool hasDefaultValue, string? defaultValue, string[]? enumValues, string? optionsParamName = null, string[]? aliases = null) {
            Name = name;
            TypeName = typeName;
            JsonType = jsonType;
            Description = description;
            Required = required;
            Aliases = aliases;
            IsNullable = isNullable;
            HasDefaultValue = hasDefaultValue;
            DefaultValue = defaultValue;
            EnumValues = enumValues;
            OptionsParamName = optionsParamName;
        }
    }

    private static string? TryResolveEnumValue(Compilation compilation, int enumValue) {
        var enumType = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Utils.ToolCategory");
        if (enumType is null || enumType.TypeKind != TypeKind.Enum)
            return null;

        foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>()) {
            if (member.HasConstantValue && member.ConstantValue is int intValue && intValue == enumValue) {
                var enumValueAttr = member.GetAttributes()
                    .FirstOrDefault(a => a.AttributeClass?.Name == "EnumValueAttribute");
                if (enumValueAttr is not null) {
                    return enumValueAttr.ConstructorArguments.FirstOrDefault().Value as string;
                }
                return member.Name;
            }
        }
        return null;
    }

    private static string? TryResolveToolKindValue(Compilation compilation, int enumValue) {
        var enumType = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Utils.ToolKind");
        if (enumType is null || enumType.TypeKind != TypeKind.Enum)
            return null;

        foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>()) {
            if (member.HasConstantValue && member.ConstantValue is int intValue && intValue == enumValue) {
                var enumValueAttr = member.GetAttributes()
                    .FirstOrDefault(a => a.AttributeClass?.Name == "EnumValueAttribute");
                if (enumValueAttr is not null) {
                    return enumValueAttr.ConstructorArguments.FirstOrDefault().Value as string;
                }
                return member.Name;
            }
        }
        return null;
    }
}