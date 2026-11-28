
namespace Core.Configuration;

/// <summary>
/// 供应商切换（ADR 0170）— 把「切哪个供应商」翻译成一次**原地**配置写回：
/// 供应商 / 协议 / 端点 / 定义 / 主模型 / API Key 六项一次写齐。
/// <para>为什么必须原地写：内核在装配期把 <c>config.Provider</c> 这个**引用**交给了请求层
/// （<c>ServiceRegistration.Kernel.cs</c> → 路由型 QueryService 与四个 QueryService 每轮读它），
/// 造新对象只是改了命令上下文里的拷贝（TASK150 已踩过三次）。</para>
/// <para>为什么改完就生效：<c>ProviderRoutingQueryService</c> 每次调用按
/// (Vendor, Protocol, Endpoint, ApiKey, Definition) 算指纹，变了才用新配置重建真实现；
/// 调用方持有的 <c>IQueryService</c> 引用不变，17 处构造注入零改动。</para>
/// </summary>
[Register(typeof(IProviderSwitchService), ServiceLifetime.Singleton)]
public sealed class ProviderSwitchService : ServiceEntity, IProviderSwitchService {
    private readonly WorkflowConfig? _config;
    private readonly IProviderDefinitionRegistry? _registry;
    private readonly IFastModeService? _fastMode;

    /// <summary>
    /// 初始化供应商切换服务。
    /// </summary>
    /// <param name="config">工作流配置（提供原地写回的 <see cref="WorkflowConfig.Provider"/>）。</param>
    /// <param name="registry">供应商定义注册表（解析目标供应商的协议 / 端点 / 定义）。</param>
    /// <param name="fastMode">快速模式服务（主模型台账跟随；新模型不支持时关闭）。</param>
    public ProviderSwitchService(
        WorkflowConfig? config = null,
        IProviderDefinitionRegistry? registry = null,
        IFastModeService? fastMode = null) {
        _config = config;
        _registry = registry;
        _fastMode = fastMode;
    }

    /// <inheritdoc />
    public ProviderSwitchResult SwitchTo(string vendor) {
        if (_config?.Provider is not { } provider) {
            return ProviderSwitchResult.Rejected("引擎未就绪：缺少 WorkflowConfig.Provider，无法切换供应商。");
        }

        if (string.IsNullOrWhiteSpace(vendor)) {
            return ProviderSwitchResult.Rejected("供应商名为空。输入 /vendor 查看可用列表。");
        }

        if (_registry?.TryGet(vendor) is not { } definition) {
            var available = _registry?.GetRegisteredProviders() ?? [];
            return ProviderSwitchResult.Rejected($"未知供应商 '{vendor}'，可用值: {string.Join(", ", available)}。");
        }

        var notes = new List<string>();
        provider.Vendor = vendor;
        provider.Definition = definition;

        ApplyProtocol(provider, definition, notes);
        ApplyEndpoint(provider, definition, notes);
        ApplyApiKey(provider, definition, notes);

        var modelId = ResolveModelId(provider, definition);
        provider.ModelId = modelId;

        ApplyFastMode(definition, modelId, notes);

        return ProviderSwitchResult.Switched(vendor, modelId, notes);
    }

    /// <summary>协议：JCC_PROTOCOL 显式设置时保留（开发者钉死），否则跟目标定义走。</summary>
    private static void ApplyProtocol(ProviderConfig provider, IProviderDefinition definition, List<string> notes) {
        var pinned = Environment.GetEnvironmentVariable(JccEnvVar.Protocol.ToValue());
        if (!string.IsNullOrEmpty(pinned)) {
            notes.Add($"协议按 {JccEnvVar.Protocol.ToValue()} 保留为 {provider.Protocol}（环境变量显式指定，切换不覆盖）。");
            return;
        }

        provider.Protocol = definition.Protocol.ToValue();
    }

    /// <summary>端点：JCC_ENDPOINT 显式设置时用它（本地 mock / 企业网关），否则跟目标定义走。</summary>
    private static void ApplyEndpoint(ProviderConfig provider, IProviderDefinition definition, List<string> notes) {
        var pinned = Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue());
        if (!string.IsNullOrEmpty(pinned)) {
            provider.Endpoint = pinned;
            notes.Add($"端点按 {JccEnvVar.Endpoint.ToValue()} 保持为 {pinned}（环境变量显式指定，切换不覆盖）。");
            return;
        }

        // 定义为 null 表示「用协议默认地址」—— 保留旧供应商的端点才是错的。
        provider.Endpoint = definition.DefaultEndpoint;
    }

    /// <summary>API Key：目标供应商环境变量为空时清空并提示，绝不把旧供应商的密钥发到新端点。</summary>
    private static void ApplyApiKey(ProviderConfig provider, IProviderDefinition definition, List<string> notes) {
        var resolved = definition.ResolveApiKeyFromEnv();
        if (!string.IsNullOrEmpty(resolved)) {
            provider.ApiKey = resolved;
            return;
        }

        provider.ApiKey = string.Empty;
        var envVar = definition.ApiKeyEnvironmentVariable;
        notes.Add(string.IsNullOrEmpty(envVar)
            ? $"未找到供应商 {definition.ProviderName} 的 API Key，下一轮请求会因认证失败报错；请先配置再切换。"
            : $"未找到供应商 {definition.ProviderName} 的 API Key（环境变量 {envVar} 为空），下一轮请求会因认证失败报错；请先配置再切换。");
    }

    /// <summary>主模型：目标定义的默认模型；缺失时保留当前值（精简启动/目录缺失的降级）。</summary>
    private static string ResolveModelId(ProviderConfig provider, IProviderDefinition definition) {
        var defaultModelId = definition.DefaultModelId;
        return string.IsNullOrWhiteSpace(defaultModelId) ? provider.ModelId : defaultModelId;
    }

    /// <summary>快速模式：新模型不支持就关掉（请求侧只读 config.FastMode，只关台账等于没关），最后同步主模型台账。</summary>
    private void ApplyFastMode(IProviderDefinition definition, string modelId, List<string> notes) {
        if (_fastMode is null) return;

        var active = _fastMode.IsFastModeActive || (_config?.FastMode ?? false);
        if (active && !definition.SupportsFastMode(modelId)) {
            if (_config is not null) _config.FastMode = false;
            _fastMode.Deactivate();
            notes.Add($"模型 {modelId} 不支持快速模式，已自动关闭快速模式。");
        }

        _fastMode.SetPrimaryModel(modelId);
    }
}
