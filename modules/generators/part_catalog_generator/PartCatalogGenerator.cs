namespace PartCatalog.Generator;

/// <summary>
/// 零件目录生成器 — 把 <c>[NodeFactory]</c> 节点与服务装配清单（<c>services/*.yaml</c>）聚合为静态零件目录
/// （<c>IPartCatalog</c> 的编译期实现）。
/// <para>
/// ADR 0178 D1：装配此前有三份真相（DI 真装配 / 节点工厂 / 域内声明）。
/// 本生成器把「实现侧」收敛成一份可枚举、可门禁比对的数据，YAML 继续做「组合侧」的唯一声明。
/// ADR 0180：服务条目也来自 YAML（<c>id</c> + <c>type</c> + <c>lifetime</c>），类上不再有 <c>清单声明</c>。
/// 静态清单：无反射、无运行期扫描，NativeAOT 友好。
/// </para>
/// <para>
/// 契约映射来自 <c>resources/composition/root.yaml</c> 的 <c>consumers:</c> 段
/// （通过 <see cref="Microsoft.CodeAnalysis.AdditionalText"/> 传入，编译期读取文件）。
/// 未登记 consumer 报 <c>JCC4020</c>；同一 <c>partId</c> 重复报 <c>JCC4021</c>；空 ID 报 <c>JCC4022</c>。
/// </para>
/// <para>
/// 扫描范围与 <see cref="McpToolDispatch.Generator.ServiceRegistrationGenerator"/> 保持一致：
/// Exe 或声明 <c>AutoRegisterScope=CurrentAssembly</c> 的程序集只扫自身，其余扫完整闭包 ——
/// 因此「最宽闭包」的宿主程序集能拿到全量目录。
/// </para>
/// </summary>
[Generator]
public sealed class PartCatalogGenerator : IIncrementalGenerator {
    private const string NodeFactoryAttributeFullName = "JoinCode.Abstractions.Attributes.NodeFactoryAttribute";
    private const string RootManifestFileName = "root.yaml";

    /// <summary>服务装配清单的路径标记（ADR 0180：<c>resources/composition/services/*.yaml</c> 是服务零件的唯一声明）。</summary>
    private const string ServiceManifestMarker = "/resources/composition/services/";

    /// <summary>服务零件 ID 前缀。</summary>
    private const string ServicePartPrefix = "service/";

    private static readonly DiagnosticDescriptor UnknownConsumerRule = new(
        "JCC4020",
        "节点零件所属消费点未在 root.yaml 登记",
        "消费点 '{0}'（节点 {1}）未在 resources/composition/root.yaml 的 consumers: 段登记，无法推断零件种类。" +
        "补齐登记后再编译：consumers.{0}: middleware|guard|provider|role|capability|command-group。",
        "PartCatalog",
        DiagnosticSeverity.Error,
        true,
        "契约映射是「声明 ↔ 目录 ↔ 实现」三方比对的判据; 未知 consumer 会让 kind 猜测失真.");

    private static readonly DiagnosticDescriptor DuplicatePartIdRule = new(
        "JCC4021",
        "零件 ID 重复",
        "零件 ID '{0}' 被重复登记（{1}）。同一 partId 只能有一个实现，否则目录与声明不再一对一。",
        "PartCatalog",
        DiagnosticSeverity.Error,
        true,
        "零件 ID 是组合声明与实现之间的唯一关联点.");

    private static readonly DiagnosticDescriptor EmptyPartIdRule = new(
        "JCC4022",
        "零件 ID 为空",
        "零件 ID 为空：{0}。节点零件需要 consumer+nodeId，服务零件需要接口短名。",
        "PartCatalog",
        DiagnosticSeverity.Error,
        true,
        "空 ID 会让 TryGet 与门禁同时失效.");

    private static readonly DiagnosticDescriptor FactoryNotNodeFactoryRule = new(
        "JCC4023",
        "参数化工厂不满足 INodeFactory 契约",
        "节点 '{0}' 的 Factory='{1}' 必须实现 JoinCode.Abstractions.Parts.INodeFactory 且具备无参构造函数。" +
        "诊断: {2}。",
        "PartCatalog",
        DiagnosticSeverity.Error,
        true,
        "生成器会 new 出工厂实例, 缺无参构造或接口会在运行期炸在装配阶段.");

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context) {
        var manifests = context.AdditionalTextsProvider
            .Where(static file => string.Equals(Path.GetFileName(file.Path), RootManifestFileName, StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => file.GetText(ct)?.ToString() ?? string.Empty)
            .Collect();

        // 服务装配清单（ADR 0180）：条目携带 type/lifetime，服务零件目录与 DI 注册共用这一份声明。
        var serviceManifests = context.AdditionalTextsProvider
            .Where(static file => file.Path.Replace('\\', '/').Contains(ServiceManifestMarker, StringComparison.OrdinalIgnoreCase)
                                  && file.Path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => (FileName: FileNameOf(file.Path), Parts: ServiceManifestYaml.Parse(file.GetText(ct)?.ToString() ?? string.Empty, FileNameOf(file.Path))))
            .Collect();

        // 属性扫描开关：只有「最宽闭包」宿主（Composition）值得产出全量目录 ——
        // 别的程序集产出会因跨程序集 internal 类型而 CS0122，且内容是重复的。
        // 用 CompilerVisibleProperty 而不是另建一个分析器程序集：一个 DLL 两个生成器，接线仍在 csproj。
        var source = context.CompilationProvider.Combine(manifests).Combine(serviceManifests).Combine(context.AnalyzerConfigOptionsProvider);

        context.RegisterSourceOutput(source, static (ctx, payload) => {
            var (((compilation, texts), serviceFiles), options) = payload;
            if (!options.GlobalOptions.TryGetValue("build_property.JccPartCatalogScan", out var flag)
                || !string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase)) {
                return;
            }
            var contracts = PartManifestReader.ParseConsumerContracts(texts);
            Emit(ctx, compilation, contracts, serviceFiles);
        });
    }

    /// <summary>从清单路径取文件名（诊断与目录来源展示用）。</summary>
    private static string FileNameOf(string path) {
        var normalized = path.Replace('\\', '/');
        var lastSlash = normalized.LastIndexOf('/');
        return lastSlash >= 0 && lastSlash < normalized.Length - 1 ? normalized.Substring(lastSlash + 1) : normalized;
    }

    private static void Emit(
        SourceProductionContext context,
        Compilation compilation,
        Dictionary<string, string> contracts,
        ImmutableArray<(string FileName, List<ServiceManifestYaml.Part> Parts)> serviceFiles) {
        // 未提供清单（其他程序集没接本生成器）→ 不产出目录，也不报错，避免污染无关编译单元。
        if (contracts.Count == 0) return;

        var nodeFactoryAttr = compilation.GetTypeByMetadataName(NodeFactoryAttributeFullName);
        if (nodeFactoryAttr is null && serviceFiles.IsDefaultOrEmpty) return;

        var assemblyName = compilation.AssemblyName ?? "CurrentAssembly";
        var scanCurrentOnly = compilation.Options.OutputKind == OutputKind.ConsoleApplication
            || IsCurrentAssemblyScope(compilation);

        var entries = new List<PartEntry>();
        VisitNamespaces(compilation.GlobalNamespace, nodeFactoryAttr, entries, assemblyName, scanCurrentOnly);

        // 服务条目只来自清单（ADR 0180）：id/type/lifetime 都在 YAML 里，类上不再有 DI 声明。
        AppendServiceManifestEntries(compilation, entries, serviceFiles, scanCurrentOnly);

        var ordered = entries
            .OrderBy(static e => e.Id, StringComparer.Ordinal)
            .ThenBy(static e => e.TypeName, StringComparer.Ordinal)
            .ToList();

        var emitted = FilterEmittableEntries(context, compilation, ordered, contracts);

        context.AddSource(
            $"PartCatalog_{SanitizeAssemblyName(assemblyName)}.g.cs",
            SourceText.From(RenderCatalog(SanitizeAssemblyName(assemblyName), emitted), Encoding.UTF8));
    }

    private static List<PartEntry> FilterEmittableEntries(
        SourceProductionContext context,
        Compilation compilation,
        List<PartEntry> ordered,
        Dictionary<string, string> contracts) {
        var emitted = new List<PartEntry>(ordered.Count);
        var emittedServicePairs = new HashSet<(string Id, string TypeName)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var registeredTypes = new Dictionary<string, string>(StringComparer.Ordinal);
        var reportedUnknown = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in ordered) {
            if (string.IsNullOrWhiteSpace(entry.Id)) {
                context.ReportDiagnostic(Diagnostic.Create(EmptyPartIdRule, entry.Location, entry.TypeName));
                continue;
            }

            if (entry.Consumer is not null) {
                if (!contracts.TryGetValue(entry.Consumer, out var contract)) {
                    if (reportedUnknown.Add(entry.Consumer))
                        context.ReportDiagnostic(Diagnostic.Create(UnknownConsumerRule, entry.Location, entry.Consumer, entry.NodeId ?? ""));
                    continue;
                }
                entry.Contract = contract;
            }

            if (!seen.Add(entry.Id) && entry.Consumer is not null) {
                // 节点零件：同一 consumer:node 只能有一个实现，不同实现撞同一 ID 才是真冲突。
                // 同一个实现类对同一接口重复声明（容错写法）不算冲突，直接跳过重复条目。
                if (!registeredTypes.TryGetValue(entry.Id, out var previous)) {
                    registeredTypes[entry.Id] = entry.TypeName;
                } else if (!string.Equals(previous, entry.TypeName, StringComparison.Ordinal)) {
                    context.ReportDiagnostic(Diagnostic.Create(DuplicatePartIdRule, entry.Location, entry.Id, entry.TypeName));
                }
                continue;
            }

            // 服务零件：同一接口的多个实现共享一个开关 ID（ADR 0179），重复是设计而非冲突；
            // 逐条产出明细，但同一实现重复声明只留一条，保证 (id, implementation) 唯一。
            if (entry.Consumer is null && !emittedServicePairs.Add((entry.Id, entry.TypeName))) continue;

            registeredTypes[entry.Id] = entry.TypeName;

            if (entry.FactoryTypeName is not null && !ValidateFactory(context, compilation, entry)) {
                continue;
            }

            emitted.Add(entry);
        }

        return emitted;
    }

    /// <summary>
    /// 把服务装配清单条目并入目录条目（ADR 0180）。
    /// <para>
    /// 只接受 <c>service/</c> 开头的 ID 与可解析的 <c>type:</c>：解析不到说明该类型在别的程序集，
    /// 由能看见它的编译单元负责产出；本程序集的目录只登记自己闭包里的实现。
    /// </para>
    /// </summary>
    private static void AppendServiceManifestEntries(
        Compilation compilation,
        List<PartEntry> entries,
        ImmutableArray<(string FileName, List<ServiceManifestYaml.Part> Parts)> serviceFiles,
        bool filterByCurrentAssembly) {
        if (serviceFiles.IsDefaultOrEmpty) return;

        var currentAssemblyName = compilation.AssemblyName ?? "CurrentAssembly";
        foreach (var file in serviceFiles.OrderBy(static f => f.FileName, StringComparer.Ordinal)) {
            foreach (var part in file.Parts) {
                if (!part.Id.StartsWith(ServicePartPrefix, StringComparison.Ordinal)) continue;

                if (part.EnvSwitch is not null) {
                    var envSwitch = TryCreateEnvSwitchEntry(compilation, part, file.FileName, currentAssemblyName, filterByCurrentAssembly);
                    if (envSwitch is not null) entries.Add(envSwitch);
                    continue;
                }

                if (part.Factory is not null || part.Instance is not null) {
                    var expression = TryCreateExpressionEntry(compilation, part, file.FileName, currentAssemblyName, filterByCurrentAssembly);
                    if (expression is not null) entries.Add(expression);
                    continue;
                }

                if (part.Type is null) continue;
                var typeSymbol = compilation.GetTypeByMetadataName(part.Type.Trim());
                if (typeSymbol is null) continue;
                if (filterByCurrentAssembly
                    && !string.Equals(typeSymbol.ContainingAssembly?.Name, currentAssemblyName, StringComparison.Ordinal)) continue;

                entries.Add(new PartEntry(
                    id: part.Id,
                    typeName: typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    typeSymbol: typeSymbol,
                    factoryTypeName: null,
                    lifetime: ManifestLifetime(part.Lifetime),
                    sourceAssembly: typeSymbol.ContainingAssembly?.Name ?? currentAssemblyName,
                    sourceFile: file.FileName,
                    consumer: null,
                    nodeId: null,
                    location: typeSymbol.Locations.FirstOrDefault() ?? Location.None));
            }
        }
    }

    /// <summary>
    /// 把 <c>factory:</c> / <c>instance:</c> 条目转成目录条目（ADR 0182）。
    /// <para>
    /// 目录只需要一个类型令牌，因此登记服务类型（工厂返回类型 / 实例成员类型）而不是声明类型；
    /// 声明类型或服务类型在别的程序集时返回 <see langword="null"/>，由能看见它的编译单元负责。
    /// </para>
    /// </summary>
    private static PartEntry? TryCreateExpressionEntry(
        Compilation compilation,
        ServiceManifestYaml.Part part,
        string fileName,
        string currentAssemblyName,
        bool filterByCurrentAssembly) {
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
        var spec = (part.Factory ?? part.Instance)!.Trim();
        var cut = spec.LastIndexOf('.');
        if (cut <= 0 || cut == spec.Length - 1) return null;

        var declaring = compilation.GetTypeByMetadataName(spec.Substring(0, cut));
        if (declaring is null) return null;
        if (filterByCurrentAssembly
            && !string.Equals(declaring.ContainingAssembly?.Name, currentAssemblyName, StringComparison.Ordinal)) return null;

        ITypeSymbol? serviceType = null;
        if (part.Service is not null) {
            serviceType = compilation.GetTypeByMetadataName(part.Service.Trim());
        } else if (part.Factory is not null) {
            var memberName = spec.Substring(cut + 1);
            var method = declaring.GetMembers(memberName).OfType<IMethodSymbol>()
                .FirstOrDefault(static m => m.IsStatic && m.MethodKind == MethodKind.Ordinary && !m.ReturnsVoid);
            serviceType = method?.ReturnType;
        } else {
            var memberName = spec.Substring(cut + 1);
            var member = declaring.GetMembers(memberName).FirstOrDefault(static m =>
                m is IFieldSymbol { IsStatic: true } || m is IPropertySymbol { IsStatic: true });
            serviceType = member switch {
                IFieldSymbol field => field.Type,
                IPropertySymbol property => property.Type,
                _ => null
            };
        }
        if (serviceType is null) return null;

        return new PartEntry(
            id: part.Id,
            typeName: serviceType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            typeSymbol: declaring,
            factoryTypeName: null,
            lifetime: ManifestLifetime(part.Lifetime),
            sourceAssembly: declaring.ContainingAssembly?.Name ?? currentAssemblyName,
            sourceFile: fileName,
            consumer: null,
            nodeId: null,
            location: declaring.Locations.FirstOrDefault() ?? Location.None);
    }

    /// <summary>
    /// 把 <c>envSwitch:</c> 条目转成目录条目（ADR 0184）。
    /// <para>
    /// 目录登记服务类型（<c>service:</c> 显式声明，否则取 <c>whenMatch</c> 工厂返回类型）；
    /// 声明类型在别的程序集时返回 <see langword="null"/>，由能看见它的编译单元负责。
    /// </para>
    /// </summary>
    private static PartEntry? TryCreateEnvSwitchEntry(
        Compilation compilation,
        ServiceManifestYaml.Part part,
        string fileName,
        string currentAssemblyName,
        bool filterByCurrentAssembly) {
        var spec = part.WhenMatch?.Trim() ?? string.Empty;
        if (spec.Length == 0) return null;

        var cut = spec.LastIndexOf('.');
        if (cut <= 0 || cut == spec.Length - 1) return null;

        var declaring = compilation.GetTypeByMetadataName(spec.Substring(0, cut));
        if (declaring is null) return null;
        if (filterByCurrentAssembly
            && !string.Equals(declaring.ContainingAssembly?.Name, currentAssemblyName, StringComparison.Ordinal)) return null;

        var serviceType = part.Service is not null
            ? compilation.GetTypeByMetadataName(part.Service.Trim())
            : declaring.GetMembers(spec.Substring(cut + 1)).OfType<IMethodSymbol>()
                .FirstOrDefault(static m => m.IsStatic && m.MethodKind == MethodKind.Ordinary && !m.ReturnsVoid)?.ReturnType;
        if (serviceType is null) return null;

        return new PartEntry(
            id: part.Id,
            typeName: serviceType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            typeSymbol: declaring,
            factoryTypeName: null,
            lifetime: ManifestLifetime(part.Lifetime),
            sourceAssembly: declaring.ContainingAssembly?.Name ?? currentAssemblyName,
            sourceFile: fileName,
            consumer: null,
            nodeId: null,
            location: declaring.Locations.FirstOrDefault() ?? Location.None);
    }

    /// <summary>清单 <c>lifetime:</c> → 目录里的枚举名；未写按 singleton。</summary>
    private static string ManifestLifetime(string? lifetime) => lifetime?.Trim().ToLowerInvariant() switch {
        "scoped" => "Scoped",
        "transient" => "Transient",
        _ => "Singleton"
    };

    /// <summary>
    /// 校验参数化工厂是否满足 <c>INodeFactory</c> 契约（诊断 <c>JCC4023</c>）。
    /// </summary>
    private static bool ValidateFactory(SourceProductionContext context, Compilation compilation, PartEntry entry) {
        var factoryType = entry.FactorySymbol;
        if (factoryType is null) return true;

        var nodeFactoryInterface = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Parts.INodeFactory");
        var implements = nodeFactoryInterface is not null
            && factoryType.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, nodeFactoryInterface));
        var hasParameterlessCtor = factoryType.InstanceConstructors.Any(c => c.Parameters.Length == 0);

        if (implements && hasParameterlessCtor) return true;

        var reason = implements
            ? "缺少无参构造函数（生成器需要 new 出实例）"
            : "未实现 JoinCode.Abstractions.Parts.INodeFactory";
        context.ReportDiagnostic(Diagnostic.Create(FactoryNotNodeFactoryRule, entry.Location, entry.Id, entry.FactoryTypeName ?? "", reason));
        return false;
    }

    private static bool IsCurrentAssemblyScope(Compilation compilation) {
        foreach (var attr in compilation.Assembly.GetAttributes()) {
            if (attr.ConstructorArguments.Length != 2) continue;
            if (!string.Equals(attr.AttributeClass?.ToDisplayString(), "System.Reflection.AssemblyMetadataAttribute", StringComparison.Ordinal)) continue;
            if (attr.ConstructorArguments[0].Value is string key && key == "AutoRegisterScope"
                && attr.ConstructorArguments[1].Value is string value && value == "CurrentAssembly")
                return true;
        }
        return false;
    }

    private static string SanitizeAssemblyName(string? assemblyName) {
        if (assemblyName is null || assemblyName.Length == 0) return "CurrentAssembly";

        var sb = new StringBuilder(assemblyName.Length);
        var capitalizeNext = false;
        foreach (var ch in assemblyName) {
            if (char.IsLetterOrDigit(ch) || ch == '_') {
                sb.Append(capitalizeNext ? char.ToUpperInvariant(ch) : ch);
                capitalizeNext = false;
            } else {
                capitalizeNext = true;
            }
        }

        var result = sb.ToString();
        if (result.Length == 0) return "CurrentAssembly";
        if (char.IsDigit(result[0])) result = "A" + result;
        return char.ToUpperInvariant(result[0]) + result.Substring(1);
    }

    private static void VisitNamespaces(
        INamespaceSymbol namespaceSymbol,
        INamedTypeSymbol? nodeFactoryAttr,
        List<PartEntry> results,
        string currentAssemblyName,
        bool filterByCurrentAssembly) {
        foreach (var member in namespaceSymbol.GetMembers()) {
            if (member is INamespaceSymbol childNamespace) {
                VisitNamespaces(childNamespace, nodeFactoryAttr, results, currentAssemblyName, filterByCurrentAssembly);
                continue;
            }

            if (member is not INamedTypeSymbol typeSymbol) continue;
            if (filterByCurrentAssembly && !string.Equals(typeSymbol.ContainingAssembly?.Name, currentAssemblyName, StringComparison.Ordinal)) continue;
            if (typeSymbol.TypeKind == TypeKind.Error) continue;

            var typeName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var assembly = typeSymbol.ContainingAssembly?.Name ?? "";
            var file = typeSymbol.Locations.FirstOrDefault()?.SourceTree?.FilePath ?? "";
            var location = typeSymbol.Locations.FirstOrDefault() ?? Location.None;

            if (nodeFactoryAttr is not null) {
                foreach (var attr in typeSymbol.GetAttributes()) {
                    if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, nodeFactoryAttr)) continue;
                    if (attr.ConstructorArguments.Length < 2) continue;
                    if (attr.ConstructorArguments[0].Value is not string consumer || string.IsNullOrWhiteSpace(consumer)) continue;
                    if (attr.ConstructorArguments[1].Value is not string nodeId || string.IsNullOrWhiteSpace(nodeId)) continue;

                    string? factoryTypeName = null;
                    INamedTypeSymbol? factorySymbol = null;
                    foreach (var named in attr.NamedArguments) {
                        if (named.Key != "Factory" || named.Value.Value is not INamedTypeSymbol factory) continue;
                        factorySymbol = factory;
                        factoryTypeName = factory.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    }

                    results.Add(new PartEntry(
                        id: consumer + ":" + nodeId,
                        typeName: factoryTypeName ?? typeName,
                        typeSymbol: factorySymbol ?? typeSymbol,
                        factoryTypeName: factoryTypeName,
                        lifetime: "Singleton",
                        sourceAssembly: assembly,
                        sourceFile: Path.GetFileName(file),
                        consumer: consumer,
                        nodeId: nodeId,
                        location: location));
                }
            }
        }
    }

    private static string RenderCatalog(string sanitizedAssembly, List<PartEntry> entries) {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace Core.DependencyInjection;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine($"/// {sanitizedAssembly} 编译单元可见的零件目录（由源码生成器 PartCatalogGenerator 生成）。");
        sb.AppendLine("/// 静态清单：无反射、无运行期扫描，AOT 友好。");
        sb.AppendLine("/// </summary>");
        sb.AppendLine($"internal static class PartCatalog_{sanitizedAssembly} {{");

        AppendServiceIds(sb, entries);
        sb.AppendLine();
        sb.AppendLine("    /// <summary>取 Service 零件 Id 清单 — 无类型引用，不触发程序集加载。</summary>");
        sb.AppendLine("    /// <returns>Service 零件 Id 只读集合。</returns>");
        sb.AppendLine("    internal static global::System.Collections.Generic.IReadOnlyList<string> ServiceIds() => s_serviceIds;");
        sb.AppendLine();
        sb.AppendLine("    private static global::System.Collections.Generic.IReadOnlyList<global::JoinCode.Abstractions.Parts.PartDescriptor>? s_cached;");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>枚举本编译单元可见的零件描述符（按 Id 序数排序）。</summary>");
        sb.AppendLine("    /// <returns>零件描述符只读列表。</returns>");
        sb.AppendLine("    internal static global::System.Collections.Generic.IReadOnlyList<global::JoinCode.Abstractions.Parts.PartDescriptor> Create()");
        sb.AppendLine("        => s_cached ??= Build();");
        sb.AppendLine();
        sb.AppendLine("    private static global::System.Collections.Generic.IReadOnlyList<global::JoinCode.Abstractions.Parts.PartDescriptor> Build() {");
        sb.AppendLine("        return new global::JoinCode.Abstractions.Parts.PartDescriptor[] {");

        AppendDescriptorEntries(sb, entries);

        sb.AppendLine("        };");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void AppendServiceIds(StringBuilder sb, List<PartEntry> entries) {
        // 只含 Service 零件的 Id 常量表 —— 装配期校验清单 ID 时只需要「名字在不在」，
        // 不需要 PartDescriptor（含 typeof 与十几个字段）。
        // 直接构造 PartDescriptor 会解析 2000+ 个类型令牌 → 触发大批程序集加载，
        // 实测占启动 63ms；而这份 string[] 是纯字面量，取用不足 1ms。
        sb.AppendLine("    /// <summary>Service 零件的 Id 清单（纯字面量，供装配期清单校验）。</summary>");
        sb.AppendLine("    private static readonly string[] s_serviceIds = new string[] {");
        foreach (var entry in entries.Where(static e => e.Consumer is null)) {
            sb.AppendLine($"        \"{Escape(entry.Id)}\",");
        }
        sb.AppendLine("    };");
    }

    private static void AppendDescriptorEntries(StringBuilder sb, List<PartEntry> entries) {
        foreach (var entry in entries) {
            var kind = entry.Consumer is null ? "Service" : KindOf(entry.Contract);
            var contract = entry.Consumer is null
                ? "null"
                : $"\"{Escape(entry.Contract ?? string.Empty)}\"";
            var consumer = entry.Consumer is null ? "null" : $"\"{Escape(entry.Consumer)}\"";
            var nodeId = entry.NodeId is null ? "null" : $"\"{Escape(entry.NodeId)}\"";

            sb.Append("            new global::JoinCode.Abstractions.Parts.PartDescriptor(");
            sb.Append($"\"{Escape(entry.Id)}\", ");
            sb.Append($"global::JoinCode.Abstractions.Parts.PartKind.{kind}, ");
            sb.Append($"{contract}, ");
            sb.Append($"typeof({entry.TypeName}), ");
            sb.Append($"global::JoinCode.Abstractions.Attributes.ServiceLifetime.{entry.Lifetime}, ");
            sb.Append($"\"{Escape(entry.SourceAssembly)}\", ");
            sb.Append($"\"{Escape(entry.SourceFile)}\", ");
            sb.Append($"{consumer}, ");
            sb.Append($"{nodeId}),");
            sb.AppendLine();
        }
    }

    private static string KindOf(string? contract) => contract switch {
        "middleware" => "Middleware",
        "guard" => "Guard",
        "provider" => "Provider",
        "role" => "Role",
        "capability" => "Capability",
        "command-group" => "CommandGroup",
        "service" => "Service",
        _ => "Leaf"
    };

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private sealed class PartEntry {
        public string Id { get; set; }
        public string TypeName { get; }
        public INamedTypeSymbol? FactorySymbol { get; }
        public string? FactoryTypeName { get; }
        public string Lifetime { get; }
        public string SourceAssembly { get; }
        public string SourceFile { get; }
        public string? Consumer { get; }
        public string? NodeId { get; }
        public Location Location { get; }
        public string? Contract { get; set; }

        public PartEntry(
            string id, string typeName, INamedTypeSymbol? typeSymbol, string? factoryTypeName,
            string lifetime, string sourceAssembly, string sourceFile, string? consumer, string? nodeId, Location location) {
            Id = id;
            TypeName = typeName;
            FactorySymbol = typeSymbol;
            FactoryTypeName = factoryTypeName;
            Lifetime = lifetime;
            SourceAssembly = sourceAssembly;
            SourceFile = sourceFile;
            Consumer = consumer;
            NodeId = nodeId;
            Location = location;
        }
    }
}
