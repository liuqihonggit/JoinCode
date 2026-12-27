
namespace Core.Configuration.Providers;

/// <summary>
/// 供应商定义注册表 — 内置预设打底（resources/guard/vendor_inferences.yml）+ settings.yml 的 vendor 节点按名覆盖（ADR 0197）
/// 按 protocol 字段分派：openai-compatible → OpenAiCompatibleProviderDefinition，anthropic → AnthropicCompatibleProviderDefinition
/// Azure 走专属定义（OAuth + 复合认证特殊逻辑，endpoint 必须来自 AZURE_OPENAI_ENDPOINT，无内置值）
/// </summary>
public sealed class ProviderDefinitionRegistry : IProviderDefinitionRegistry {
    private volatile FrozenDictionary<string, IProviderDefinition> _definitions = new Dictionary<string, IProviderDefinition>(0, StringComparer.OrdinalIgnoreCase).ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    private IModelConfigLoader? _modelConfigLoader;
    private IFileSystem? _fs;
    private ILogger? _logger;

    /// <summary>
    /// 私有构造 — 仅字段赋值（_definitions 已有初始化器），IO/初始化由静态工厂完成
    /// <para>消除半构造化：ctor 不抛异常、不阻塞、不启动异步操作。</para>
    /// </summary>
    private ProviderDefinitionRegistry() { }

    /// <summary>
    /// 异步创建供应商定义注册表 — 内置预设打底，settings.yml 的 vendor 节点覆盖
    /// <para>异步路径：await 完成初始化后再返回，消除 .GetAwaiter().GetResult() 阻塞（死锁风险）。</para>
    /// </summary>
    public static async Task<ProviderDefinitionRegistry> CreateAsync(IModelConfigLoader modelConfigLoader, IFileSystem? fs = null, ILogger? logger = null) {
        var registry = new ProviderDefinitionRegistry();
        await registry.InitializeAsync(modelConfigLoader, fs, logger).ConfigureAwait(false);
        return registry;
    }

    /// <summary>
    /// 同步创建供应商定义注册表 — 供 DI 容器激活和同步调用方使用
    /// <para>PhysicalFileSystem UTF-8 走 mmap 零拷贝同步完成，实际不阻塞；脏读重试时短暂等待是合理的。</para>
    /// <para>CLI 环境 SynchronizationContext 为 null，.GetAwaiter().GetResult() 不会死锁。</para>
    /// </summary>
    public static ProviderDefinitionRegistry Create(IModelConfigLoader modelConfigLoader, IFileSystem? fs = null, ILogger? logger = null) {
        return CreateAsync(modelConfigLoader, fs, logger).GetAwaiter().GetResult();  // style-allow: sync-block — 同步注册表工厂契约: Create() 由同步装配路径调用
    }

    /// <summary>
    /// 创建空注册表 — 仅用于确实不需要任何供应商元数据的场景
    /// </summary>
    public static ProviderDefinitionRegistry CreateEmpty() => new();

    /// <summary>
    /// 仅内置预设的注册表（ADR 0197 的 vendor_inferences.yml）— 不读 settings.yml 的 vendor 节点。
    /// <para>Hub 模式下客户端不装配供应商（ADR 0155 的启动开销考量），但 /login /vendor 仍需协议、
    /// API Key 环境变量名与预设端点这些元数据；凭据落在 auth.yml，Hub 按请求读同一份文件。</para>
    /// </summary>
    public static ProviderDefinitionRegistry CreateBuiltInOnly(IModelConfigLoader modelConfigLoader, ILogger? logger = null, IFileSystem? fs = null) {
        var dict = new Dictionary<string, IProviderDefinition>(StringComparer.OrdinalIgnoreCase);
        ApplyBuiltInPresets(dict, modelConfigLoader, logger);
        ApplyCustomVendors(dict, modelConfigLoader, fs ?? new IO.FileSystem.PhysicalFileSystem(), logger);

        var registry = new ProviderDefinitionRegistry();
        registry._modelConfigLoader = modelConfigLoader;
        registry._fs = fs;
        registry._logger = logger;
        registry._definitions = dict.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        return registry;
    }

    /// <summary>
    /// 重新加载供应商定义（内置预设 + vendors.yml 自定义供应商 + settings.yml 覆盖）— 运行期新建/修改
    /// 自定义供应商后由 TUI/GUI 调用，使已存在的注册表实例立即认识新供应商（ADR 0255）。
    /// </summary>
    public async Task ReloadAsync() {
        if (_modelConfigLoader is null) return;
        var dict = new Dictionary<string, IProviderDefinition>(StringComparer.OrdinalIgnoreCase);
        ApplyBuiltInPresets(dict, _modelConfigLoader, _logger);
        await ApplyCustomVendorsAsync(dict, _modelConfigLoader, _fs, _logger).ConfigureAwait(false);
        await ApplyVendorFromSettingsAsync(dict, _modelConfigLoader, _fs, _logger).ConfigureAwait(false);
        _definitions = dict.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>按接口重载供应商定义 — 仅可重载的实现（真实注册表）执行，测试替身等空实现为无操作。</summary>
    /// <param name="registry">供应商定义注册表接口。</param>
    public static async Task ReloadIfSupportedAsync(IProviderDefinitionRegistry? registry) {
        if (registry is ProviderDefinitionRegistry concrete) await concrete.ReloadAsync().ConfigureAwait(false);
    }

    private async Task InitializeAsync(IModelConfigLoader modelConfigLoader, IFileSystem? fs, ILogger? logger) {
        _modelConfigLoader = modelConfigLoader;
        _fs = fs;
        _logger = logger;
        await ReloadAsync().ConfigureAwait(false);
    }

    /// <summary>加载 vendors.yml 中的自定义供应商定义 — 与内置预设同一构造口径。</summary>
    private static async Task ApplyCustomVendorsAsync(
        Dictionary<string, IProviderDefinition> dict, IModelConfigLoader modelConfigLoader, IFileSystem? fs, ILogger? logger) {
        var fileSystem = fs ?? new IO.FileSystem.PhysicalFileSystem();
        try {
            var custom = await VendorProfileStore.LoadCustomFromDirectoryAsync(
                fileSystem, AppDataConstants.Paths.JccDirectory).ConfigureAwait(false);
            foreach (var profile in custom) {
                var protocol = ProtocolKindExtensions.FromValue(profile.Protocol) ?? ProtocolKind.OpenAiCompatible;
                dict[profile.Vendor] = CreateDefinition(
                    modelConfigLoader, protocol, profile.Vendor, profile.ApiKeyEnvVar, null,
                    string.IsNullOrWhiteSpace(profile.Endpoint) ? null : profile.Endpoint);
            }
            if (custom.Count > 0) {
                logger?.LogDebug("PDR custom vendors registered: {Vendors}", string.Join(", ", custom.Select(profile => profile.Vendor)));
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            logger?.LogWarning(ex, "ProviderDefinitionRegistry: 自定义供应商 vendors.yml 解析失败，本次仅使用内置预设");
        }
    }

    /// <summary>同步加载自定义供应商（CreateBuiltInOnly / CreateEmpty 等同步工厂用）。</summary>
    private static void ApplyCustomVendors(
        Dictionary<string, IProviderDefinition> dict, IModelConfigLoader modelConfigLoader, IFileSystem fs, ILogger? logger) {
        try {
            var custom = VendorProfileStore.LoadCustomFromDirectoryAsync(fs, AppDataConstants.Paths.JccDirectory)
                .GetAwaiter().GetResult();  // style-allow: sync-block — 同步工厂契约: CreateBuiltInOnly 由同步装配路径调用
            foreach (var profile in custom) {
                var protocol = ProtocolKindExtensions.FromValue(profile.Protocol) ?? ProtocolKind.OpenAiCompatible;
                dict[profile.Vendor] = CreateDefinition(
                    modelConfigLoader, protocol, profile.Vendor, profile.ApiKeyEnvVar, null,
                    string.IsNullOrWhiteSpace(profile.Endpoint) ? null : profile.Endpoint);
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            logger?.LogWarning(ex, "ProviderDefinitionRegistry: 自定义供应商 vendors.yml 解析失败，本次仅使用内置预设");
        }
    }

    /// <summary>
    /// 内置供应商预设打底（ADR 0197）— 唯一数据源是 resources/guard/vendor_inferences.yml，
    /// 新增供应商只改 yml 不改代码；settings.yml 的 vendor 节点随后按名覆盖，用户配置仍然赢。
    /// </summary>
    private static void ApplyBuiltInPresets(Dictionary<string, IProviderDefinition> dict, IModelConfigLoader modelConfigLoader, ILogger? logger) {
        foreach (var (vendorName, inference) in VendorInferencesData.Default.VendorInferences)
            dict[vendorName] = CreateDefinition(modelConfigLoader, inference.Protocol, vendorName, inference.ApiKeyEnvVar, anthropicBeta: null, inference.DefaultEndpoint);

        logger?.LogDebug("PDR built-in presets registered: {Vendors}", string.Join(", ", dict.Keys));
    }

    /// <summary>
    /// 按协议分派供应商定义 — 内置预设与 settings.yml 覆盖共用同一构造口径，避免两处 switch 漂移。
    /// </summary>
    private static IProviderDefinition CreateDefinition(
        IModelConfigLoader modelConfigLoader,
        ProtocolKind protocol,
        string vendorName,
        string? apiKeyEnvVar,
        string? anthropicBeta,
        string? defaultEndpoint)
        => protocol switch {
            ProtocolKind.Anthropic => new AnthropicCompatibleProviderDefinition(modelConfigLoader, vendorName, apiKeyEnvVar, anthropicBeta, defaultEndpoint),
            ProtocolKind.Azure => new AzureProviderDefinition(modelConfigLoader),
            ProtocolKind.Jev => new JevProviderDefinition(modelConfigLoader, vendorName, apiKeyEnvVar),
            _ => new OpenAiCompatibleProviderDefinition(modelConfigLoader, vendorName, apiKeyEnvVar, defaultEndpoint),
        };

    /// <summary>
    /// 按名称获取供应商定义 — 未注册返回 null
    /// </summary>
    public IProviderDefinition? TryGet(string providerName) {
        return _definitions.GetValueOrDefault(providerName.Trim());
    }

    /// <summary>
    /// 供应商是否已注册 — O(1) 查询
    /// </summary>
    /// <param name="providerName">供应商名称</param>
    /// <returns>已注册返回 true</returns>
    public bool Contains(string providerName) {
        ArgumentNullException.ThrowIfNull(providerName);
        return _definitions.ContainsKey(providerName);
    }

    /// <summary>
    /// 获取已注册供应商名称的快照拷贝 — 用于枚举/显示
    /// </summary>
    /// <returns>供应商名称数组快照</returns>
    public string[] GetRegisteredProviders() {
        return _definitions.Keys.ToArray();
    }

    private static async ValueTask ApplyVendorFromSettingsAsync(Dictionary<string, IProviderDefinition> dict, IModelConfigLoader modelConfigLoader, IFileSystem? fs, ILogger? logger) {
        var settingsPath = Path.Combine(AppDataConstants.Paths.JccDirectory, AppDataConstants.SettingsFileName);
        logger?.LogDebug("PDR settingsPath={Path} JccDirectory={Dir} UserProfile={Profile}", settingsPath, AppDataConstants.Paths.JccDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        var fileSystem = fs ?? new IO.FileSystem.PhysicalFileSystem();
        var node = await ConfigFileFormat.ReadAsync(
            fileSystem,
            settingsPath,
            json => System.Text.Json.Nodes.JsonNode.Parse(json),
            logger).ConfigureAwait(false);

        if (node is null) {
            logger?.LogDebug("PDR FileExists=False → 仅内置预设");
            return;
        }

        var vendorNode = node["vendor"];
        if (vendorNode is null) {
            logger?.LogDebug("PDR vendorNode is null → 仅内置预设");
            return;
        }

        try {
            foreach (var property in vendorNode.AsObject()) {
                var vendorName = property.Key;
                var profileNode = property.Value;
                if (profileNode is null) continue;

                // settings.yml 的 vendor 节点按「字段」覆盖内置预设（ADR 0197），不是整条替换：
                // 曾经这里丢掉用户写的 endpoint、并把缺省 protocol 强行填成 openai-compatible，
                // 结果 openai/anthropic/deepseek 等预设端点在注册表里被抹成 null（Hub 目录实测只剩 1 个供应商）。
                var preset = dict.TryGetValue(vendorName, out var existing) ? existing : null;
                var protocolValue = profileNode["protocol"]?.GetValue<string>();
                var protocol = protocolValue is null
                    ? preset?.Protocol ?? ProtocolKind.OpenAiCompatible
                    // 用户配置的 protocol 值非法时退回内置预设（再退回 OpenAI 兼容），不因为一个拼写错误丢掉整条 vendor
                    : ProtocolKindExtensions.FromValue(protocolValue) ?? preset?.Protocol ?? ProtocolKind.OpenAiCompatible;
                var apiKeyEnvVar = profileNode["apiKeyEnvVar"]?.GetValue<string>() ?? preset?.ApiKeyEnvironmentVariable;
                var anthropicBeta = profileNode["anthropicBeta"]?.GetValue<string>();
                var endpoint = profileNode["endpoint"]?.GetValue<string>();

                dict[vendorName] = CreateDefinition(
                    modelConfigLoader, protocol, vendorName, apiKeyEnvVar, anthropicBeta,
                    string.IsNullOrWhiteSpace(endpoint) ? preset?.DefaultEndpoint : endpoint.Trim());
            }
            logger?.LogDebug("PDR Registered {Count} vendors: {Vendors}", dict.Count, string.Join(", ", dict.Keys));
        } catch (System.Exception ex) {
            logger?.LogWarning(ex, "ProviderDefinitionRegistry: settings.json 解析失败");
        }
    }
}