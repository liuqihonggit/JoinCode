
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
public sealed class ProviderSwitchService : ServiceEntity, IProviderSwitchService {
    private readonly WorkflowConfig? _config;
    private readonly IProviderDefinitionRegistry? _registry;
    private readonly IFastModeService? _fastMode;
    private readonly IEffortLevelSetting? _effortLevel;
    private readonly IProtocolEnablement? _protocolEnablement;
    private readonly IProviderEndpointSource? _endpointSource;
    private readonly IFileSystem? _fs;

    /// <summary>
    /// 初始化供应商切换服务。
    /// </summary>
    /// <param name="config">工作流配置（提供原地写回的 <see cref="WorkflowConfig.Provider"/>）。</param>
    /// <param name="registry">供应商定义注册表（解析目标供应商的协议 / 端点 / 定义）。</param>
    /// <param name="fastMode">快速模式服务（主模型台账跟随；新模型不支持时关闭）。</param>
    /// <param name="effortLevel">努力级别通道（新模型不支持 max 时降为 high）；未装配时跳过降级。</param>
    /// <param name="protocolEnablement">协议启用判定（未在 profile 声明时提前拒绝）；未装配时不做前置检查。</param>
    /// <param name="endpointSource">用户配置的端点来源（目标供应商在 settings.json 里配的端点）；未装配时只用定义默认值。</param>
    /// <param name="fs">文件系统（切换时回退读取 auth.yml 中的存储凭据，保证保存密钥后切过去立即生效）；未装配时只用环境变量。</param>
    public ProviderSwitchService(
        WorkflowConfig? config = null,
        IProviderDefinitionRegistry? registry = null,
        IFastModeService? fastMode = null,
        IEffortLevelSetting? effortLevel = null,
        IProtocolEnablement? protocolEnablement = null,
        IProviderEndpointSource? endpointSource = null,
        IFileSystem? fs = null) {
        _config = config;
        _registry = registry;
        _fastMode = fastMode;
        _effortLevel = effortLevel;
        _protocolEnablement = protocolEnablement;
        _endpointSource = endpointSource;
        _fs = fs;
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

        // 前置检查必须在任何写回之前：请求期也会拒（LLM 层的声明检查），但那时配置已经改完，
        // 用户会先看到「已切换」再看到下一轮报错（TASK151 §8.2）。
        if (_protocolEnablement is not null
            && !_protocolEnablement.IsEnabled(definition.Protocol)
            && _protocolEnablement.TryDescribeDisabled(definition.Protocol, out var reason)) {
            return ProviderSwitchResult.Rejected(string.IsNullOrWhiteSpace(reason)
                ? $"供应商 '{vendor}' 的协议 '{definition.Protocol.ToValue()}' 未在 profile 中声明启用，切换已取消。"
                : reason);
        }

        var notes = new List<string>();
        provider.Vendor = vendor;
        provider.Definition = definition;

        ApplyProtocol(provider, definition, notes);
        ApplyEndpoint(provider, definition, vendor, notes);
        ApplyApiKey(provider, definition, notes);

        var modelId = ResolveModelId(provider, definition);
        provider.ModelId = modelId;

        ApplyFastMode(definition, modelId, notes);
        ApplyEffort(definition, modelId, notes);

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

    /// <summary>
    /// 端点：四级优先 —— <c>JCC_ENDPOINT</c> &gt; 配置端点（settings.json 的 vendor.&lt;名称&gt;.endpoint）
    /// &gt; 定义默认值 &gt; 协议内置地址。
    /// <para>为什么配置端点压过定义默认值：配置是**用户意图**（企业网关 / 区域代理 / 本地 mock），
    /// 定义默认值只是「用户没配过」时的兜底。此前只认定义默认值，于是切换会把已生效的配置端点清空，
    /// 请求退回官方地址，而用户看到的是「已切换」（TASK157）。</para>
    /// <para>为什么 <c>JCC_ENDPOINT</c> 仍最高：它是开发者/探针对企业网关的显式覆盖，
    /// 切换时保留是 TASK151 的既有契约。</para>
    /// </summary>
    private void ApplyEndpoint(ProviderConfig provider, IProviderDefinition definition, string vendor, List<string> notes) {
        var pinned = Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue());
        if (!string.IsNullOrEmpty(pinned)) {
            provider.Endpoint = pinned;
            notes.Add($"端点按 {JccEnvVar.Endpoint.ToValue()} 保持为 {pinned}（环境变量显式指定，切换不覆盖）。");
            return;
        }

        if (_endpointSource is not null && _endpointSource.TryGetEndpoint(vendor, out var configured)) {
            provider.Endpoint = configured;
            notes.Add($"端点按 settings.json 的 vendor.{vendor}.endpoint 设为 {configured}（配置优先于定义默认值）。");
            return;
        }

        // 定义为 null 表示「用协议默认地址」—— 保留旧供应商的端点才是错的。
        provider.Endpoint = definition.DefaultEndpoint;
    }

    /// <summary>
    /// API Key：目标供应商环境变量为空时回退共享 auth.yml 存储值；仍为空则清空并提示，绝不把旧供应商的密钥发到新端点。
    /// <para>自定义供应商（ADR 0254）与 GUI 登录写入的密钥都在 auth.yml，切换时不回退读取会让「保存成功但切过去 401」。</para>
    /// </summary>
    private void ApplyApiKey(ProviderConfig provider, IProviderDefinition definition, List<string> notes) {
        var resolved = definition.ResolveApiKeyFromEnv();
        if (string.IsNullOrEmpty(resolved) && _fs is not null) {
            resolved = ConfigLoader.LoadStoredApiKeyAsync(definition.ProviderName, _fs).GetAwaiter().GetResult();  // style-allow: sync-block — SwitchTo 同步契约：auth.yml 读取用于切换时补齐存储凭据
        }
        if (!string.IsNullOrEmpty(resolved)) {
            provider.ApiKey = resolved;
            return;
        }

        provider.ApiKey = string.Empty;
        var envVar = definition.ApiKeyEnvironmentVariable;
        // 写回已经发生（调用方随后会打印「已切换」）：不能再叫用户「先配置再切换」——顺序反了
        notes.Add(string.IsNullOrEmpty(envVar)
            ? $"未找到供应商 {definition.ProviderName} 的 API Key：已切换，但下一轮请求会因认证失败报错 — 请配置凭据后重试，或切回有凭据的供应商。"
            : $"未找到供应商 {definition.ProviderName} 的 API Key（环境变量 {envVar} 或 auth.yml 均无）：已切换，但下一轮请求会因认证失败报错 — 请配置该环境变量或运行 /login 后重试，或切回有凭据的供应商。");
    }

    /// <summary>主模型：目标定义的默认模型；缺失时保留当前值（精简启动/目录缺失的降级）。</summary>
    private static string ResolveModelId(ProviderConfig provider, IProviderDefinition definition) {
        var defaultModelId = definition.DefaultModelId;
        return string.IsNullOrWhiteSpace(defaultModelId) ? provider.ModelId : defaultModelId;
    }

    /// <summary>快速模式：新模型不支持就关掉（请求侧只读 config.FastMode，只关台账等于没关），最后同步主模型台账。</summary>
    private void ApplyFastMode(IProviderDefinition definition, string modelId, List<string> notes) {
        if (_fastMode is null) return;
        // 首次启动/模型目录缺失时没有主模型可同步；FastModeService.SetPrimaryModel 明确拒绝空串，
        // 继续调用会让 `/vendor <name>` 直接抛致命错误（真机：全新配置切供应商 exit 1）。
        if (string.IsNullOrWhiteSpace(modelId)) return;

        var active = _fastMode.IsFastModeActive || (_config?.FastMode ?? false);
        if (active && !definition.SupportsFastMode(modelId)) {
            if (_config is not null) _config.FastMode = false;
            _fastMode.Deactivate();
            notes.Add($"模型 {modelId} 不支持快速模式，已自动关闭快速模式。");
        }

        _fastMode.SetPrimaryModel(modelId);
    }

    /// <summary>
    /// 努力级别：停在 max 而新模型不支持 max 时降为 high（与 set_model 的降级同口径，只降一档）。
    /// <para>为什么只处理 max：其余级别是用户明确选的，且请求体里只是不同档位；
    /// max 在 Anthropic 侧会展开成 64000 的 thinking 预算，不支持的模型直接报错。</para>
    /// </summary>
    private void ApplyEffort(IProviderDefinition definition, string modelId, List<string> notes) {
        if (_effortLevel is null) return;
        if (_effortLevel.Current != EffortLevel.Max) return;
        if (definition.SupportsMaxEffort(modelId)) return;

        _effortLevel.Set(EffortLevel.High);
        notes.Add($"模型 {modelId} 不支持 max effort，已降级为 high。");
    }
}
