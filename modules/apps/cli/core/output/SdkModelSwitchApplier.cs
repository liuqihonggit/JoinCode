namespace JoinCode.Cli.Output;

/// <summary>
/// 一次模型切换的结果（TASK150）— <see cref="ModelId"/> 与 <see cref="Error"/> 互斥：
/// 成功给实际生效模型，失败给可读原因。<see cref="Warning"/> 是「成功了但结果和你要的不一样」
/// （快速模式开着时请求仍走快速模型），不能并进 Error，否则客户端会把成功当失败。
/// </summary>
public readonly record struct SdkModelSwitchResult(string? ModelId, string? Error, string? Warning) {
    /// <summary>切换成功 — 记下实际生效模型（别名/`default` 都已解析成真实 id）。</summary>
    /// <param name="modelId">实际生效模型 id</param>
    /// <param name="warning">可选的附加提醒</param>
    /// <returns>结果</returns>
    public static SdkModelSwitchResult Applied(string modelId, string? warning = null) => new(modelId, null, warning);

    /// <summary>切换失败 — 原因要带「下一步怎么做」。</summary>
    /// <param name="error">可读原因</param>
    /// <returns>结果</returns>
    public static SdkModelSwitchResult Rejected(string error) => new(null, error, null);
}

/// <summary>
/// 模型切换应用器（TASK150）— 把 <c>control_request/set_model</c> 的协议字符串落到运行期配置。
/// <para><b>为什么会写回就生效</b>：<c>IFastModeService.SetPrimaryModel</c> 原地改的
/// <c>WorkflowConfig.Provider.ModelId</c> 就是装配期交给内核的那个实例
/// （<c>ServiceRegistration.Kernel.cs:15</c>），而四个 QueryService 每轮请求都读它的
/// <c>ModelId</c>（<c>OpenAIQueryService.cs:274</c> 等）。所以这里不需要给请求链路加钩子，
/// 也不能只改内存台账 —— 只改台账等于没切。</para>
/// <para><b>为什么先校验目录</b>：请求期对未注册模型有 GRD016 硬校验，等到回合失败才发现
/// 「模型名打错了」，客户端拿到的是一轮失败而不是一条 control_response.error。
/// 在控制面这一层就拦住，错误信息还能带上已注册清单与注册方法。</para>
/// </summary>
public static class SdkModelSwitchApplier {
    /// <summary>特殊值：回落到当前供应商的默认模型（对齐 <c>/model default</c>）。</summary>
    public const string DefaultModelSentinel = "default";

    /// <summary>错误信息里列出的候选上限 —— 模型多的供应商列全了读不动。</summary>
    private static readonly int MaxListedModels = FeatureFlagCatalog.GetInt("SdkModelSwitchApplier.MaxListedModels"); // yaml默认 8

    /// <summary>
    /// 构造应用器（从容器解析运行期配置）。
    /// </summary>
    /// <param name="services">服务容器</param>
    /// <returns>应用器；缺少快速模式服务（模型切换的唯一入口）时为 <c>null</c>，控制面据此回 error</returns>
    public static Func<string, SdkModelSwitchResult>? Create(IServiceProvider services) {
        ArgumentNullException.ThrowIfNull(services);

        if (services.GetService<IFastModeService>() is not { } fastMode)
            return null;

        var catalog = services.GetService<IModelCatalog>();
        var config = services.GetService<WorkflowConfig>();
        // 请求侧真相在这里：ChatOptionsFactory 每轮读 ExecutionSettingsProvider.FastMode/FastModelId/EffortLevel。
        // IFastModeService.IsFastModeActive 只是界面台账，两者会不同步（/fast 从前只改台账）。
        var settings = services.GetService<IExecutionSettingsProvider>();
        return requested => Apply(requested, catalog, fastMode, config, settings);
    }

    /// <summary>应用一次切换：解析 → 校验 → 能力降级 → 写回 → 报告实际生效模型。</summary>
    /// <param name="requested">客户端给的模型 id、别名或 <c>default</c></param>
    /// <param name="catalog">模型目录（精简启动形态可为 <c>null</c>）</param>
    /// <param name="fastMode">快速模式服务（模型切换的唯一入口，写回由它负责）</param>
    /// <param name="config">工作流配置（取当前供应商，并承载快速模式开关）</param>
    /// <param name="settings">执行设置（请求侧读取的快速模式/effort 真相）</param>
    /// <returns>切换结果</returns>
    private static SdkModelSwitchResult Apply(
        string requested,
        IModelCatalog? catalog,
        IFastModeService fastMode,
        WorkflowConfig? config,
        IExecutionSettingsProvider? settings) {
        var vendor = config?.Provider?.Vendor
            ?? Environment.GetEnvironmentVariable(JccEnvVar.Vendor.ToValue())
            ?? VendorKind.OpenAi.ToValue();

        if (requested.Trim().Equals(DefaultModelSentinel, StringComparison.OrdinalIgnoreCase)) {
            if (catalog is null)
                return SdkModelSwitchResult.Rejected(
                    $"无法把模型切成 \"{DefaultModelSentinel}\"：引擎未提供模型目录（IModelCatalog），无从知道供应商 {vendor} 的默认模型。请显式传模型 id，或在 ~/.jcc/providers_llm/{vendor}/models.yml 注册模型。");
            var defaultModel = catalog.GetDefaultModelForProvider(vendor);
            if (string.IsNullOrWhiteSpace(defaultModel))
                return SdkModelSwitchResult.Rejected($"供应商 {vendor} 没有配置默认模型；请显式传模型 id。");
            return ApplyResolved(defaultModel, catalog, fastMode, config, settings, vendor);
        }

        var resolved = catalog?.ResolveAlias(requested, vendor) ?? requested;
        if (catalog is not null
            && !catalog.GetModelsForProvider(vendor).Any(m => m.Id.Equals(resolved, StringComparison.OrdinalIgnoreCase))) {
            // 目录缺失（精简启动）时不过滤：与 /model 的「切换原样透传」降级一致，
            // 否则 SDK 在无目录形态下连已能跑的模型都切不了。
            return SdkModelSwitchResult.Rejected(
                $"模型 '{requested}' 未在供应商 {vendor} 的模型目录中注册（请求期会被 GRD016 拦下）。已注册：{DescribeModels(catalog.GetModelsForProvider(vendor))}。如需新增，写入 ~/.jcc/providers_llm/{vendor}/models.yml 后重启。");
        }

        return ApplyResolved(resolved, catalog, fastMode, config, settings, vendor);
    }

    /// <summary>
    /// 写回主模型，并复用 <c>/model</c> 链的两条能力降级，最后读回「下一轮请求真正会用的模型」。
    /// </summary>
    /// <param name="modelId">已解析的真实模型 id</param>
    /// <param name="catalog">模型目录（能力判定）</param>
    /// <param name="fastMode">快速模式服务</param>
    /// <param name="config">工作流配置（快速模式开关的承载者）</param>
    /// <param name="settings">执行设置（请求侧真相）</param>
    /// <param name="vendor">当前供应商</param>
    /// <returns>切换结果</returns>
    private static SdkModelSwitchResult ApplyResolved(
        string modelId,
        IModelCatalog? catalog,
        IFastModeService fastMode,
        WorkflowConfig? config,
        IExecutionSettingsProvider? settings,
        string vendor) {
        var notes = new List<string>();
        // 快速模式是否生效：两条读法都给（config 是 /fast 现在原地写的那个实例，
        // settings 是 ChatOptionsFactory 读的入口）。任一为真就算开着 —— 宁可少报「已切」，
        // 也不要让客户端以为换了模型、实际下一轮还走快速模型。
        var fastActive = (config?.FastMode ?? false) || (settings?.FastMode ?? false);

        // 降级 1（对齐 /model 的 handleFastModeAutoOff）：新模型不支持快速模式就关掉它。
        // 关必须关在 config 上 —— 请求侧只读 config.FastMode，光 Deactivate 台账等于没关。
        if (fastActive && catalog is not null && !catalog.SupportsFastMode(modelId, vendor)) {
            if (config is not null) {
                config.FastMode = false;
            }
            fastMode.Deactivate();
            fastActive = false;
            notes.Add($"模型 {modelId} 不支持快速模式，已自动关闭快速模式。");
        }

        // 降级 2（对齐 /model 的 effortAutoDowngrade）：不支持 max effort 就降到 high。
        if (settings is { EffortLevel: EffortLevel.Max } && catalog is not null && !catalog.SupportsMaxEffort(modelId, vendor)) {
            settings.EffortLevel = EffortLevel.High;
            notes.Add($"模型 {modelId} 不支持 max effort，已降级为 high。");
        }

        fastMode.SetPrimaryModel(modelId);

        // 快速模式仍开着时请求走快速模型（ChatOptions.FastModelId），主模型再新也不会被用到；
        // 此时回「已切到 modelId」就是在骗客户端 —— 回实际生效值。
        if (fastActive && settings?.FastModelId is { Length: > 0 } fastModelId) {
            notes.Add($"快速模式开启中：主模型已设为 {modelId}，但下一轮请求仍用快速模型 {fastModelId}；如需立即使用，请先关闭快速模式。");
            return SdkModelSwitchResult.Applied(fastModelId, Join(notes));
        }

        return SdkModelSwitchResult.Applied(modelId, Join(notes));
    }

    /// <summary>把若干条提醒拼成一句（无提醒返回 <c>null</c>）。</summary>
    /// <param name="notes">提醒</param>
    /// <returns>拼接结果</returns>
    private static string? Join(List<string> notes) => notes.Count == 0 ? null : string.Join(" ", notes);

    /// <summary>把已注册模型 id 列成一行候选（超出上限折叠）。</summary>
    /// <param name="models">模型清单</param>
    /// <returns>可读候选清单</returns>
    private static string DescribeModels(IReadOnlyList<ModelEntry> models) {
        if (models.Count == 0)
            return "（无）";
        var listed = string.Join(", ", models.Take(MaxListedModels).Select(m => m.Id));
        return models.Count > MaxListedModels ? $"{listed} 等 {models.Count} 个" : listed;
    }
}
