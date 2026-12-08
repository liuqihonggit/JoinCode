
namespace McpToolDispatch.Generator;

[Generator]
public sealed partial class ServiceRegistrationGenerator : IIncrementalGenerator {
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