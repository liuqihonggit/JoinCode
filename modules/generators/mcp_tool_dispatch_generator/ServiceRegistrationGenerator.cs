
namespace McpToolDispatch.Generator;

[Generator]
public sealed class ServiceRegistrationGenerator : IIncrementalGenerator {
    private const string RegisterAttributeFullName = "JoinCode.Abstractions.Attributes.RegisterAttribute";
    private const string RegisterOptionsAttributeFullName = "JoinCode.Abstractions.Attributes.RegisterOptionsAttribute";
    private const string AllowCycleAttributeFullName = "JoinCode.Abstractions.Attributes.AllowCycleAttribute";
    private const string IHostedServiceFullName = "global::Microsoft.Extensions.Hosting.IHostedService";

    /// <summary>后台服务接口的元数据名 — 清单条目据此判定是否走 <c>AddHostedService</c>（ADR 0180）。</summary>
    private const string HostedServiceMetadataName = "Microsoft.Extensions.Hosting.IHostedService";

    /// <summary>服务装配清单的路径标记（ADR 0180：<c>resources/composition/services/*.yaml</c> 是唯一真相）。</summary>
    private const string ServiceManifestMarker = "/resources/composition/services/";

    /// <summary>服务零件 ID 前缀。</summary>
    private const string ServicePartPrefix = "service/";

    private static readonly DiagnosticDescriptor DiCycleRule = new(
        "JCC4011",
        "DI 循环依赖",
        "检测到 DI 循环依赖: {0}。请用延迟解析打破循环，或用 [AllowCycle(\"原因\")] 标记已知合法循环。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "DI 循环依赖会导致运行期容器解析时栈溢出或死锁. 编译期检测可在开发阶段立即发现问题.");

    private static readonly DiagnosticDescriptor DiDuplicateRegisterRule = new(
        "JCC4012",
        "DI 重复注册",
        "类 '{0}' 对接口 '{1}' 重复注册了 [Register]。同一接口在同一类上只能注册一次，重复注册会导致 DI 容器行为不确定。请删除多余的 [Register] 行。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "同一接口在同一类上重复 [Register] 注册会导致 DI 容器注册冲突. 编译期检测可在开发阶段立即发现问题. 对齐 ADR 0046.");

    private static readonly DiagnosticDescriptor ManifestAmbiguousInterfaceRule = new(
        "JCC4030",
        "服务清单条目的接口歧义",
        "清单条目 '{0}'（{1}）在实现类型 '{2}' 上匹配到多个同名接口。接口必须唯一可判定，禁止猜测。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "同名接口来自不同命名空间时, 选错接口会让服务解析不到想注入的类型; 应改用更明确的 ID 或拆分接口.");

    private static readonly DiagnosticDescriptor ManifestInterfaceNotFoundRule = new(
        "JCC4031",
        "服务清单条目匹配不到服务类型",
        "清单条目 '{0}'（{1}）在实现类型 '{2}' 的接口与基类里找不到同名类型。id 必须与接口/基类短名（或实现短名）一致；" +
        "无法用短名判定时请用 service: 显式写服务类型全名。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "清单是装配的唯一真相, 写错的 id 会让服务静默不注册; 编译期当场指出比运行期缺服务好查.");

    private static readonly DiagnosticDescriptor ManifestServiceNotFoundRule = new(
        "JCC4032",
        "服务清单条目的 service 无法解析",
        "清单条目 '{0}'（{1}）的 service='{2}' 无法解析为类型。必须是完整命名空间的全限定名。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "显式写死的服务类型拼错会让注册静默丢失, 编译期必须拦下.");

    public void Initialize(IncrementalGeneratorInitializationContext context) {
        // === Services ===
        // 注意: Select 返回 IncrementalValueProvider<T>（单值），直接 RegisterSourceOutput 即可，无需 Collect()
        // ADR 0180：服务清单（resources/composition/services/*.yaml）与 [Register] 同时进入；
        // 清单已声明 (实现, 零件 ID) 的条目跳过特性路径，两者并存期间不重复注册。
        var serviceManifests = context.AdditionalTextsProvider
            .Where(static file => file.Path.Replace('\\', '/').Contains(ServiceManifestMarker, StringComparison.OrdinalIgnoreCase)
                                  && file.Path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => ParseManifestFile(file.Path, file.GetText(ct)?.ToString() ?? string.Empty))
            .Collect();

        var serviceTypes = context.CompilationProvider.Combine(serviceManifests)
            .Select(static (payload, _) => {
                var (compilation, manifestFiles) = payload;
                var registerAttr = compilation.GetTypeByMetadataName(RegisterAttributeFullName);
                var allowCycleAttr = compilation.GetTypeByMetadataName(AllowCycleAttributeFullName);
                var assemblyName = compilation.AssemblyName ?? "CurrentAssembly";
                var sanitized = SanitizeAssemblyName(assemblyName);
                var isExe = compilation.Options.OutputKind == OutputKind.ConsoleApplication;
                var scanCurrentOnly = isExe || IsCurrentAssemblyScope(compilation);

                var attributeResults = new List<ServiceRegistrationInfo>();
                if (registerAttr is not null)
                    VisitNamespaces(compilation.GlobalNamespace, registerAttr, allowCycleAttr, attributeResults, assemblyName, scanCurrentOnly);

                var diagnostics = new List<Diagnostic>();
                var merged = MergeManifestRegistrations(
                    compilation, attributeResults, manifestFiles, allowCycleAttr,
                    assemblyName, scanCurrentOnly, diagnostics);

                return new ServiceGenerationContext(sanitized, merged, diagnostics.ToImmutableArray());
            });

        context.RegisterSourceOutput(serviceTypes, static (ctx, c) => {
            foreach (var diagnostic in c.Diagnostics) ctx.ReportDiagnostic(diagnostic);
            GenerateRegistrationCode(ctx, c.SanitizedAssemblyName, c.Services);
        });

        // === Options ===
        var optionsRegistrations = context.CompilationProvider
            .Select(static (compilation, _) => {
                var optionsAttr = compilation.GetTypeByMetadataName(RegisterOptionsAttributeFullName);
                    var assemblyName = compilation.AssemblyName ?? "CurrentAssembly";
                    var sanitized = SanitizeAssemblyName(assemblyName);
                    var isExe = compilation.Options.OutputKind == OutputKind.ConsoleApplication;
                    var scanCurrentOnly = isExe || IsCurrentAssemblyScope(compilation);

                    var results = new List<OptionsRegistration>();
                    if (optionsAttr is not null)
                        VisitNamespacesForOptions(compilation.GlobalNamespace, optionsAttr, results, assemblyName, scanCurrentOnly);

                return new OptionsGenerationContext(sanitized, results.ToImmutableArray());
            });

        context.RegisterSourceOutput(optionsRegistrations, static (ctx, c) => {
            GenerateOptionsRegistrationCode(ctx, c.SanitizedAssemblyName, c.Registrations);
        });
    }

    /// <summary>解析单个清单文件（文件名用于诊断与零件目录来源展示）。</summary>
    private static (string FileName, List<ServiceManifestYaml.Part> Parts) ParseManifestFile(string path, string text) {
        var normalized = path.Replace('\\', '/');
        var lastSlash = normalized.LastIndexOf('/');
        var fileName = lastSlash >= 0 && lastSlash < normalized.Length - 1 ? normalized.Substring(lastSlash + 1) : normalized;
        return (fileName, ServiceManifestYaml.Parse(text, fileName));
    }

    /// <summary>
    /// 把服务清单条目并入特性扫描结果（ADR 0180）。
    /// <para>
    /// 并存期语义：清单声明了 <c>type:</c> 的 (实现, 零件 ID) 从清单产出注册，特性路径跳过同一对，
    /// 其余特性注册原样保留 —— 这样只升级部分 YAML 文件时，未升级的条目行为完全不变。
    /// </para>
    /// <para>
    /// 清单未写 <c>lifetime:</c> 时沿用特性声明值（没有特性条目才回落 singleton），
    /// 避免阶段 A 试点把非单例服务悄悄改成单例。
    /// </para>
    /// </summary>
    private static ImmutableArray<ServiceRegistrationInfo> MergeManifestRegistrations(
        Compilation compilation,
        List<ServiceRegistrationInfo> attributeResults,
        ImmutableArray<(string FileName, List<ServiceManifestYaml.Part> Parts)> manifestFiles,
        INamedTypeSymbol? allowCycleAttr,
        string assemblyName,
        bool filterByCurrentAssembly,
        List<Diagnostic> diagnostics) {
        if (manifestFiles.IsDefaultOrEmpty) return attributeResults.ToImmutableArray();

        var attributeLifetimes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var info in attributeResults) {
            foreach (var registration in info.Registrations) {
                if (registration.InterfaceName is null) continue;
                attributeLifetimes[info.ImplementationName + "|" + registration.InterfaceName] = registration.Lifetime;
            }
        }

        var declaredPairs = new HashSet<string>(StringComparer.Ordinal);
        var manifestResults = new List<ServiceRegistrationInfo>();

        foreach (var file in manifestFiles.OrderBy(static f => f.FileName, StringComparer.Ordinal)) {
            foreach (var part in file.Parts) {
                if (part.Type is null) continue;
                if (!part.Id.StartsWith(ServicePartPrefix, StringComparison.Ordinal)) continue;
                var shortName = part.Id.Substring(ServicePartPrefix.Length);
                if (shortName.Length == 0) continue;

                var typeSymbol = compilation.GetTypeByMetadataName(part.Type.Trim());
                // 解析不到 = 该类型在别的程序集，由能看见它的编译单元负责（ADR 0180 §2.5）。
                if (typeSymbol is null) continue;
                if (filterByCurrentAssembly && !IsFromCurrentAssembly(typeSymbol, assemblyName)) continue;

                var implementationName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var location = typeSymbol.Locations.FirstOrDefault();
                var hasAllowCycle = allowCycleAttr is not null
                    && typeSymbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, allowCycleAttr));

                // 后台服务：零件 ID 用实现短名（ADR 0179），注册走 AddHostedService。
                var isHosted = typeSymbol.AllInterfaces.Any(i =>
                    string.Equals(i.ToDisplayString(), HostedServiceMetadataName, StringComparison.Ordinal));
                if (isHosted) {
                    var hostedPartId = ServicePartPrefix + typeSymbol.Name;
                    declaredPairs.Add(implementationName + "|" + hostedPartId);
                    manifestResults.Add(new ServiceRegistrationInfo(
                        implementationName,
                        typeSymbol.ContainingAssembly?.Name ?? assemblyName,
                        new List<ServiceRegistration> {
                            new(IHostedServiceFullName, ResolveLifetime(part, implementationName, IHostedServiceFullName, attributeLifetimes))
                        },
                        ExtractConstructorDependencies(typeSymbol),
                        location,
                        hasAllowCycle));
                    continue;
                }

                string serviceTypeName;
                if (part.Service is not null) {
                    var explicitType = compilation.GetTypeByMetadataName(part.Service.Trim());
                    if (explicitType is null) {
                        diagnostics.Add(Diagnostic.Create(ManifestServiceNotFoundRule, location ?? Location.None, part.Id, file.FileName, part.Service));
                        continue;
                    }
                    serviceTypeName = explicitType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                } else {
                    var matches = FindServiceTypeCandidates(typeSymbol, shortName);
                    if (matches.Count == 0) {
                        diagnostics.Add(Diagnostic.Create(ManifestInterfaceNotFoundRule, location ?? Location.None, part.Id, file.FileName, typeSymbol.Name));
                        continue;
                    }
                    var picked = PickUniqueServiceType(typeSymbol, matches);
                    if (picked is null) {
                        diagnostics.Add(Diagnostic.Create(ManifestAmbiguousInterfaceRule, location ?? Location.None, part.Id, file.FileName, typeSymbol.Name));
                        continue;
                    }
                    serviceTypeName = picked.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                }

                declaredPairs.Add(implementationName + "|" + part.Id);
                manifestResults.Add(new ServiceRegistrationInfo(
                    implementationName,
                    typeSymbol.ContainingAssembly?.Name ?? assemblyName,
                    new List<ServiceRegistration> {
                        new(serviceTypeName, ResolveLifetime(part, implementationName, serviceTypeName, attributeLifetimes))
                    },
                    ExtractConstructorDependencies(typeSymbol),
                    location,
                    hasAllowCycle));
            }
        }

        if (declaredPairs.Count == 0) return attributeResults.ToImmutableArray();

        // 特性路径去重：清单已声明的那一对不再由特性注册；同实现剩下来的接口继续保留。
        var merged = new List<ServiceRegistrationInfo>(attributeResults.Count + manifestResults.Count);
        foreach (var info in attributeResults) {
            var kept = new List<ServiceRegistration>();
            foreach (var registration in info.Registrations) {
                var partId = registration.InterfaceName == IHostedServiceFullName
                    ? ServicePartPrefix + GetShortTypeName(info.ImplementationName)
                    : ServicePartPrefix + GetShortTypeName(registration.InterfaceName ?? info.ImplementationName);
                if (declaredPairs.Contains(info.ImplementationName + "|" + partId)) continue;
                kept.Add(registration);
            }
            if (kept.Count == 0) continue;
            merged.Add(kept.Count == info.Registrations.Count
                ? info
                : new ServiceRegistrationInfo(info.ImplementationName, info.AssemblyName, kept, info.ConstructorDependencies, info.Location, info.HasAllowCycle));
        }

        merged.AddRange(manifestResults);
        return merged.ToImmutableArray();
    }

    /// <summary>
    /// 按 id 短名在实现类型的「接口 + 基类链」里找候选服务类型。
    /// <para>基类也要算：<c>[Register(typeof(MapRegistry&lt;string, PluginCommandDefinition&gt;))]</c>
    /// 这类注册的服务类型是闭合泛型基类，只扫接口会漏掉它。</para>
    /// </summary>
    private static List<ITypeSymbol> FindServiceTypeCandidates(INamedTypeSymbol implementation, string shortName) {
        var matches = new List<ITypeSymbol>();
        foreach (var iface in implementation.AllInterfaces) {
            if (string.Equals(iface.Name, shortName, StringComparison.Ordinal)) matches.Add(iface);
        }

        for (var baseType = implementation.BaseType;
             baseType is not null && baseType.SpecialType != SpecialType.System_Object;
             baseType = baseType.BaseType) {
            if (string.Equals(baseType.Name, shortName, StringComparison.Ordinal)) matches.Add(baseType);
        }

        // 兜底：id 就是实现短名 → 自注册（生成器随后发 Add<T, T>）。
        if (matches.Count == 0 && string.Equals(implementation.Name, shortName, StringComparison.Ordinal))
            matches.Add(implementation);
        return matches;
    }

    /// <summary>
    /// 同名候选消歧：优先实现自身命名空间里的类型，其次非泛型接口，最后同程序集；
    /// 仍不唯一时返回 <see langword="null"/>，由 JCC4030 让作者用 <c>service:</c> 显式指定。
    /// </summary>
    private static ITypeSymbol? PickUniqueServiceType(INamedTypeSymbol implementation, List<ITypeSymbol> matches) {
        if (matches.Count == 1) return matches[0];

        var sameNamespace = matches
            .Where(m => SymbolEqualityComparer.Default.Equals(m.ContainingNamespace, implementation.ContainingNamespace))
            .ToList();
        if (sameNamespace.Count == 1) return sameNamespace[0];
        var candidates = sameNamespace.Count > 1 ? sameNamespace : matches;

        var nonGeneric = candidates.Where(m => m is INamedTypeSymbol { Arity: 0 }).ToList();
        if (nonGeneric.Count == 1) return nonGeneric[0];
        var remaining = nonGeneric.Count > 1 ? nonGeneric : candidates;

        var sameAssembly = remaining
            .Where(m => SymbolEqualityComparer.Default.Equals(m.ContainingAssembly, implementation.ContainingAssembly))
            .ToList();
        return sameAssembly.Count == 1 ? sameAssembly[0] : null;
    }

    /// <summary>清单生命周期解析：未写时沿用特性声明值，最终回落 singleton。</summary>
    private static int ResolveLifetime(
        ServiceManifestYaml.Part part,
        string implementationName,
        string interfaceName,
        Dictionary<string, int> attributeLifetimes) {
        if (!string.IsNullOrWhiteSpace(part.Lifetime)) {
            switch (part.Lifetime!.Trim().ToLowerInvariant()) {
                case "scoped": return LifetimeScoped;
                case "transient": return LifetimeTransient;
                default: return LifetimeSingleton;
            }
        }
        return attributeLifetimes.TryGetValue(implementationName + "|" + interfaceName, out var lifetime)
            ? lifetime
            : LifetimeSingleton;
    }

    /// <summary>
    /// 将程序集名称清理为合法的 C# 标识符片段（用于拼接方法名）。
    /// 例: "JoinCode" → "JoinCode"；"My.Lib" → "MyLib"；"a-b" → "aB"
    /// </summary>
    private static string SanitizeAssemblyName(string? assemblyName) {
        if (assemblyName is null)
            throw new ArgumentNullException(nameof(assemblyName));

        if (string.IsNullOrEmpty(assemblyName))
            return "CurrentAssembly";

        var sb = new StringBuilder(assemblyName.Length);
        var capitalizeNext = false;
        for (var i = 0; i < assemblyName.Length; i++) {
            var ch = assemblyName[i];
            if (char.IsLetterOrDigit(ch) || ch == '_') {
                if (capitalizeNext) {
                    sb.Append(char.ToUpperInvariant(ch));
                    capitalizeNext = false;
                } else {
                    sb.Append(ch);
                }
            } else {
                capitalizeNext = true;
            }
        }

        var result = sb.ToString();
        if (result.Length == 0)
            return "CurrentAssembly";

        // 首字符不能是数字
        if (char.IsDigit(result[0]))
            result = "A" + result;

        // 首字符统一大写，保证生成的方法名符合 PascalCase 约定
        result = char.ToUpperInvariant(result[0]) + result.Substring(1);

        return result;
    }

    /// <summary>
    /// 判断类型是否属于当前程序集。
    /// </summary>
    private static bool IsFromCurrentAssembly(INamedTypeSymbol typeSymbol, string currentAssemblyName) {
        return string.Equals(typeSymbol.ContainingAssembly?.Name, currentAssemblyName, System.StringComparison.Ordinal);
    }

    /// <summary>
    /// 判断程序集是否声明了 AssemblyMetadata("AutoRegisterScope", "CurrentAssembly") — 显式限定生成器只扫描自身程序集。
    /// <para>用于启用生成器的聚合库（如 JoinCode.Engine）：其引用闭包内的子系统类型已由各聚合方注册，</para>
    /// <para>聚合库再扫全部会产生重复注册（枚举接口多实现叠加导致 hook 双执行）与跨程序集 internal 可见性错误（CS0122）。</para>
    /// </summary>
    private static bool IsCurrentAssemblyScope(Compilation compilation) {
        foreach (var attr in compilation.Assembly.GetAttributes()) {
            if (attr.ConstructorArguments.Length != 2) continue;
            if (!string.Equals(attr.AttributeClass?.ToDisplayString(), "System.Reflection.AssemblyMetadataAttribute", System.StringComparison.Ordinal)) continue;
            var key = attr.ConstructorArguments[0].Value as string;
            var value = attr.ConstructorArguments[1].Value as string;
            if (key == "AutoRegisterScope" && value == "CurrentAssembly") return true;
        }
        return false;
    }

    private static void VisitNamespaces(
        INamespaceSymbol namespaceSymbol,
        INamedTypeSymbol? registerAttr,
        INamedTypeSymbol? allowCycleAttr,
        List<ServiceRegistrationInfo> results,
        string currentAssemblyName,
        bool filterByCurrentAssembly) {
        foreach (var member in namespaceSymbol.GetMembers()) {
            if (member is INamespaceSymbol childNamespace)
                VisitNamespaces(childNamespace, registerAttr, allowCycleAttr, results, currentAssemblyName, filterByCurrentAssembly);
            else if (member is INamedTypeSymbol typeSymbol) {
                // Exe 项目与声明 AutoRegisterScope=CurrentAssembly 的聚合库仅扫描自身程序集：
                // - Exe 避免与被引用库项目生成的同名方法产生 CS0121 歧义
                // - 聚合库（如 JoinCode.Engine）避免与各聚合方重复注册 + 跨程序集 internal 可见性错误
                // 其余库项目扫描全部类型（含引用程序集），因为依赖的子系统库未启用生成器
                if (filterByCurrentAssembly && !IsFromCurrentAssembly(typeSymbol, currentAssemblyName))
                    continue;

                var registrations = ExtractRegistrations(typeSymbol, registerAttr);
                if (registrations.Count > 0) {
                    var constructorDeps = ExtractConstructorDependencies(typeSymbol);
                    var location = typeSymbol.Locations.FirstOrDefault();
                    var hasAllowCycle = typeSymbol.GetAttributes()
                        .Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, allowCycleAttr));
                    results.Add(new ServiceRegistrationInfo(
                        typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        typeSymbol.ContainingAssembly?.Name ?? "",
                        registrations,
                        constructorDeps,
                        location,
                        hasAllowCycle));
                }
            }
        }
    }

    /// <summary>
    /// 提取类型的构造函数依赖（用于编译期 DI 循环依赖检测）。
    /// 仅扫描 public/internal 构造函数的参数，跳过 Error 类型。
    /// </summary>
    private static List<ConstructorDependency> ExtractConstructorDependencies(INamedTypeSymbol typeSymbol) {
        var deps = new List<ConstructorDependency>();
        foreach (var ctor in typeSymbol.Constructors) {
            if (ctor.DeclaredAccessibility != Accessibility.Public &&
                ctor.DeclaredAccessibility != Accessibility.Internal)
                continue;

            foreach (var param in ctor.Parameters) {
                if (param.Type.TypeKind == TypeKind.Error)
                    continue;

                var typeName = param.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var isOptional = param.HasExplicitDefaultValue ||
                    param.NullableAnnotation == NullableAnnotation.Annotated;
                deps.Add(new ConstructorDependency(typeName, isOptional));
            }
        }
        return deps;
    }

    private static List<ServiceRegistration> ExtractRegistrations(
        INamedTypeSymbol typeSymbol,
        INamedTypeSymbol? registerAttr) {
        var results = new List<ServiceRegistration>();

        if (registerAttr is null)
            return results;

        // 防御性检查：只保留直接标注在当前类型声明语法节点上的 [Register] 特性
        // 避免同文件多类场景下 Roslyn GetAttributes() 返回其他类的特性
        var typeDeclSpans = typeSymbol.DeclaringSyntaxReferences
            .Select(r => (tree: r.SyntaxTree, span: r.Span))
            .ToList();

        foreach (var attr in typeSymbol.GetAttributes().Where(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, registerAttr))) {
            // 验证 [Register] 的语法位置在当前类型声明的范围内
            if (attr.ApplicationSyntaxReference is { } attrRef) {
                var attrSpan = attrRef.Span;
                var attrTree = attrRef.SyntaxTree;
                var belongsToType = typeDeclSpans.Any(t =>
                    t.tree == attrTree && t.span.Contains(attrSpan));
                if (!belongsToType)
                    continue;
            }

            // [Register(typeof(IFoo), ServiceLifetime.Xxx)] — 双参数构造函数
            // 第一个参数: 接口类型 (Type), 第二个参数: 生命周期 (ServiceLifetime enum → int)
            var interfaceType = attr.ConstructorArguments.ElementAtOrDefault(0);
            var lifetimeArg = attr.ConstructorArguments.ElementAtOrDefault(1);

            if (interfaceType.Value is INamedTypeSymbol typeSym && lifetimeArg.Value is int lifetime) {
                var typeName = typeSym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                results.Add(new ServiceRegistration(typeName, lifetime));
            }
        }

        return results;
    }

    private static void GenerateRegistrationCode(SourceProductionContext context, string sanitizedAssemblyName, ImmutableArray<ServiceRegistrationInfo> services) {
        // 编译期 DI 循环依赖检测
        DetectCyclesAndReport(context, services);

        // 编译期 DI 重复注册检测
        DetectDuplicateRegistrationsAndReport(context, services);

        // 按实现类型分组，每个实现类型只注册一次
        var groupedByImpl = services
            .GroupBy(s => s.ImplementationName)
            .Select(g => new {
                ImplementationName = g.Key,
                Registrations = g.SelectMany(s => s.Registrations).ToList()
            })
            .OrderBy(g => g.ImplementationName)
            .ToList();

        var hasHostedServices = groupedByImpl.Any(g =>
            g.Registrations.Any(r => r.InterfaceName == IHostedServiceFullName));

        var methodName = $"Add{sanitizedAssemblyName}AutoRegisteredServices";

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using Microsoft.Extensions.DependencyInjection;");
        if (hasHostedServices)
            sb.AppendLine("using Microsoft.Extensions.Hosting;");
        sb.AppendLine();
        sb.AppendLine("namespace Core.DependencyInjection;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// DI 服务注册入口（由源码生成器 McpToolDispatchGenerator.ServiceRegistrationGenerator 生成）");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static partial class ServiceRegistration");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// 自动注册 {sanitizedAssemblyName} 程序集中扫描到的服务（由源码生成器 McpToolDispatchGenerator.ServiceRegistrationGenerator 生成）。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"services\">DI 容器。</param>");
        sb.AppendLine("    /// <returns>已注册服务的 <see cref=\"IServiceCollection\"/> 实例。</returns>");
        sb.AppendLine($"    public static IServiceCollection {methodName}(this IServiceCollection services)");
        sb.AppendLine("    {");

        // 程序集并行预加载 — 避免创建 ServiceDescriptor 时串行触发 35+ 程序集加载（每个 ~100ms I/O）
        var assemblyNames = services
            .Select(s => s.AssemblyName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct()
            .OrderBy(name => name)
            .ToList();

        if (assemblyNames.Count > 0) {
            sb.AppendLine("        // 并行预加载程序集 — 避免创建 ServiceDescriptor 时串行触发程序集加载");
            sb.AppendLine("        var assembliesToPreload = new string[]");
            sb.AppendLine("        {");
            foreach (var name in assemblyNames) {
                sb.AppendLine($"            \"{name}\",");
            }
            sb.AppendLine("        };");
            sb.AppendLine("        System.Threading.Tasks.Parallel.ForEach(assembliesToPreload, name =>");
            sb.AppendLine("        {");
            sb.AppendLine("            try { System.Reflection.Assembly.Load(name); } catch { }");
            sb.AppendLine("        });");
        }

        // HostedService 单独处理（需要 AddHostedService 扩展方法）
        // ADR 0178 D5（TASK167）：后台服务是「禁用即功能消失」的典型对象，同样过策略判定。
        foreach (var group in groupedByImpl) {
            var hasHosted = group.Registrations.Any(r => r.InterfaceName == IHostedServiceFullName);
            if (hasHosted) {
                var hostedPartId = "service/" + GetShortTypeName(group.ImplementationName);
                sb.AppendLine($"        if (global::JoinCode.Abstractions.Parts.ServicePartPolicy.IsEnabled(\"{hostedPartId}\"))");
                sb.AppendLine($"            services.AddHostedService<{group.ImplementationName}>();");
                sb.AppendLine($"        else");
                sb.AppendLine($"            {DisabledTrace}(services, \"{hostedPartId}\");");
            }
        }

        // 批量注册：ServiceDescriptor 数组 + foreach Add，减少 1359 次 services.Add*() 多层方法调用开销。
        // 每条带 partId（ADR 0178 D5）：禁用与生命周期覆盖都在这里生效，装配层不再出现第二个开关点。
        sb.AppendLine("        var descriptors = new (string PartId, ServiceDescriptor Descriptor)[]");
        sb.AppendLine("        {");

        foreach (var group in groupedByImpl) {
            var implementationName = group.ImplementationName;
            var regs = group.Registrations;

            var nonHostedRegs = regs.Where(r => r.InterfaceName != IHostedServiceFullName).ToList();

            var primaryInterface = nonHostedRegs
                .FirstOrDefault(r => r.InterfaceName is not null && r.InterfaceName != implementationName);

            if (primaryInterface is not null) {
                var sdMethodName = primaryInterface.Lifetime switch {
                    LifetimeTransient => "Transient",
                    LifetimeScoped => "Scoped",
                    _ => "Singleton"
                };

                var primaryPartId = PartIdOf(primaryInterface.InterfaceName ?? implementationName);
                sb.AppendLine($"            (\"{primaryPartId}\", ServiceDescriptor.{sdMethodName}<{implementationName}, {implementationName}>()),");

                var registeredInterfaces = new HashSet<string>();
                foreach (var reg in nonHostedRegs) {
                    if (reg.InterfaceName is null || reg.InterfaceName == implementationName)
                        continue;

                    if (!registeredInterfaces.Add(reg.InterfaceName))
                        continue;

                    var regSdMethodName = reg.Lifetime switch {
                        LifetimeTransient => "Transient",
                        LifetimeScoped => "Scoped",
                        _ => "Singleton"
                    };

                    var shortName = GetShortTypeName(reg.InterfaceName);
                    sb.AppendLine($"            (\"{PartIdOf(reg.InterfaceName)}\",");
                    sb.AppendLine("#if DEBUG");
                    sb.AppendLine($"            ServiceDescriptor.{regSdMethodName}<{reg.InterfaceName}>(static sp =>");
                    sb.AppendLine("            {");
                    sb.AppendLine($"                if (System.Environment.GetEnvironmentVariable(\"JCC_DI_TRACE\") == \"1\")");
                    sb.AppendLine($"                    System.Console.Error.WriteLine(\"[DI] + {shortName}\");");
                    sb.AppendLine($"                var svc = sp.GetRequiredService<{implementationName}>();");
                    sb.AppendLine($"                if (System.Environment.GetEnvironmentVariable(\"JCC_DI_TRACE\") == \"1\")");
                    sb.AppendLine($"                    System.Console.Error.WriteLine(\"[DI] - {shortName}\");");
                    sb.AppendLine("                return svc;");
                    sb.AppendLine($"            }})),");
                    sb.AppendLine("#else");
                    sb.AppendLine($"            ServiceDescriptor.{regSdMethodName}<{reg.InterfaceName}>(static sp => sp.GetRequiredService<{implementationName}>())),");
                    sb.AppendLine("#endif");
                }
            } else {
                var lifetime = regs.FirstOrDefault()?.Lifetime ?? LifetimeSingleton;
                var sdMethodName = lifetime switch {
                    LifetimeTransient => "Transient",
                    LifetimeScoped => "Scoped",
                    _ => "Singleton"
                };
                sb.AppendLine($"            (\"{PartIdOf(implementationName)}\", ServiceDescriptor.{sdMethodName}<{implementationName}, {implementationName}>()),");
            }
        }

        sb.AppendLine("        };");
        sb.AppendLine("        foreach (var (partId, descriptor) in descriptors)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (!global::JoinCode.Abstractions.Parts.ServicePartPolicy.IsEnabled(partId))");
        sb.AppendLine("            {");
        sb.AppendLine($"                {DisabledTrace}(services, partId);");
        sb.AppendLine("                continue;");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            var lifetime = global::JoinCode.Abstractions.Parts.ServicePartPolicy.LifetimeOverride(partId);");
        sb.AppendLine("            services.Add(lifetime is null ? descriptor : WithPartLifetime(descriptor, lifetime.Value));");
        sb.AppendLine("        }");
        sb.AppendLine("        return services;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>禁用打点 —— 只在 JCC_DEBUGLOG=1 下输出，避免污染正常启动日志。</summary>");
        sb.AppendLine("    /// <param name=\"services\">DI 容器（占位，保持调用点一致）。</param>");
        sb.AppendLine("    /// <param name=\"partId\">被禁用的服务零件 ID。</param>");
        sb.AppendLine("    private static void " + DisabledTrace + "(IServiceCollection services, string partId)");
        sb.AppendLine("    {");
        sb.AppendLine("        _ = services;");
        sb.AppendLine("        if (System.Environment.GetEnvironmentVariable(\"JCC_DEBUGLOG\") != \"1\") return;");
        sb.AppendLine("        System.Console.Error.WriteLine(\"[SERVICE-PART] disabled=\" + partId + \" reason=\" +");
        sb.AppendLine("            (global::JoinCode.Abstractions.Parts.ServicePartPolicy.ReasonOf(partId) ?? \"(未写)\"));");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>按 YAML 覆盖重建描述符（只换生命周期，注册表达式不变）。</summary>");
        sb.AppendLine("    /// <param name=\"descriptor\">原描述符。</param>");
        sb.AppendLine("    /// <param name=\"lifetime\">覆盖后的生命周期。</param>");
        sb.AppendLine("    /// <returns>新的描述符；实例注册无法改生命周期，原样返回。</returns>");
        sb.AppendLine("    private static ServiceDescriptor WithPartLifetime(ServiceDescriptor descriptor,");
        sb.AppendLine("        global::JoinCode.Abstractions.Attributes.ServiceLifetime lifetime)");
        sb.AppendLine("    {");
        sb.AppendLine("        var mapped = lifetime switch");
        sb.AppendLine("        {");
        sb.AppendLine("            global::JoinCode.Abstractions.Attributes.ServiceLifetime.Scoped => ServiceLifetime.Scoped,");
        sb.AppendLine("            global::JoinCode.Abstractions.Attributes.ServiceLifetime.Transient => ServiceLifetime.Transient,");
        sb.AppendLine("            _ => ServiceLifetime.Singleton");
        sb.AppendLine("        };");
        sb.AppendLine("        if (descriptor.ImplementationType is not null)");
        sb.AppendLine("            return new ServiceDescriptor(descriptor.ServiceType, descriptor.ImplementationType, mapped);");
        sb.AppendLine("        if (descriptor.ImplementationFactory is not null)");
        sb.AppendLine("            return new ServiceDescriptor(descriptor.ServiceType, descriptor.ImplementationFactory, mapped);");
        sb.AppendLine("        return descriptor;");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("GeneratedServiceRegistration.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    /// <summary>
    /// 服务零件 ID：<c>service/{接口短名}</c>（无接口时用实现短名）。
    /// <para>
    /// ADR 0178 D5：YAML 里的 ID 必须与之一致。注意与零件目录（<c>PartCatalogGenerator</c>）的两趟消歧
    /// 有意不同 —— 目录在「最宽闭包」里能判出「同接口多实现」并追加 <c>/{实现}</c>，
    /// 而生成器只扫本程序集闭包，同一接口在不同程序集里可能被判成 1 个或 2 个实现，
    /// 用计数结果当 ID 会让同一服务的 ID 随编译单元漂移。因此这里固定用接口短名：
    /// YAML 写 <c>service/IFoo</c> 表示「这个接口的全部实现」，语义稳定且可预测。
    /// </para>
    /// </summary>
    private static string PartIdOf(string typeName) => "service/" + GetShortTypeName(typeName);

    /// <summary>生成代码里「禁用打点」辅助方法名（各程序集同名，互不冲突：都在各自的 ServiceRegistration 里）。</summary>
    private const string DisabledTrace = "NoteDisabledPart";

    /// <summary>
    /// 从完整限定类型名中提取短名称（用于 DI 日志输出）
    /// 例如: "global::JoinCode.Abstractions.Interfaces.IQueryService" → "IQueryService"
    /// </summary>
    private static string GetShortTypeName(string fullName) {
        if (fullName is null)
            throw new ArgumentNullException(nameof(fullName));

        if (fullName.Length == 0)
            return "Unknown";
        var name = fullName;
        // 去掉 global:: 前缀
        if (name.StartsWith("global::"))
            name = name.Substring("global::".Length);
        // 取最后一个 . 之后的部分
        var lastDot = name.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < name.Length - 1)
            name = name.Substring(lastDot + 1);
        return name;
    }

    /// <summary>
    /// 编译期 DI 重复注册检测：同一类对同一接口多次 [Register] 注册时报错。
    /// </summary>
    private static void DetectDuplicateRegistrationsAndReport(SourceProductionContext context, ImmutableArray<ServiceRegistrationInfo> services) {
        foreach (var info in services) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reg in info.Registrations) {
                if (reg.InterfaceName is null) continue;
                if (!seen.Add(reg.InterfaceName)) {
                    var implShortName = info.ImplementationName;
                    var lastDot = implShortName.LastIndexOf('.');
                    if (lastDot >= 0 && lastDot < implShortName.Length - 1)
                        implShortName = implShortName.Substring(lastDot + 1);

                    var ifaceShortName = reg.InterfaceName;
                    lastDot = ifaceShortName.LastIndexOf('.');
                    if (lastDot >= 0 && lastDot < ifaceShortName.Length - 1)
                        ifaceShortName = ifaceShortName.Substring(lastDot + 1);

                    var location = info.Location ?? Location.None;
                    context.ReportDiagnostic(Diagnostic.Create(DiDuplicateRegisterRule, location, implShortName, ifaceShortName));
                }
            }
        }
    }

    /// <summary>
    /// 编译期 DI 循环依赖检测：基于 DFS 三色标记法（白=未访问，灰=正在访问，黑=已完成）。
    /// 构建实现类型间的邻接表（接口依赖映射为实现类型，跳过可选依赖），
    /// 发现灰节点即存在环。环中任一类型标注 [AllowCycle] 则豁免，否则报 Diagnostic。
    /// </summary>
    private static void DetectCyclesAndReport(
        SourceProductionContext context,
        ImmutableArray<ServiceRegistrationInfo> services) {
        // 构建接口→实现映射
        var interfaceToImpl = new Dictionary<string, string>();
        foreach (var svc in services) {
            foreach (var reg in svc.Registrations) {
                if (reg.InterfaceName is not null && reg.InterfaceName != svc.ImplementationName)
                    interfaceToImpl[reg.InterfaceName] = svc.ImplementationName;
            }
        }

        // 所有实现类型集合
        var allImpls = new HashSet<string>(services.Select(s => s.ImplementationName));

        // 构建邻接表：实现类型 → 依赖的实现类型
        var adjacency = new Dictionary<string, List<string>>();
        var locationMap = new Dictionary<string, Location?>();
        var allowCycleSet = new HashSet<string>();

        foreach (var svc in services) {
            var implName = svc.ImplementationName;
            if (!adjacency.ContainsKey(implName))
                adjacency[implName] = new List<string>();
            locationMap[implName] = svc.Location;
            if (svc.HasAllowCycle)
                allowCycleSet.Add(implName);

            foreach (var dep in svc.ConstructorDependencies) {
                if (dep.IsOptional)
                    continue;

                // 将接口依赖替换为实现类型
                var depImpl = dep.DependencyType;
                if (interfaceToImpl.TryGetValue(dep.DependencyType, out var impl))
                    depImpl = impl;

                // 只关注DI服务之间的依赖
                if (allImpls.Contains(depImpl))
                    adjacency[implName].Add(depImpl);
            }
        }

        // DFS三色标记检测环
        var color = new Dictionary<string, int>();
        foreach (var node in adjacency.Keys)
            color[node] = 0;

        var reportedCycles = new HashSet<string>();
        foreach (var node in adjacency.Keys) {
            int nodeColor;
            color.TryGetValue(node, out nodeColor);
            if (nodeColor == 0) {
                var path = new List<string>();
                DfsCycle(node, adjacency, color, path, context, locationMap, allowCycleSet, reportedCycles);
            }
        }
    }

    /// <summary>
    /// DFS 三色标记递归：0=白未访问，1=灰正在访问，2=黑已完成。
    /// 遇到灰节点表示发现环，提取环路径并检查 [AllowCycle] 豁免。
    /// </summary>
    private static void DfsCycle(
        string node,
        Dictionary<string, List<string>> adjacency,
        Dictionary<string, int> color,
        List<string> path,
        SourceProductionContext context,
        Dictionary<string, Location?> locationMap,
        HashSet<string> allowCycleSet,
        HashSet<string> reportedCycles) {
        color[node] = 1; // 灰
        path.Add(node);

        if (adjacency.TryGetValue(node, out var neighbors)) {
            foreach (var neighbor in neighbors) {
                int neighborColor;
                color.TryGetValue(neighbor, out neighborColor);
                if (neighborColor == 1) // 遇到灰节点 = 发现环
                {
                    // 提取环：从path中找到neighbor的位置到当前
                    var cycleStart = path.IndexOf(neighbor);
                    var cycle = path.Skip(cycleStart).ToList();

                    // 检查[AllowCycle]豁免
                    var hasAllowCycle = cycle.Any(n => allowCycleSet.Contains(n));
                    if (!hasAllowCycle) {
                        // 去重
                        var normalized = NormalizeCycleKey(cycle);
                        if (reportedCycles.Add(normalized)) {
                            var cycleStr = string.Join(" → ", cycle) + " → " + cycle[0];
                            var location = cycle.Select(n => locationMap[n]).FirstOrDefault(l => l is not null) ?? Location.None;
                            context.ReportDiagnostic(Diagnostic.Create(DiCycleRule, location, cycleStr));
                        }
                    }
                } else if (neighborColor == 0) // 白节点，继续DFS
                  {
                    DfsCycle(neighbor, adjacency, color, path, context, locationMap, allowCycleSet, reportedCycles);
                }
            }
        }

        path.RemoveAt(path.Count - 1);
        color[node] = 2; // 黑
    }

    /// <summary>
    /// 环路径规范化：将环旋转到最小元素开头，用于去重（同一环不同起点只报一次）。
    /// </summary>
    private static string NormalizeCycleKey(List<string> cycle) {
        var minIdx = 0;
        for (var i = 1; i < cycle.Count; i++) {
            if (string.CompareOrdinal(cycle[i], cycle[minIdx]) < 0)
                minIdx = i;
        }
        var rotated = new string[cycle.Count];
        for (var i = 0; i < cycle.Count; i++)
            rotated[i] = cycle[(minIdx + i) % cycle.Count];
        return string.Join("->", rotated);
    }



    // 与 JoinCode.Abstractions.Attributes.ServiceLifetime 对齐的常量值
    // Singleton=0, Scoped=1, Transient=2
    private const int LifetimeSingleton = 0;
    private const int LifetimeScoped = 1;
    private const int LifetimeTransient = 2;

    private sealed class ServiceRegistration {
        public string? InterfaceName { get; }
        public int Lifetime { get; }

        public ServiceRegistration(string? interfaceName, int lifetime) {
            InterfaceName = interfaceName;
            Lifetime = lifetime;
        }
    }

    private sealed class ServiceRegistrationInfo {
        public string ImplementationName { get; }
        public string AssemblyName { get; }
        public List<ServiceRegistration> Registrations { get; }
        public List<ConstructorDependency> ConstructorDependencies { get; }
        public Location? Location { get; }
        public bool HasAllowCycle { get; }

        public ServiceRegistrationInfo(
            string implementationName,
            string assemblyName,
            List<ServiceRegistration> registrations,
            List<ConstructorDependency> constructorDependencies,
            Location? location,
            bool hasAllowCycle) {
            ImplementationName = implementationName;
            AssemblyName = assemblyName;
            Registrations = registrations;
            ConstructorDependencies = constructorDependencies;
            Location = location;
            HasAllowCycle = hasAllowCycle;
        }
    }

    /// <summary>
    /// 构造函数依赖项：依赖类型名 + 是否可选（有默认值或可空标注视为可选，环检测时跳过可选依赖）。
    /// </summary>
    private sealed class ConstructorDependency {
        public string DependencyType { get; }
        public bool IsOptional { get; }

        public ConstructorDependency(string dependencyType, bool isOptional) {
            DependencyType = dependencyType;
            IsOptional = isOptional;
        }
    }



    private static void VisitNamespacesForOptions(
        INamespaceSymbol namespaceSymbol,
        INamedTypeSymbol optionsAttr,
        List<OptionsRegistration> results,
        string currentAssemblyName,
        bool filterByCurrentAssembly) {
        foreach (var member in namespaceSymbol.GetMembers()) {
            if (member is INamespaceSymbol childNamespace)
                VisitNamespacesForOptions(childNamespace, optionsAttr, results, currentAssemblyName, filterByCurrentAssembly);
            else if (member is INamedTypeSymbol typeSymbol) {
                if (filterByCurrentAssembly && !IsFromCurrentAssembly(typeSymbol, currentAssemblyName))
                    continue;

                var reg = ExtractOptionsRegistration(typeSymbol, optionsAttr);
                if (reg is not null)
                    results.Add(reg);
            }
        }
    }

    private static OptionsRegistration? ExtractOptionsRegistration(
        INamedTypeSymbol typeSymbol,
        INamedTypeSymbol? optionsAttr) {
        if (optionsAttr is null)
            return null;

        var attr = typeSymbol.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, optionsAttr));
        if (attr is null)
            return null;

        var typeName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var namedArgs = attr.NamedArguments.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

        string? configPath = null;
        if (namedArgs.TryGetValue("ConfigurationPath", out var pathArg) && pathArg.Value is string pathStr)
            configPath = pathStr;

        var validateOnStart = false;
        if (namedArgs.TryGetValue("ValidateOnStart", out var validateArg) && validateArg.Value is bool validateBool)
            validateOnStart = validateBool;

        return new OptionsRegistration(typeName, configPath, validateOnStart);
    }

    private static void GenerateOptionsRegistrationCode(SourceProductionContext context, string sanitizedAssemblyName, ImmutableArray<OptionsRegistration> registrations) {
        // 始终生成方法（即使为空），保证调用方编译通过
        var methodName = $"Add{sanitizedAssemblyName}AutoRegisteredOptions";

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using Microsoft.Extensions.DependencyInjection;");
        sb.AppendLine("using Microsoft.Extensions.Options;");
        sb.AppendLine();
        sb.AppendLine("namespace Core.DependencyInjection;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// DI Options 配置注册入口（由源码生成器 McpToolDispatchGenerator.ServiceRegistrationGenerator 生成）");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static partial class ServiceRegistration");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// 自动注册 {sanitizedAssemblyName} 程序集中扫描到的 Options 配置（由源码生成器 McpToolDispatchGenerator.ServiceRegistrationGenerator 生成）。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"services\">DI 容器。</param>");
        sb.AppendLine("    /// <returns>已注册服务的 <see cref=\"IServiceCollection\"/> 实例。</returns>");
        sb.AppendLine($"    public static IServiceCollection {methodName}(this IServiceCollection services)");
        sb.AppendLine("    {");

        foreach (var reg in registrations) {
            if (reg.ConfigurationPath is not null) {
                sb.AppendLine($"        services.AddOptions<{reg.TypeName}>()");
                sb.AppendLine($"            .BindConfiguration(\"{reg.ConfigurationPath}\")");
                if (reg.ValidateOnStart)
                    sb.AppendLine("            .ValidateOnStart();");
                else
                    sb.AppendLine("            .ValidateDataAnnotations();");
            } else {
                sb.AppendLine($"        services.AddOptions<{reg.TypeName}>();");
            }
            sb.AppendLine();
        }

        sb.AppendLine("        return services;");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("GeneratedOptionsRegistration.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private sealed class OptionsRegistration {
        public string TypeName { get; }
        public string? ConfigurationPath { get; }
        public bool ValidateOnStart { get; }

        public OptionsRegistration(string typeName, string? configurationPath, bool validateOnStart) {
            TypeName = typeName;
            ConfigurationPath = configurationPath;
            ValidateOnStart = validateOnStart;
        }
    }

    // === 生成上下文类型 ===
    // 携带程序集名（已清理）与注册项列表，供 RegisterSourceOutput 使用
    // 注意: 使用 class 而非 record，因为生成器目标框架为 netstandard2.0，不支持 record

    private sealed class ServiceGenerationContext {
        public string SanitizedAssemblyName { get; }
        public ImmutableArray<ServiceRegistrationInfo> Services { get; }
        public ImmutableArray<Diagnostic> Diagnostics { get; }

        public ServiceGenerationContext(string sanitizedAssemblyName, ImmutableArray<ServiceRegistrationInfo> services, ImmutableArray<Diagnostic> diagnostics) {
            SanitizedAssemblyName = sanitizedAssemblyName;
            Services = services;
            Diagnostics = diagnostics;
        }
    }



    private sealed class OptionsGenerationContext {
        public string SanitizedAssemblyName { get; }
        public ImmutableArray<OptionsRegistration> Registrations { get; }

        public OptionsGenerationContext(string sanitizedAssemblyName, ImmutableArray<OptionsRegistration> registrations) {
            SanitizedAssemblyName = sanitizedAssemblyName;
            Registrations = registrations;
        }
    }
}