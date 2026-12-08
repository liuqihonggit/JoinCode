
namespace McpToolDispatch.Generator;

[Generator]
public sealed partial class McpToolDispatchGenerator : IIncrementalGenerator {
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
                    // DiVisible：handler 被别的代码直接 GetService 注入时（如 McpAuthToolHandlers），
                    // 必须留在 DI 容器里。默认不注册 —— 泛型 AddSingleton<T> 会在 JIT 时解析类型句柄，
                    // 把 handler 程序集连同依赖链全部加载，抵消惰性化收益。
                    var diVisible = false;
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
                        } else if (namedArg.Key == "DiVisible" && namedArg.Value.Value is bool dv) {
                            diVisible = dv;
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
                        typeSymbol.ContainingAssembly?.Name ?? compilation.AssemblyName ?? "Unknown",
                        displayName,
                        optional,
                        diVisible,
                        kind,
                        groupName,
                        DetectTimeoutPolicy(typeSymbol, compilation),
                        tools));
                }
            }
        }
    }
}
