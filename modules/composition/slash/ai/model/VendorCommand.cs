namespace JoinCode.ChatCommands;

/// <summary>
/// /vendor 命令 — 查看、切换、测试与自定义 LLM 供应商（免登录可用：未登录时也要能先配置自定义供应商再登录）
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Vendor, Description = "查看或切换 LLM 供应商", Usage = "/vendor [list|provider|set provider]", Category = ChatCommandCategory.Model, ArgumentHint = "[list|provider|set provider]", IsAvailableWithoutLogin = true)]
// Enum 列表委托 VendorKindEnumConstants + CrudActionEnumConstants.List,与 VendorKind 枚举保持同步
[ChatCommandArg("name", Type = "string", Description = "供应商名称或 list", Enum = [VendorKindEnumConstants.OpenAi, VendorKindEnumConstants.Anthropic, VendorKindEnumConstants.DeepSeek, VendorKindEnumConstants.Azure, VendorKindEnumConstants.Agnes, VendorKindEnumConstants.Sensenova, VendorKindEnumConstants.Bedrock, VendorKindEnumConstants.Zhipu, VendorKindEnumConstants.Jev, CrudActionEnumConstants.List])]
public sealed partial class VendorCommand : ChatCommandBase {
    /// <summary>
    /// 执行供应商命令,无参或 list 时列出全部供应商,否则切换到目标供应商并同步默认模型与持久化配置
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数与工作流配置</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArgs = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            PrintHelp();
            return ChatCommandResult.Continue();
        }
        if (await TryExecuteCustomAsync(context, rawArgs).ConfigureAwait(false)) return ChatCommandResult.Continue();

        var args = rawArgs.ToLowerInvariant();
        var config = context.GetCommandServices().WorkflowConfig;
        if (config is null) {
            ChatCommandBase.HandleError("供应商切换", new InvalidOperationException("引擎未就绪：缺少 WorkflowConfig"));
            return ChatCommandResult.Continue();
        }
        var currentVendor = config.Provider?.Vendor ?? VendorKind.OpenAi.ToValue();
        var currentVendorDisplay = string.IsNullOrWhiteSpace(currentVendor) ? "未设置" : currentVendor;
        if (string.IsNullOrEmpty(args) || args is "list" or "ls") {
            await ShowVendorListAsync(context, config, currentVendor, currentVendorDisplay).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }
        if (TryRejectInvalidArgs(args, out var normalizedArgs)) return ChatCommandResult.Continue();
        var (targetValue, profile) = await ResolveSwitchTargetAsync(context, normalizedArgs).ConfigureAwait(false);
        if (targetValue is null) {
            PrintUnknownVendor(normalizedArgs);
            return ChatCommandResult.Continue();
        }
        if (targetValue.Equals(currentVendor, StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"当前已是 {targetValue}，无需切换");
            return ChatCommandResult.Continue();
        }
        var wasHubManaged = string.Equals(config.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase);
        var switchService = ChatCommandBase.GetService<IProviderSwitchService>(context, typeof(IProviderSwitchService));
        if (switchService is not null) {
            await SwitchWithServiceAsync(context, config, switchService, targetValue, currentVendorDisplay, wasHubManaged, profile).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }
        await SwitchWithoutServiceAsync(context, config, targetValue, currentVendorDisplay, profile).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private void PrintHelp() {
        TerminalHelper.WriteLine($"用法: {Usage}");
        TerminalHelper.WriteLine("示例: /vendor list；/vendor openai；/vendor set anthropic");
        if (!JccFeatureFlags.CustomVendorEnabled) {
            TerminalHelper.WriteLine("（自定义供应商功能当前关闭：开关 JCC_CUSTOM_VENDOR=false）");
            return;
        }
        TerminalHelper.WriteLine("自定义供应商（定义存于 ~/.jcc/vendors.yml，全部字段为字符串）：");
        TerminalHelper.WriteLine("  /vendor add <名称> <协议> <接入点> <模型> [思考深度] [API Key]");
        TerminalHelper.WriteLine("      例: /vendor add my-deepseek openai-compatible https://api.deepseek.com deepseek-chat high");
        TerminalHelper.WriteLine("      字段省略时进入交互输入；API Key 写 - 走密码框，写 env:变量名 引用环境变量");
        TerminalHelper.WriteLine("  /vendor test [名称]      按协议探测模型列表，验证接入点与 API Key");
        TerminalHelper.WriteLine("  /vendor remove <名称>    删除自定义供应商（同步移除已存 API Key）");
        TerminalHelper.WriteLine("说明: 预设供应商 = 同样字段 + 登录引导（注册网址等），见 resources/guard/vendor_inferences.yml");
    }

    /// <summary>查找供应商档案（内置预设或自定义）；自定义受功能开关门控。</summary>
    internal static async Task<VendorProfile?> FindProfileAsync(ChatCommandContext context, string? vendor) {
        if (string.IsNullOrWhiteSpace(vendor)) return null;
        var catalog = await LoadCatalogAsync(context).ConfigureAwait(false);
        return catalog.TryGet(vendor.Trim());
    }

    /// <summary>加载合并目录（预设 + 自定义）；自定义文件损坏时告警并只保留预设。</summary>
    private static async Task<VendorProfileCatalog> LoadCatalogAsync(ChatCommandContext context) {
        IReadOnlyList<VendorProfile> custom = [];
        if (JccFeatureFlags.CustomVendorEnabled) {
            var fs = context.GetCommandServices().FileSystem;
            try {
                custom = await VendorProfileStore.LoadCustomAsync(fs, cancellationToken: context.CancellationToken).ConfigureAwait(false);
            } catch (VendorValidationException ex) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}自定义供应商定义读取失败，已忽略：{ex.Message}{AnsiStyleEnumConstants.Reset}");
            }
        }
        return new VendorProfileCatalog(VendorProfileStore.Presets, custom);
    }

    private static async Task<(string? Target, VendorProfile? Profile)> ResolveSwitchTargetAsync(ChatCommandContext context, string args) {
        var profile = await FindProfileAsync(context, args).ConfigureAwait(false);
        if (profile is not null) return (profile.Vendor, profile);
        var preset = VendorKindExtensions.FromValue(args);
        return preset is null ? (null, null) : (preset.Value.ToValue(), VendorProfileStore.TryGetPreset(preset.Value.ToValue()));
    }

    private static void PrintUnknownVendor(string args) {
        TerminalHelper.WriteLine($"{TerminalColors.Error}未知供应商: {args}。输入 /vendor 查看可用列表{AnsiStyleEnumConstants.Reset}");
        var providerPath = ExtensionPointRegistry.Get("llm-provider") is { } point
            ? ExtensionPointRegistry.DisplayPath(point)
            : string.Empty;
        if (providerPath.Length > 0)
            TerminalHelper.WriteLine($"  新增供应商属于目录扩展（不需要改配置键）：在 {providerPath} 新建 config.yml");
        if (JccFeatureFlags.CustomVendorEnabled)
            TerminalHelper.WriteLine("  也可以新增自定义供应商：/vendor add <名称> <协议> <接入点> <模型> [思考深度] [API Key]");
    }

    private static async Task ShowVendorListAsync(ChatCommandContext context, WorkflowConfig config, string currentVendor, string currentVendorDisplay) {
        TerminalHelper.WriteLine("=== 可用供应商 ===");
        var registered = ChatCommandBase.GetOptionalService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry))
            ?.GetRegisteredProviders() ?? [];
        var registeredSet = registered.Length > 0 ? new HashSet<string>(registered, StringComparer.OrdinalIgnoreCase) : null;
        var catalog = await LoadCatalogAsync(context).ConfigureAwait(false);
        var marked = false;
        foreach (var profile in catalog.All) {
            var isCurrent = profile.Vendor.Equals(currentVendor, StringComparison.OrdinalIgnoreCase);
            if (profile.IsPreset && registeredSet is not null && !isCurrent && !registeredSet.Contains(profile.Vendor)) continue;
            if (isCurrent) marked = true;
            TerminalHelper.WriteLine($"  {profile.Vendor}{(isCurrent ? " ← 当前" : string.Empty)}{DescribeProfileSuffix(profile)}");
        }
        if (!marked) {
            var suffix = string.Equals(config.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase)
                ? "Hub 托管（供应商与模型由 Hub 下发；/vendor <名称> 会脱离托管改为直连）"
                : "未设置";
            TerminalHelper.WriteLine($"  当前供应商: {currentVendorDisplay} — {suffix}");
        }
        if (JccFeatureFlags.CustomVendorEnabled)
            TerminalHelper.WriteLine("  自定义供应商: /vendor add <名称> <协议> <接入点> <模型> [思考深度] [API Key]；/vendor --help 查看说明");
    }

    private static string DescribeProfileSuffix(VendorProfile profile) {
        var endpoint = string.IsNullOrWhiteSpace(profile.Endpoint) ? "需自备接入点" : profile.Endpoint;
        var parts = new List<string> { profile.IsCustom ? "自定义" : profile.DisplayName, profile.Protocol, endpoint };
        if (!string.IsNullOrWhiteSpace(profile.Model)) parts.Add($"模型 {profile.Model}");
        if (!string.IsNullOrWhiteSpace(profile.Effort)) parts.Add($"思考深度 {profile.Effort}");
        return $"（{string.Join(" · ", parts)}）";
    }

    private static bool TryRejectInvalidArgs(string args, out string normalizedArgs) {
        normalizedArgs = args;
        if (args.StartsWith("list ", StringComparison.Ordinal) || args.StartsWith("ls ", StringComparison.Ordinal)) {
            TerminalHelper.WriteLine($"用法: /vendor list{AnsiStyleEnumConstants.Reset}");
            return true;
        }
        if (args.Equals("set", StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"用法: /vendor set <provider>{AnsiStyleEnumConstants.Reset}");
            return true;
        }
        if (!args.StartsWith("set ", StringComparison.OrdinalIgnoreCase)) return false;
        normalizedArgs = args[4..].Trim();
        if (normalizedArgs.Length > 0 && !normalizedArgs.Contains(' ', StringComparison.Ordinal)) return false;
        TerminalHelper.WriteLine($"用法: /vendor set <provider>{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    private static async Task SwitchWithServiceAsync(ChatCommandContext context, WorkflowConfig config, IProviderSwitchService switchService, string targetValue, string currentVendorDisplay, bool wasHubManaged, VendorProfile? profile) {
        var switched = switchService.SwitchTo(targetValue);
        if (!switched.Applied) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{switched.Error}{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var saved = await PersistProfileAsync(context, targetValue).ConfigureAwait(false);
        TerminalHelper.WriteLine($"已切换供应商: {currentVendorDisplay} → {switched.Vendor}" +
            (string.IsNullOrEmpty(switched.ModelId) ? string.Empty : $"（默认模型: {switched.ModelId}）"));
        foreach (var note in switched.Notes) TerminalHelper.WriteLine($"  {note}");
        TerminalHelper.WriteLine($"  端点: {DescribeEndpoint(config)}");
        if (wasHubManaged) {
            TerminalHelper.WriteLine($"  {TerminalColors.Warning}已退出 Hub 托管：后续请求直连 {switched.Vendor}，不再经本机 Hub 路由；如需回到托管请重启 jcc{AnsiStyleEnumConstants.Reset}");
        }
        if (!saved) TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
        if (profile is { IsCustom: true }) await ApplyEffortAsync(context, profile.Effort).ConfigureAwait(false);
    }

    private static async Task SwitchWithoutServiceAsync(ChatCommandContext context, WorkflowConfig config, string targetValue, string currentVendorDisplay, VendorProfile? profile) {
        var customModel = profile is { IsCustom: true } && !string.IsNullOrWhiteSpace(profile.Model) ? profile.Model : null;
        var defaultModelId = customModel ?? ResolveCatalog(context)?.GetDefaultModelForProvider(targetValue) ?? string.Empty;
        var currentProvider = config.Provider ?? throw new InvalidOperationException("WorkflowConfig 缺少 Provider 配置");
        currentProvider.Vendor = targetValue;
        ApplyProfileToProvider(currentProvider, profile);
        if (!string.IsNullOrEmpty(defaultModelId)) {
            currentProvider.ModelId = defaultModelId;
            ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService))?.SetPrimaryModel(defaultModelId);
        }
        var fallbackSaved = await PersistProfileAsync(context, targetValue).ConfigureAwait(false);
        TerminalHelper.WriteLine($"已切换供应商: {currentVendorDisplay} → {targetValue}" +
            (string.IsNullOrEmpty(defaultModelId) ? string.Empty : $"（默认模型: {defaultModelId}）"));
        TerminalHelper.WriteLine("  协议与端点仍按启动时的配置发请求，重启后完全生效。");
        if (!fallbackSaved) TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
        if (profile is { IsCustom: true }) await ApplyEffortAsync(context, profile.Effort).ConfigureAwait(false);
    }

    private static void ApplyProfileToProvider(ProviderConfig provider, VendorProfile? profile) {
        if (profile is null) return;
        if (!string.IsNullOrWhiteSpace(profile.Protocol)) provider.Protocol = profile.Protocol;
        if (!profile.IsCustom) return;
        if (!string.IsNullOrWhiteSpace(profile.Endpoint)) provider.Endpoint = profile.Endpoint;
        if (string.IsNullOrWhiteSpace(profile.ApiKeyEnvVar)) return;
        var fromEnv = Environment.GetEnvironmentVariable(profile.ApiKeyEnvVar);
        if (!string.IsNullOrEmpty(fromEnv)) provider.ApiKey = fromEnv;
    }

    /// <summary>持久化 profile — 与 TUI 选择器同一键（<see cref="ConfigKeys.Profile"/>）；无配置服务视为成功（精简启动）。</summary>
    private static async Task<bool> PersistProfileAsync(ChatCommandContext context, string vendor) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) return true;

        return await configService.SetAsync(ConfigKeys.Profile, vendor, context.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 实际生效端点的可读描述 — 空端点表示「走协议内置默认地址」，这是 openai/anthropic 定义的常态；
    /// 被 <see cref="JccEnvVar.Endpoint"/> 钉住时要说清来源，否则用户会以为切换把端点弄丢了。
    /// </summary>
    private static string DescribeEndpoint(WorkflowConfig config) {
        var endpoint = config.Provider?.Endpoint;
        var protocol = config.Provider?.Protocol ?? "未知协议";
        if (string.IsNullOrEmpty(endpoint)) {
            return $"协议默认地址（{protocol}）";
        }

        return IsEndpointPinned()
            ? $"{endpoint}（{JccEnvVar.Endpoint.ToValue()} 指定，切换不覆盖）"
            : endpoint;
    }

    /// <summary>端点是否被环境变量钉住（本地 mock / 企业网关的显式覆盖）。</summary>
    private static bool IsEndpointPinned()
        => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue()));

    /// <summary>模型目录可空解析（catalog 缺失精简启动形态 — 切换降级不跟随默认模型）。</summary>
    private static IModelCatalog? ResolveCatalog(ChatCommandContext context) {
        return ChatCommandBase.GetService<IModelCatalog>(context, typeof(IModelCatalog));
    }
}
