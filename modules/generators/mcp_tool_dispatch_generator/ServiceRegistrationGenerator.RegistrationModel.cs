namespace McpToolDispatch.Generator;

public sealed partial class ServiceRegistrationGenerator {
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
                if (TryHandleSpecialPart(
                        compilation, part, file.FileName, assemblyName, filterByCurrentAssembly,
                        diagnostics, factories, envSwitches)) continue;
                if (part.Type is null) continue;
                var shortName = part.Id.Substring(ServicePartPrefix.Length);
                if (shortName.Length == 0) continue;

                var typeSymbol = compilation.GetTypeByMetadataName(part.Type.Trim());
                // 解析不到 = 该类型在别的程序集，由能看见它的编译单元负责（ADR 0180 §2.6）。
                if (typeSymbol is null) continue;
                if (!PassesAssemblyFilter(part, typeSymbol, assemblyName, filterByCurrentAssembly)) continue;

                var implementationName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var location = typeSymbol.Locations.FirstOrDefault();
                var hasAllowCycle = allowCycleAttr is not null
                    && typeSymbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, allowCycleAttr));
                if (IsHostedServicePart(part, typeSymbol)) {
                    results.Add(BuildHostedRegistration(implementationName, typeSymbol, assemblyName, part, location, hasAllowCycle));
                    continue;
                }
                if (!TryResolveServiceTypeName(
                        compilation, part, file.FileName, typeSymbol, shortName, location, diagnostics, out var serviceTypeName)) continue;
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

    private static bool TryHandleSpecialPart(
        Compilation compilation, ServiceManifestYaml.Part part, string fileName, string assemblyName,
        bool filterByCurrentAssembly, List<Diagnostic> diagnostics,
        List<FactoryRegistrationInfo> factories, List<EnvSwitchRegistrationInfo> envSwitches) {
        if (part.EnvSwitch is not null) {
            var envSwitch = BuildEnvSwitchRegistration(
                compilation, part, fileName, assemblyName, filterByCurrentAssembly, diagnostics);
            if (envSwitch is not null) envSwitches.Add(envSwitch);
            return true;
        }
        if (part.Factory is not null || part.Instance is not null) {
            var factoryRegistration = BuildExpressionRegistration(
                compilation, part, fileName, assemblyName, filterByCurrentAssembly, diagnostics);
            if (factoryRegistration is not null) factories.Add(factoryRegistration);
            return true;
        }
        return false;
    }

    private static bool PassesAssemblyFilter(
        ServiceManifestYaml.Part part, INamedTypeSymbol typeSymbol, string assemblyName, bool filterByCurrentAssembly) {
        if (filterByCurrentAssembly && part.Scenarios.Count == 0 && !IsFromCurrentAssembly(typeSymbol, assemblyName)) return false;
        // 场景条目要能被本编译单元引用：别人的 internal 类型只由它自己的程序集生成，否则生成代码 CS0122。
        if (part.Scenarios.Count > 0
            && !IsFromCurrentAssembly(typeSymbol, assemblyName)
            && !IsPubliclyAccessible(typeSymbol)) return false;
        return true;
    }

    private static bool IsHostedServicePart(ServiceManifestYaml.Part part, INamedTypeSymbol typeSymbol) {
        // 后台服务：只有「id 就是实现短名」的条目代表后台服务本体（ADR 0179），
        // 走 AddHostedService；同一实现若有其它接口条目（如 service/IToolPatrolService），
        // 仍按普通接口映射注册，不能被 hosted 判定吞掉。
        return string.Equals(part.Id, ServicePartPrefix + typeSymbol.Name, StringComparison.Ordinal)
            && typeSymbol.AllInterfaces.Any(i =>
                string.Equals(i.ToDisplayString(), HostedServiceMetadataName, StringComparison.Ordinal));
    }

    private static ServiceRegistrationInfo BuildHostedRegistration(
        string implementationName, INamedTypeSymbol typeSymbol, string assemblyName,
        ServiceManifestYaml.Part part, Location? location, bool hasAllowCycle) {
        return new ServiceRegistrationInfo(
            implementationName,
            typeSymbol.ContainingAssembly?.Name ?? assemblyName,
            new List<ServiceRegistration> {
                new(IHostedServiceFullName, ParseLifetime(part.Lifetime), part.Id, part.Scenarios)
            },
            ExtractConstructorDependencies(typeSymbol),
            location,
            hasAllowCycle);
    }

    private static bool TryResolveServiceTypeName(
        Compilation compilation, ServiceManifestYaml.Part part, string fileName, INamedTypeSymbol typeSymbol,
        string shortName, Location? location, List<Diagnostic> diagnostics, out string serviceTypeName) {
        if (part.Service is not null) {
            var explicitType = compilation.GetTypeByMetadataName(part.Service.Trim());
            if (explicitType is null) {
                diagnostics.Add(Diagnostic.Create(ManifestServiceNotFoundRule, location ?? Location.None, part.Id, fileName, part.Service));
                serviceTypeName = string.Empty;
                return false;
            }
            serviceTypeName = explicitType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return true;
        }
        var matches = FindServiceTypeCandidates(typeSymbol, shortName);
        if (matches.Count == 0) {
            diagnostics.Add(Diagnostic.Create(ManifestInterfaceNotFoundRule, location ?? Location.None, part.Id, fileName, typeSymbol.Name));
            serviceTypeName = string.Empty;
            return false;
        }
        var picked = PickUniqueServiceType(typeSymbol, matches);
        if (picked is null) {
            diagnostics.Add(Diagnostic.Create(ManifestAmbiguousInterfaceRule, location ?? Location.None, part.Id, fileName, typeSymbol.Name));
            serviceTypeName = string.Empty;
            return false;
        }
        serviceTypeName = picked.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return true;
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
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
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
        if (!TryResolveExpressionMember(
                compilation, part, fileName, diagnostics, declaring, declaringNameFq, memberName, isFactory,
                out var memberType, out var expression)) {
            return null;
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

    private static bool TryResolveExpressionMember(
        Compilation compilation,
        ServiceManifestYaml.Part part,
        string fileName,
        List<Diagnostic> diagnostics,
        INamedTypeSymbol declaring,
        string declaringNameFq,
        string memberName,
        bool isFactory,
        out ITypeSymbol memberType,
        out string expression) {
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
        var location = declaring.Locations.FirstOrDefault();
        memberType = null!;
        expression = "";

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
                return false;
            }
            memberType = method.ReturnType;
            expression = BuildFactoryExpression(declaringNameFq, memberName, method);
        } else {
            var member = declaring.GetMembers(memberName).FirstOrDefault(static m =>
                m is IFieldSymbol { IsStatic: true } || m is IPropertySymbol { IsStatic: true });
            var resolvedMemberType = member switch {
                IFieldSymbol field => field.Type,
                IPropertySymbol property => property.Type,
                _ => null
            };
            if (resolvedMemberType is null) {
                diagnostics.Add(Diagnostic.Create(ManifestMemberNotFoundRule, location ?? Location.None, part.Id, fileName, memberName, declaring.Name));
                return false;
            }
            memberType = resolvedMemberType;
            expression = $"{declaringNameFq}.{memberName}";
        }

        return true;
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

        // 场景入口会独占该条目（不再进完整宿主装配），而 envSwitch 的使用方都在完整宿主里；
        // 当前没有场景化切换需求，直接拒绝，避免声明后静默不注册。
        if (part.Scenarios.Count > 0) {
            diagnostics.Add(Diagnostic.Create(
                ManifestEnvSwitchIncompleteRule, Location.None, part.Id, fileName));
            return null;
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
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
        if (!TryResolveEnvSwitchServiceType(
                compilation, part, fileName, envVarMember, shortName, matchMethod, missMethod, diagnostics,
                out var serviceType)) {
            return null;
        }

        return new EnvSwitchRegistrationInfo(
            part.Id,
            serviceType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
            envVarMember,
            part.EnvValue.Trim(),
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
            shortName,
            matchExpression!,
            missExpression,
            ParseLifetime(part.Lifetime),
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
            matchDeclaring!.ContainingAssembly?.Name ?? assemblyName,
            matchDeclaring.Locations.FirstOrDefault());
    }

    private static bool TryResolveEnvSwitchServiceType(
        Compilation compilation,
        ServiceManifestYaml.Part part,
        string fileName,
        string envVarMember,
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
        string shortName,
        IMethodSymbol? matchMethod,
        IMethodSymbol? missMethod,
        List<Diagnostic> diagnostics,
        // style-allow: null-forgiving — 生成器内部模型在解析阶段保证非空
        out ITypeSymbol serviceType) {
        serviceType = matchMethod!.ReturnType;
        if (part.Service is not null) {
            var explicitType = compilation.GetTypeByMetadataName(part.Service.Trim());
            if (explicitType is null) {
                diagnostics.Add(Diagnostic.Create(ManifestServiceNotFoundRule, Location.None, part.Id, fileName, part.Service));
                return false;
            }
            serviceType = explicitType;
        } else if (!MatchesServiceTypeShortName(serviceType, shortName)) {
            diagnostics.Add(Diagnostic.Create(
                ManifestIdMismatchRule, Location.None, part.Id, fileName,
                GetShortTypeName(serviceType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)), shortName));
            return false;
        }

        if (missMethod is not null && !MatchesServiceTypeShortName(missMethod.ReturnType, shortName)) {
            diagnostics.Add(Diagnostic.Create(
                ManifestEnvSwitchInvalidRule, Location.None, part.Id, fileName, envVarMember,
                $"的 whenMiss 返回类型短名 '{GetShortTypeName(missMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))}' 与 id 短名 '{shortName}' 不一致"));
            return false;
        }

        return true;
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
}
