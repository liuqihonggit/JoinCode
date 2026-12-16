namespace NativeTui.Host;

/// <summary>
/// 供应商选择器装配（TASK058）— 清单从 VendorKind 枚举 + IModelCatalog 投影
/// （DisplayName 用目录显示名，Description 显默认模型，IsCurrent 标记 WorkflowConfig 当前供应商）；
/// 切换链对齐 GUI JccChatSession.SetVendorAsync 语义：WorkflowConfig.Provider 原地改
/// （Vendor/ModelId 可变属性，DI 单例引用不变全消费方可见）+ IFastModeService 主模型跟随 +
/// IConfigurationService 持久化 profile（键语义对齐 VendorCommand/SettingsMapper）+ fast mode 自关。
/// </summary>
internal static class VendorPickerAssembly
{
    /// <summary>从引擎服务投影供应商清单 — 枚举为唯一数据源（VendorKind，规则7），目录缺失时显示名退化为枚举值。</summary>
    internal static IReadOnlyList<ModelPickerItem> LoadItems(IServiceProvider services)
    {
        var current = CurrentVendor(services);
        var catalog = services.GetService<IModelCatalog>();
        // 生产装配按注册表过滤掉未配置/未内置的 VendorKind（bedrock/jev）：此前 /vendor 选择器
        // 会把它们列出来，选中后 IProviderSwitchService 拒绝「未知供应商」（TASK282 真机走查）。
        var registered = services.GetService<IProviderDefinitionRegistry>()?.GetRegisteredProviders() ?? [];
        var registeredSet = registered.Length > 0
            ? new HashSet<string>(registered, StringComparer.OrdinalIgnoreCase)
            : null;
        return Enum.GetValues<VendorKind>()
            .Select(kind => kind.ToValue())
            .Where(vendor => registeredSet is null
                || vendor.Equals(current, StringComparison.OrdinalIgnoreCase)
                || registeredSet.Contains(vendor))
            .Select(vendor => {
                var displayName = catalog?.GetProviderDisplayName(vendor) ?? vendor;
                var defaultModel = catalog?.GetDefaultModelForProvider(vendor) ?? string.Empty;
                var description = defaultModel.Length > 0 ? $"默认模型: {defaultModel}" : string.Empty;
                return new ModelPickerItem(vendor, displayName, description, vendor.Equals(current, StringComparison.OrdinalIgnoreCase));
            })
            .ToArray();
    }

    /// <summary>
    /// 切换链 — 生产路径交给 <see cref="IProviderSwitchService"/>（与 /vendor 同一个入口，ADR 0170）：
    /// 供应商 / 协议 / 端点 / 定义 / 主模型 / API Key 一次写齐，协议变了由路由层在下一轮重建实现。
    /// <para>装配里没有配置域时降级为旧行为（只改 Vendor + 默认模型），此时协议与端点要重启才生效。</para>
    /// </summary>
    /// <returns>切换结果；走降级路径时为 null。</returns>
    internal static ProviderSwitchResult? ApplyVendor(IServiceProvider services, string vendor)
    {
        var config = services.GetService<WorkflowConfig>();

        if (services.GetService<IProviderSwitchService>() is { } switchService) {
            var result = switchService.SwitchTo(vendor);
            if (result.Applied) {
                PersistProfile(services, result.Vendor);
            }
            return result;
        }

        ApplyVendorWithoutSwitchService(services, config, vendor);
        PersistProfile(services, vendor);
        return null;
    }

    /// <summary>降级：装配缺配置域时只改 Vendor/默认模型 —— 与 TASK150 之前的行为一致。</summary>
    private static void ApplyVendorWithoutSwitchService(IServiceProvider services, WorkflowConfig? config, string vendor)
    {
        var catalog = services.GetService<IModelCatalog>();
        var defaultModelId = catalog?.GetDefaultModelForProvider(vendor) ?? string.Empty;

        if (config?.Provider is { } provider) {
            provider.Vendor = vendor;
            if (defaultModelId.Length > 0) {
                provider.ModelId = defaultModelId;
            }
        }

        var fastMode = services.GetService<IFastModeService>();
        if (defaultModelId.Length > 0) {
            fastMode?.SetPrimaryModel(defaultModelId);
        }

        if (fastMode is { IsFastModeActive: true } && defaultModelId.Length > 0) {
            if (catalog is not null && !catalog.SupportsFastMode(defaultModelId, vendor)) {
                fastMode.Deactivate();
            }
        }
    }

    /// <summary>profile 持久化 — 键语义对齐 VendorCommand / SettingsMapper（唯一键来源 ConfigKeys.Profile）。</summary>
    private static void PersistProfile(IServiceProvider services, string vendor)
        => services.GetService<IConfigurationService>()?.SetAsync("profile", vendor).GetAwaiter().GetResult();  // style-allow: sync-block — TUI 输入同步契约: 供应商选择在 UI 线程同步写配置

    /// <summary>当前供应商 — WorkflowConfig DI 单例优先（vendor 切换后实时），环境变量兜底（对齐 ModelPickerAssembly.CurrentProvider 取值顺序）。</summary>
    internal static string CurrentVendor(IServiceProvider services) =>
        services.GetService<WorkflowConfig>()?.Provider?.Vendor
        ?? Environment.GetEnvironmentVariable(JccEnvVar.Vendor.ToValue())
        ?? VendorKind.OpenAi.ToValue();
}
