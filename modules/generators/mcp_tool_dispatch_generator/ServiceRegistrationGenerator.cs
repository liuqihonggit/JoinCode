
namespace McpToolDispatch.Generator;

[Generator]
public sealed class ServiceRegistrationGenerator : IIncrementalGenerator {
    private const string RegisterOptionsAttributeFullName = "JoinCode.Abstractions.Attributes.RegisterOptionsAttribute";
    private const string AllowCycleAttributeFullName = "JoinCode.Abstractions.Attributes.AllowCycleAttribute";
    private const string IHostedServiceFullName = "global::Microsoft.Extensions.Hosting.IHostedService";

    /// <summary>后台服务接口的元数据名 — 清单条目据此判定是否走 <c>AddHostedService</c>（ADR 0180）。</summary>
    private const string HostedServiceMetadataName = "Microsoft.Extensions.Hosting.IHostedService";

    /// <summary>服务装配清单的路径标记（ADR 0180：<c>resources/composition/services/*.yaml</c> 是唯一真相）。</summary>
    private const string ServiceManifestMarker = "/resources/composition/services/";

    /// <summary>服务零件 ID 前缀。</summary>
    private const string ServicePartPrefix = "service/";

    /// <summary>环境变量枚举全名（<c>envSwitch:</c> 的值必须是它的成员，ADR 0184）。</summary>
    private const string EnvVarEnumFullName = "JoinCode.Abstractions.Configuration.AppData.JccEnvVar";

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
        "类 '{0}' 对服务类型 '{1}' 重复注册。同一服务类型在同一实现上只能出现一次，重复条目会导致 DI 容器行为不确定。请删除服务清单里的多余条目。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "同一服务类型在同一实现上重复注册会导致 DI 容器注册冲突. 编译期检测可在开发阶段立即发现问题. 对齐 ADR 0046.");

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

    private static readonly DiagnosticDescriptor ManifestMemberNotFoundRule = new(
        "JCC4033",
        "服务清单表达式条目的成员不存在",
        "清单条目 '{0}'（{1}）的 '{2}' 在类型 '{3}' 上找不到静态成员。factory 必须是静态方法，instance 必须是静态字段/属性。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "YAML 是装配的唯一真相, 成员名写错会让服务静默不注册; 编译期当场指出比运行期缺服务好查.");

    private static readonly DiagnosticDescriptor ManifestFactorySignatureRule = new(
        "JCC4034",
        "服务清单工厂零件签名不合法",
        "清单条目 '{0}'（{1}）的工厂方法 '{2}' 签名不合法：必须静态、非 void，参数可由 DI 解析" +
        "（禁止 ref/out/in、指针、ref struct），或为单个 (IServiceProvider)；同名重载无法唯一判定时也报此错。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "生成器要直接生成调用表达式并逐个 GetRequiredService, 签名不符会生成无法编译或语义错误的代码 (ADR 0183).");

    private static readonly DiagnosticDescriptor ManifestIdMismatchRule = new(
        "JCC4035",
        "服务清单表达式条目 id 与服务类型不一致",
        "清单条目 '{0}'（{1}）的工厂/实例返回类型短名是 '{2}'，与 id 短名 '{3}' 不一致。请改用与返回类型一致的 id，或用 service: 显式声明服务类型。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "partId 必须能与服务类型一一对应, 否则清单可读性与零件开关都会失真 (ADR 0179).");

    private static readonly DiagnosticDescriptor ManifestEnvSwitchIncompleteRule = new(
        "JCC4036",
        "服务清单 envSwitch 声明不完整",
        "清单条目 '{0}'（{1}）的 envSwitch 声明不完整：必须写 envValue 与 whenMatch，" +
        "且不能与 type / factory / instance 并存（ADR 0184）。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "envSwitch 是运行期二选一声明, 缺分支会让装配静默退化成不注册; 编译期当场指出.");

    private static readonly DiagnosticDescriptor ManifestEnvSwitchInvalidRule = new(
        "JCC4037",
        "服务清单 envSwitch 键或分支类型不合法",
        "清单条目 '{0}'（{1}）的 envSwitch='{2}' {3}。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "环境变量枚举成员或分支返回类型写错, 会让切换语义与声明不一致; 编译期拦下 (ADR 0184).");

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
        // ADR 0180：服务装配的唯一真相是 resources/composition/services/*.yaml（id + type + lifetime），
        // 类上不再需要注册声明。
        var serviceManifests = context.AdditionalTextsProvider
            .Where(static file => file.Path.Replace('\\', '/').Contains(ServiceManifestMarker, StringComparison.OrdinalIgnoreCase)
                                  && file.Path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => ParseManifestFile(file.Path, file.GetText(ct)?.ToString() ?? string.Empty))
            .Collect();

        var serviceTypes = context.CompilationProvider.Combine(serviceManifests)
            .Select(static (payload, _) => {
                var (compilation, manifestFiles) = payload;
                var allowCycleAttr = compilation.GetTypeByMetadataName(AllowCycleAttributeFullName);
                var assemblyName = compilation.AssemblyName ?? "CurrentAssembly";
                var sanitized = SanitizeAssemblyName(assemblyName);
                var isExe = compilation.Options.OutputKind == OutputKind.ConsoleApplication;
                var scanCurrentOnly = isExe || IsCurrentAssemblyScope(compilation);

                var diagnostics = new List<Diagnostic>();
                var factories = new List<FactoryRegistrationInfo>();
                var envSwitches = new List<EnvSwitchRegistrationInfo>();
                var services = BuildManifestRegistrations(
                    compilation, manifestFiles, allowCycleAttr, assemblyName, scanCurrentOnly, diagnostics, factories, envSwitches);

                return new ServiceGenerationContext(
                    sanitized, services, factories.ToImmutableArray(), envSwitches.ToImmutableArray(), diagnostics.ToImmutableArray());
            });

        context.RegisterSourceOutput(serviceTypes, static (ctx, c) => {
            foreach (var diagnostic in c.Diagnostics) ctx.ReportDiagnostic(diagnostic);
            GenerateRegistrationCode(ctx, c.SanitizedAssemblyName, c.Services, c.Factories, c.EnvSwitches);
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
    /// 由服务装配清单产出 DI 注册信息（ADR 0180 的唯一路径）。
    /// <para>
    /// 类型解析不到时静默跳过（该类型在别的程序集，由能看见它的编译单元负责）；
    /// 生命周期取清单 <c>lifetime:</c>，缺省 singleton —— 清单是唯一真相，不再回退特性。
    /// </para>
    /// </summary>
    private static ImmutableArray<ServiceRegistrationInfo> BuildManifestRegistrations(
        Compilation compilation,
        ImmutableArray<(string FileName, List<ServiceManifestYaml.Part> Parts)> manifestFiles,
        INamedTypeSymbol? allowCycleAttr,
        string assemblyName,
        bool filterByCurrentAssembly,
        List<Diagnostic> diagnostics,
        List<FactoryRegistrationInfo> factories,
        List<EnvSwitchRegistrationInfo> envSwitches) {
        if (manifestFiles.IsDefaultOrEmpty) return ImmutableArray<ServiceRegistrationInfo>.Empty;

        var results = new List<ServiceRegistrationInfo>();

        foreach (var file in manifestFiles.OrderBy(static f => f.FileName, StringComparer.Ordinal)) {
            foreach (var part in file.Parts) {
                if (!part.Id.StartsWith(ServicePartPrefix, StringComparison.Ordinal)) continue;
                if (part.EnvSwitch is not null) {
                    var envSwitch = BuildEnvSwitchRegistration(
                        compilation, part, file.FileName, assemblyName, filterByCurrentAssembly, diagnostics);
                    if (envSwitch is not null) envSwitches.Add(envSwitch);
                    continue;
                }
                if (part.Factory is not null || part.Instance is not null) {
                    var factoryRegistration = BuildExpressionRegistration(
                        compilation, part, file.FileName, assemblyName, filterByCurrentAssembly, diagnostics);
                    if (factoryRegistration is not null) factories.Add(factoryRegistration);
                    continue;
                }
                if (part.Type is null) continue;
                var shortName = part.Id.Substring(ServicePartPrefix.Length);
                if (shortName.Length == 0) continue;

                var typeSymbol = compilation.GetTypeByMetadataName(part.Type.Trim());
                // 解析不到 = 该类型在别的程序集，由能看见它的编译单元负责（ADR 0180 §2.6）。
                if (typeSymbol is null) continue;
                // 带场景标签的条目由最小容器显式索取，类型常属于别的程序集，豁免宿主程序集过滤。
                if (filterByCurrentAssembly && part.Scenarios.Count == 0 && !IsFromCurrentAssembly(typeSymbol, assemblyName)) continue;
                // 场景条目要能被本编译单元引用：别人的 internal 类型只由它自己的程序集生成，否则生成代码 CS0122。
                if (part.Scenarios.Count > 0
                    && !IsFromCurrentAssembly(typeSymbol, assemblyName)
                    && !IsPubliclyAccessible(typeSymbol)) continue;

                var implementationName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var location = typeSymbol.Locations.FirstOrDefault();
                var hasAllowCycle = allowCycleAttr is not null
                    && typeSymbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, allowCycleAttr));

                // 后台服务：只有「id 就是实现短名」的条目代表后台服务本体（ADR 0179），
                // 走 AddHostedService；同一实现若有其它接口条目（如 service/IToolPatrolService），
                // 仍按普通接口映射注册，不能被 hosted 判定吞掉。
                var isHostedPart = string.Equals(part.Id, ServicePartPrefix + typeSymbol.Name, StringComparison.Ordinal)
                    && typeSymbol.AllInterfaces.Any(i =>
                        string.Equals(i.ToDisplayString(), HostedServiceMetadataName, StringComparison.Ordinal));
                if (isHostedPart) {
                    results.Add(new ServiceRegistrationInfo(
                        implementationName,
                        typeSymbol.ContainingAssembly?.Name ?? assemblyName,
                        new List<ServiceRegistration> {
                            new(IHostedServiceFullName, ParseLifetime(part.Lifetime), part.Id, part.Scenarios)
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

                results.Add(new ServiceRegistrationInfo(
                    implementationName,
                    typeSymbol.ContainingAssembly?.Name ?? assemblyName,
                    new List<ServiceRegistration> { new(serviceTypeName, ParseLifetime(part.Lifetime), part.Id, part.Scenarios) },
                    ExtractConstructorDependencies(typeSymbol),
                    location,
                    hasAllowCycle));
            }
        }

        return results.ToImmutableArray();
    }

    /// <summary>
    /// 由清单 <c>factory:</c> / <c>instance:</c> 条目产出注册表达式（ADR 0182）。
    /// <para>
    /// 声明类型解析不到 = 该类型在别的程序集，由能看见它的编译单元负责（与 type 条目同口径）。
    /// 成员找不到或签名不合法一律编译期报错 —— 表达式是生成代码，不能等到运行期才发现写错。
    /// </para>
    /// </summary>
    private static FactoryRegistrationInfo? BuildExpressionRegistration(
        Compilation compilation,
        ServiceManifestYaml.Part part,
        string fileName,
        string assemblyName,
        bool filterByCurrentAssembly,
        List<Diagnostic> diagnostics) {
        var isFactory = part.Factory is not null;
        var spec = (part.Factory ?? part.Instance)!.Trim();
        var cut = spec.LastIndexOf('.');
        if (cut <= 0 || cut == spec.Length - 1) {
            diagnostics.Add(Diagnostic.Create(ManifestMemberNotFoundRule, Location.None, part.Id, fileName, spec, spec));
            return null;
        }

        var declaringName = spec.Substring(0, cut);
        var memberName = spec.Substring(cut + 1);
        var declaring = compilation.GetTypeByMetadataName(declaringName);
        if (declaring is null) return null;
        if (filterByCurrentAssembly && part.Scenarios.Count == 0 && !IsFromCurrentAssembly(declaring, assemblyName)) return null;

        var declaringNameFq = declaring.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var location = declaring.Locations.FirstOrDefault();
        ITypeSymbol? memberType;
        string expression;

        if (isFactory) {
            var methods = declaring.GetMembers(memberName).OfType<IMethodSymbol>()
                .Where(static m => m.IsStatic && m.MethodKind == MethodKind.Ordinary)
                .ToList();
            var method = methods.FirstOrDefault(static m => m.Parameters.Length == 0)
                ?? methods.FirstOrDefault(static m => m.Parameters.Length == 1 && IsServiceProvider(m.Parameters[0].Type));
            if (method is null) {
                // ADR 0183：其余签名只要参数全部能由 DI 解析就接受；多个候选则报错而不是猜。
                var resolvable = methods.Where(static m => IsDiResolvableFactorySignature(m)).ToList();
                if (resolvable.Count == 1) method = resolvable[0];
            }
            if (method is null || method.ReturnsVoid) {
                diagnostics.Add(Diagnostic.Create(ManifestFactorySignatureRule, location ?? Location.None, part.Id, fileName, memberName));
                return null;
            }
            memberType = method.ReturnType;
            expression = BuildFactoryExpression(declaringNameFq, memberName, method);
        } else {
            var member = declaring.GetMembers(memberName).FirstOrDefault(static m =>
                m is IFieldSymbol { IsStatic: true } || m is IPropertySymbol { IsStatic: true });
            memberType = member switch {
                IFieldSymbol field => field.Type,
                IPropertySymbol property => property.Type,
                _ => null
            };
            if (memberType is null) {
                diagnostics.Add(Diagnostic.Create(ManifestMemberNotFoundRule, location ?? Location.None, part.Id, fileName, memberName, declaring.Name));
                return null;
            }
            expression = $"{declaringNameFq}.{memberName}";
        }

        var shortName = part.Id.Substring(ServicePartPrefix.Length);
        if (part.Service is not null) {
            var explicitType = compilation.GetTypeByMetadataName(part.Service.Trim());
            if (explicitType is null) {
                diagnostics.Add(Diagnostic.Create(ManifestServiceNotFoundRule, location ?? Location.None, part.Id, fileName, part.Service));
                return null;
            }
            memberType = explicitType;
        } else if (!MatchesServiceTypeShortName(memberType, shortName)) {
            diagnostics.Add(Diagnostic.Create(
                ManifestIdMismatchRule, location ?? Location.None, part.Id, fileName,
                GetShortTypeName(memberType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)), shortName));
            return null;
        }

        return new FactoryRegistrationInfo(
            part.Id,
            memberType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            expression,
            ParseLifetime(part.Lifetime),
            part.Scenarios,
            declaring.ContainingAssembly?.Name ?? assemblyName,
            location);
    }

    /// <summary>
    /// 由清单 <c>envSwitch:</c> 条目产出运行期二选一注册（ADR 0184）。
    /// <para>
    /// 两个分支都是静态工厂零件，写法与 <c>factory:</c> 一致；未命中分支可省略（未命中不注册）。
    /// 声明不完整报 <c>JCC4036</c>，环境变量成员或分支返回类型不合法报 <c>JCC4037</c>。
    /// </para>
    /// </summary>
    private static EnvSwitchRegistrationInfo? BuildEnvSwitchRegistration(
        Compilation compilation,
        ServiceManifestYaml.Part part,
        string fileName,
        string assemblyName,
        bool filterByCurrentAssembly,
        List<Diagnostic> diagnostics) {
        if (part.EnvValue is null || part.WhenMatch is null || part.Type is not null || part.Factory is not null || part.Instance is not null) {
            diagnostics.Add(Diagnostic.Create(ManifestEnvSwitchIncompleteRule, Location.None, part.Id, fileName));
            return null;
        }

        var envVarMember = part.EnvSwitch!.Trim();
        var envVarType = compilation.GetTypeByMetadataName(EnvVarEnumFullName);
        var envVarExists = envVarType is not null
            && envVarType.GetMembers(envVarMember).OfType<IFieldSymbol>().Any(static f => f.HasConstantValue);
        if (!envVarExists) {
            diagnostics.Add(Diagnostic.Create(
                ManifestEnvSwitchInvalidRule, Location.None, part.Id, fileName, envVarMember,
                $"在 {EnvVarEnumFullName} 上找不到该成员"));
            return null;
        }

        if (!TryResolveFactoryExpression(compilation, part.WhenMatch, part.Id, fileName, filterByCurrentAssembly,
                diagnostics, out var matchDeclaring, out var matchMethod, out var matchExpression)) {
            return null;
        }

        string? missExpression = null;
        IMethodSymbol? missMethod = null;
        if (part.WhenMiss is not null
            && !TryResolveFactoryExpression(compilation, part.WhenMiss, part.Id, fileName, filterByCurrentAssembly,
                diagnostics, out _, out missMethod, out missExpression)) {
            return null;
        }

        var shortName = part.Id.Substring(ServicePartPrefix.Length);
        ITypeSymbol serviceType;
        if (part.Service is not null) {
            var explicitType = compilation.GetTypeByMetadataName(part.Service.Trim());
            if (explicitType is null) {
                diagnostics.Add(Diagnostic.Create(ManifestServiceNotFoundRule, Location.None, part.Id, fileName, part.Service));
                return null;
            }
            serviceType = explicitType;
        } else {
            serviceType = matchMethod!.ReturnType;
            if (!MatchesServiceTypeShortName(serviceType, shortName)) {
                diagnostics.Add(Diagnostic.Create(
                    ManifestIdMismatchRule, Location.None, part.Id, fileName,
                    GetShortTypeName(serviceType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)), shortName));
                return null;
            }
        }

        if (missMethod is not null && !MatchesServiceTypeShortName(missMethod.ReturnType, shortName)) {
            diagnostics.Add(Diagnostic.Create(
                ManifestEnvSwitchInvalidRule, Location.None, part.Id, fileName, envVarMember,
                $"的 whenMiss 返回类型短名 '{GetShortTypeName(missMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))}' 与 id 短名 '{shortName}' 不一致"));
            return null;
        }

        return new EnvSwitchRegistrationInfo(
            part.Id,
            serviceType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            envVarMember,
            part.EnvValue.Trim(),
            shortName,
            matchExpression!,
            missExpression,
            ParseLifetime(part.Lifetime),
            part.Scenarios,
            matchDeclaring!.ContainingAssembly?.Name ?? assemblyName,
            matchDeclaring.Locations.FirstOrDefault());
    }

    /// <summary>
    /// 解析 <c>Type.Method</c> 形式的静态工厂零件并生成调用表达式（ADR 0182 / 0183）。
    /// <para>声明类型在别的程序集时返回 <see langword="false"/> 且不报错（由能看见它的编译单元负责）。</para>
    /// </summary>
    private static bool TryResolveFactoryExpression(
        Compilation compilation,
        string spec,
        string partId,
        string fileName,
        bool filterByCurrentAssembly,
        List<Diagnostic> diagnostics,
        out INamedTypeSymbol? declaring,
        out IMethodSymbol? method,
        out string? expression) {
        declaring = null;
        method = null;
        expression = null;

        var trimmed = spec.Trim();
        var cut = trimmed.LastIndexOf('.');
        if (cut <= 0 || cut == trimmed.Length - 1) {
            diagnostics.Add(Diagnostic.Create(ManifestMemberNotFoundRule, Location.None, partId, fileName, trimmed, trimmed));
            return false;
        }

        var declaringName = trimmed.Substring(0, cut);
        var memberName = trimmed.Substring(cut + 1);
        declaring = compilation.GetTypeByMetadataName(declaringName);
        if (declaring is null) return false;
        if (filterByCurrentAssembly && !IsFromCurrentAssembly(declaring, compilation.AssemblyName ?? "CurrentAssembly")) return false;

        var declaringNameFq = declaring.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var location = declaring.Locations.FirstOrDefault();
        var methods = declaring.GetMembers(memberName).OfType<IMethodSymbol>()
            .Where(static m => m.IsStatic && m.MethodKind == MethodKind.Ordinary)
            .ToList();
        method = methods.FirstOrDefault(static m => m.Parameters.Length == 0)
            ?? methods.FirstOrDefault(static m => m.Parameters.Length == 1 && IsServiceProvider(m.Parameters[0].Type));
        if (method is null) {
            var resolvable = methods.Where(static m => IsDiResolvableFactorySignature(m)).ToList();
            if (resolvable.Count == 1) method = resolvable[0];
        }
        if (method is null || method.ReturnsVoid) {
            diagnostics.Add(Diagnostic.Create(ManifestFactorySignatureRule, location ?? Location.None, partId, fileName, memberName));
            return false;
        }

        expression = BuildFactoryExpression(declaringNameFq, memberName, method);
        return true;
    }

    /// <summary>判断类型是否为 <see cref="IServiceProvider"/>（生成器 netstandard2.0 下按全名比较）。</summary>
    private static bool IsServiceProvider(ITypeSymbol type) =>
        string.Equals(type.ToDisplayString(), "System.IServiceProvider", StringComparison.Ordinal);

    /// <summary>
    /// 判断工厂方法的参数能否全部由 DI 提供（ADR 0183）。
    /// <para>
    /// 拒绝 <c>ref</c>/<c>out</c>/<c>in</c>、指针与 ref struct：前两者无法作为泛型实参，
    /// 后者无法装箱进 <c>GetRequiredService&lt;T&gt;()</c>。可选参数按必填处理（必须已注册）。
    /// </para>
    /// </summary>
    private static bool IsDiResolvableFactorySignature(IMethodSymbol method) {
        if (method.ReturnsVoid) return false;
        foreach (var parameter in method.Parameters) {
            if (parameter.RefKind != RefKind.None) return false;
            if (parameter.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer) return false;
            if (parameter.Type.IsRefLikeType) return false;
        }
        return true;
    }

    /// <summary>
    /// 生成工厂零件的注册 lambda（ADR 0182 / 0183）。
    /// <para>
    /// 无参 → <c>_ =&gt; Type.M()</c>；单 <see cref="IServiceProvider"/> → <c>static sp =&gt; Type.M(sp)</c>；
    /// 其余参数逐个 <c>sp.GetRequiredService&lt;T&gt;()</c>。零反射，服务解析失败在运行期由容器直接报错。
    /// </para>
    /// </summary>
    private static string BuildFactoryExpression(string declaringNameFq, string memberName, IMethodSymbol method) {
        if (method.Parameters.Length == 0)
            return $"_ => {declaringNameFq}.{memberName}()";

        var arguments = new List<string>(method.Parameters.Length);
        foreach (var parameter in method.Parameters) {
            arguments.Add(IsServiceProvider(parameter.Type)
                ? "sp"
                : $"sp.GetRequiredService<{parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>()");
        }

        return $"static sp => {declaringNameFq}.{memberName}({string.Join(", ", arguments)})";
    }

    /// <summary>
    /// 生成 <c>envSwitch:</c> 条目的运行期选择表达式（ADR 0184）。
    /// <para>命中/未命中与 DI Trace 全交给运行期助手，生成代码里不出现 IF/else 分支逻辑。</para>
    /// </summary>
    private static string BuildEnvSwitchSelectExpression(EnvSwitchRegistrationInfo info) {
        var miss = info.MissExpression ?? "null";
        var lifetime = $"global::Microsoft.Extensions.DependencyInjection.ServiceLifetime.{LifetimeMethod(info.Lifetime)}";
        return "global::Infrastructure.Configuration.EnvSwitchRegistrar.Select<" + info.ServiceTypeName + ">(" +
               $"global::JoinCode.Abstractions.Configuration.AppData.JccEnvVar.{info.EnvVarMember}, " +
               $"\"{info.MatchValue}\", \"{info.ServiceShortName}\", {info.MatchExpression}, {miss}, {lifetime})";
    }

    /// <summary>
    /// 判断清单 <c>id</c> 短名与表达式返回的服务类型是否一致（<c>JCC4035</c>）。
    /// <para>
    /// 构造泛型（如 <c>MiddlewarePipeline&lt;ChatInitContext&gt;</c>）的短名带类型实参，且实参的命名空间
    /// 让「短名」无法稳定表达；约定 <c>id</c> 写成 <c>service/MiddlewarePipeline&lt;ChatInitContext&gt;</c>，
    /// 只比对 <c>&lt;</c> 之前的元数据名（ADR 0182 D7）。同一泛型的不同构造仍是不同 ID，开关与目录不会混。
    /// </para>
    /// </summary>
    /// <param name="memberType">工厂返回类型 / 实例成员类型。</param>
    /// <param name="shortName">清单 <c>id</c> 去掉 <c>service/</c> 前缀后的部分。</param>
    /// <returns>一致返回 <see langword="true"/>。</returns>
    private static bool MatchesServiceTypeShortName(ITypeSymbol memberType, string shortName) {
        if (string.Equals(
                GetShortTypeName(memberType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)),
                shortName,
                StringComparison.Ordinal)) {
            return true;
        }

        return memberType is INamedTypeSymbol { Arity: > 0 } named
            && shortName.StartsWith(named.Name + "<", StringComparison.Ordinal);
    }

    /// <summary>
    /// 按 id 短名在实现类型的「接口 + 基类链」里找候选服务类型。
    /// <para>基类也要算：清单里 <c>id: service/MapRegistry</c> + <c>type: Core.Hooks.AsyncHookRegistry</c>
    /// 这种注册的服务类型是闭合泛型基类，只扫接口会漏掉它。</para>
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

    /// <summary>生命周期常量 → <see cref="ServiceDescriptor"/> 的静态方法名。</summary>
    private static string LifetimeMethod(int lifetime) => lifetime switch {
        LifetimeTransient => "Transient",
        LifetimeScoped => "Scoped",
        _ => "Singleton"
    };

    /// <summary>清单生命周期解析：未写按 singleton（清单是唯一真相，不再回退特性）。</summary>
    private static int ParseLifetime(string? lifetime) => lifetime?.Trim().ToLowerInvariant() switch {
        "scoped" => LifetimeScoped,
        "transient" => LifetimeTransient,
        _ => LifetimeSingleton
    };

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
    /// 判断类型及其全部外层类型是否为 public —— 场景条目跨程序集生成时，只有 public 类型才能被引用。
    /// </summary>
    private static bool IsPubliclyAccessible(INamedTypeSymbol typeSymbol) {
        for (var current = typeSymbol; current is not null; current = current.ContainingType) {
            if (current.DeclaredAccessibility != Accessibility.Public) return false;
        }
        return true;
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

    private static void GenerateRegistrationCode(
        SourceProductionContext context,
        string sanitizedAssemblyName,
        ImmutableArray<ServiceRegistrationInfo> services,
        ImmutableArray<FactoryRegistrationInfo> factories,
        ImmutableArray<EnvSwitchRegistrationInfo> envSwitches) {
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

        // 场景条目（scenarios:）只进场景入口，不进全量装配，避免宿主把最小容器的依赖重复注册一遍。
        var fullGroups = groupedByImpl
            .Select(g => new {
                g.ImplementationName,
                Registrations = g.Registrations.Where(r => r.Scenarios.Count == 0).ToList()
            })
            .Where(g => g.Registrations.Count > 0)
            .ToList();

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
        sb.AppendLine($"    /// 自动注册 {sanitizedAssemblyName} 程序集在 services/*.yaml 清单里声明的服务（由源码生成器 McpToolDispatchGenerator.ServiceRegistrationGenerator 生成）。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"services\">DI 容器。</param>");
        sb.AppendLine("    /// <returns>已注册服务的 <see cref=\"IServiceCollection\"/> 实例。</returns>");
        sb.AppendLine($"    public static IServiceCollection {methodName}(this IServiceCollection services)");
        sb.AppendLine("    {");

        // 程序集并行预加载 — 避免创建 ServiceDescriptor 时串行触发 35+ 程序集加载（每个 ~100ms I/O）
        var assemblyNames = services
            .Select(s => s.AssemblyName)
            .Concat(factories.Select(f => f.AssemblyName))
            .Concat(envSwitches.Select(e => e.AssemblyName))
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
        foreach (var group in fullGroups) {
            var hasHosted = group.Registrations.Any(r => r.InterfaceName == IHostedServiceFullName);
            if (hasHosted) {
                var hostedPartId = group.Registrations
                    .First(r => r.InterfaceName == IHostedServiceFullName).PartId
                    ?? "service/" + GetShortTypeName(group.ImplementationName);
                sb.AppendLine($"        if (global::JoinCode.Abstractions.Parts.ServicePartPolicy.IsEnabled(\"{hostedPartId}\"))");
                sb.AppendLine($"            services.AddHostedService<{group.ImplementationName}>();");
                sb.AppendLine($"        else");
                sb.AppendLine($"            {DisabledTrace}(services, \"{hostedPartId}\");");
            }
        }

        // 批量注册：ServiceDescriptor 数组 + foreach Add，减少 1359 次 services.Add*() 多层方法调用开销。
        // 每条带 partId（ADR 0178 D5）：禁用与生命周期覆盖都在这里生效，装配层不再出现第二个开关点。
        sb.AppendLine("        var descriptors = new (string PartId, ServiceDescriptor? Descriptor)[]");
        sb.AppendLine("        {");

        foreach (var group in fullGroups) {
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

                var primaryPartId = primaryInterface.PartId
                    ?? PartIdOf(primaryInterface.InterfaceName ?? implementationName);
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
                    var regPartId = reg.PartId ?? PartIdOf(reg.InterfaceName);
                    sb.AppendLine($"            (\"{regPartId}\",");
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

        // 表达式条目（factory: / instance:）— 直接生成调用/取成员，无反射（ADR 0182）。
        // 与类型条目同口径：带 scenarios 的条目「只进场景入口」，不进完整宿主装配（ADR 0182 D1），
        // 否则同一条目会被完整入口与场景入口各注册一次（Engine 的 CoreModule + ClockModule 就是这种组合）。
        foreach (var factory in factories.Where(static f => f.Scenarios.Count == 0)) {
            sb.AppendLine($"            (\"{factory.PartId}\", ServiceDescriptor.{LifetimeMethod(factory.Lifetime)}<{factory.ServiceTypeName}>({factory.Expression})),");
        }

        // 环境切换条目（envSwitch:）— 运行期按环境变量二选一，未命中且无默认分支时返回 null（ADR 0184）。
        foreach (var envSwitch in envSwitches.Where(static e => e.Scenarios.Count == 0)) {
            sb.AppendLine($"            (\"{envSwitch.PartId}\",");
            sb.AppendLine($"            {BuildEnvSwitchSelectExpression(envSwitch)}),");
        }

        sb.AppendLine("        };");
        sb.AppendLine("        foreach (var (partId, descriptor) in descriptors)");
        sb.AppendLine("        {");
        sb.AppendLine("            // envSwitch 未命中且未声明 whenMiss 时按「不注册」处理（ADR 0184）。");
        sb.AppendLine("            if (descriptor is null) continue;");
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

        // 场景子集入口 — 给最小容器（Bridge 等）从清单取子集，避免在代码里复制一份装配（ADR 0180）。
        var scenarioNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scenario in groupedByImpl.SelectMany(g => g.Registrations).SelectMany(r => r.Scenarios))
            scenarioNames.Add(scenario);
        foreach (var factory in factories)
            foreach (var scenario in factory.Scenarios)
                scenarioNames.Add(scenario);
        foreach (var envSwitch in envSwitches)
            foreach (var scenario in envSwitch.Scenarios)
                scenarioNames.Add(scenario);
        var scenarios = scenarioNames.OrderBy(static name => name, StringComparer.Ordinal).ToList();
        if (scenarios.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// 按场景取清单子集注册（场景标签见 services/*.yaml 条目的 scenarios: 字段）。");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    /// <param name=\"services\">DI 容器。</param>");
            sb.AppendLine("    /// <param name=\"scenario\">场景标签；未声明的场景注册空集。</param>");
            sb.AppendLine("    /// <returns>已注册服务的 <see cref=\"IServiceCollection\"/> 实例。</returns>");
            sb.AppendLine($"    public static IServiceCollection Add{sanitizedAssemblyName}ScenarioServices(this IServiceCollection services, string scenario)");
            sb.AppendLine("    {");
            sb.AppendLine("        switch (scenario)");
            sb.AppendLine("        {");
            foreach (var scenario in scenarios) {
                sb.AppendLine($"            case \"{scenario}\":");
                foreach (var group in groupedByImpl) {
                    var regs = group.Registrations.Where(r => r.Scenarios.Contains(scenario)).ToList();
                    if (regs.Count == 0) continue;

                    var implementationName = group.ImplementationName;
                    foreach (var reg in regs) {
                        var partId = reg.PartId ?? PartIdOf(reg.InterfaceName ?? implementationName);
                        var sdMethod = reg.Lifetime switch {
                            LifetimeTransient => "Transient",
                            LifetimeScoped => "Scoped",
                            _ => "Singleton"
                        };
                        sb.AppendLine($"                if (global::JoinCode.Abstractions.Parts.ServicePartPolicy.IsEnabled(\"{partId}\"))");
                        if (reg.InterfaceName == IHostedServiceFullName) {
                            sb.AppendLine($"                    services.AddHostedService<{implementationName}>();");
                        } else if (reg.InterfaceName is null || reg.InterfaceName == implementationName) {
                            sb.AppendLine($"                    services.Add(ServiceDescriptor.{sdMethod}<{implementationName}, {implementationName}>());");
                        } else {
                            sb.AppendLine($"                    services.Add(ServiceDescriptor.{sdMethod}<{reg.InterfaceName}, {implementationName}>());");
                        }
                        sb.AppendLine("                else");
                        sb.AppendLine($"                    {DisabledTrace}(services, \"{partId}\");");
                    }
                }
                foreach (var factory in factories.Where(f => f.Scenarios.Contains(scenario))) {
                    sb.AppendLine($"                if (global::JoinCode.Abstractions.Parts.ServicePartPolicy.IsEnabled(\"{factory.PartId}\"))");
                    sb.AppendLine($"                    services.Add(ServiceDescriptor.{LifetimeMethod(factory.Lifetime)}<{factory.ServiceTypeName}>({factory.Expression}));");
                    sb.AppendLine("                else");
                    sb.AppendLine($"                    {DisabledTrace}(services, \"{factory.PartId}\");");
                }
                foreach (var envSwitch in envSwitches.Where(e => e.Scenarios.Contains(scenario))) {
                    sb.AppendLine($"                if (global::JoinCode.Abstractions.Parts.ServicePartPolicy.IsEnabled(\"{envSwitch.PartId}\"))");
                    sb.AppendLine("                {");
                    sb.AppendLine($"                    var envDescriptor = {BuildEnvSwitchSelectExpression(envSwitch)};");
                    sb.AppendLine("                    if (envDescriptor is not null) services.Add(envDescriptor);");
                    sb.AppendLine("                }");
                    sb.AppendLine("                else");
                    sb.AppendLine($"                    {DisabledTrace}(services, \"{envSwitch.PartId}\");");
                }
                sb.AppendLine("                break;");
            }
            sb.AppendLine("        }");
            sb.AppendLine("        return services;");
            sb.AppendLine("    }");
        }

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
    /// 编译期 DI 重复注册检测：同一类对同一接口多次重复注册时报错。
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

        /// <summary>清单里声明的零件 ID（ADR 0180）；为 null 时按接口短名推导。</summary>
        public string? PartId { get; }

        /// <summary>清单条目声明的场景标签；空表示只属于完整宿主装配。</summary>
        public List<string> Scenarios { get; }

        public ServiceRegistration(string? interfaceName, int lifetime, string? partId = null, List<string>? scenarios = null) {
            InterfaceName = interfaceName;
            Lifetime = lifetime;
            PartId = partId;
            Scenarios = scenarios ?? new List<string>();
        }
    }

    /// <summary>
    /// 清单 <c>factory:</c> / <c>instance:</c> 条目的生成信息（ADR 0182）。
    /// <para><see cref="Expression"/> 是服务描述符里直接写的工厂 lambda 或静态成员访问。</para>
    /// </summary>
    private sealed class FactoryRegistrationInfo {
        public string PartId { get; }
        public string ServiceTypeName { get; }
        public string Expression { get; }
        public int Lifetime { get; }
        public List<string> Scenarios { get; }
        public string AssemblyName { get; }
        public Location? Location { get; }

        public FactoryRegistrationInfo(
            string partId,
            string serviceTypeName,
            string expression,
            int lifetime,
            List<string> scenarios,
            string assemblyName,
            Location? location) {
            PartId = partId;
            ServiceTypeName = serviceTypeName;
            Expression = expression;
            Lifetime = lifetime;
            Scenarios = scenarios;
            AssemblyName = assemblyName;
            Location = location;
        }
    }

    /// <summary>
    /// 清单 <c>envSwitch:</c> 条目的生成信息（ADR 0184）——运行期按环境变量二选一。
    /// </summary>
    private sealed class EnvSwitchRegistrationInfo {
        public string PartId { get; }
        public string ServiceTypeName { get; }
        public string EnvVarMember { get; }
        public string MatchValue { get; }
        public string ServiceShortName { get; }
        public string MatchExpression { get; }
        public string? MissExpression { get; }
        public int Lifetime { get; }
        public List<string> Scenarios { get; }
        public string AssemblyName { get; }
        public Location? Location { get; }

        public EnvSwitchRegistrationInfo(
            string partId,
            string serviceTypeName,
            string envVarMember,
            string matchValue,
            string serviceShortName,
            string matchExpression,
            string? missExpression,
            int lifetime,
            List<string> scenarios,
            string assemblyName,
            Location? location) {
            PartId = partId;
            ServiceTypeName = serviceTypeName;
            EnvVarMember = envVarMember;
            MatchValue = matchValue;
            ServiceShortName = serviceShortName;
            MatchExpression = matchExpression;
            MissExpression = missExpression;
            Lifetime = lifetime;
            Scenarios = scenarios;
            AssemblyName = assemblyName;
            Location = location;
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
        public ImmutableArray<FactoryRegistrationInfo> Factories { get; }
        public ImmutableArray<EnvSwitchRegistrationInfo> EnvSwitches { get; }
        public ImmutableArray<Diagnostic> Diagnostics { get; }

        public ServiceGenerationContext(
            string sanitizedAssemblyName,
            ImmutableArray<ServiceRegistrationInfo> services,
            ImmutableArray<FactoryRegistrationInfo> factories,
            ImmutableArray<EnvSwitchRegistrationInfo> envSwitches,
            ImmutableArray<Diagnostic> diagnostics) {
            SanitizedAssemblyName = sanitizedAssemblyName;
            Services = services;
            EnvSwitches = envSwitches;
            Factories = factories;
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