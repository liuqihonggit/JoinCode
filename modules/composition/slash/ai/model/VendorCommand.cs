
namespace JoinCode.ChatCommands;

/// <summary>
/// /vendor 命令 — 查看或切换 LLM 供应商
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Vendor, Description = "查看或切换 LLM 供应商", Usage = "/vendor [list|provider|set provider]", Category = ChatCommandCategory.Model, ArgumentHint = "[list|provider|set provider]")]
// Enum 列表委托 VendorKindEnumConstants + CrudActionEnumConstants.List,与 VendorKind 枚举保持同步
[ChatCommandArg("name", Type = "string", Description = "供应商名称或 list", Enum = [VendorKindEnumConstants.OpenAi, VendorKindEnumConstants.Anthropic, VendorKindEnumConstants.DeepSeek, VendorKindEnumConstants.Azure, VendorKindEnumConstants.Agnes, VendorKindEnumConstants.Sensenova, VendorKindEnumConstants.Bedrock, VendorKindEnumConstants.Zhipu, VendorKindEnumConstants.Jev, CrudActionEnumConstants.List])]
public sealed class VendorCommand : ChatCommandBase {
    /// <summary>
    /// 执行供应商命令,无参或 list 时列出全部供应商,否则切换到目标供应商并同步默认模型与持久化配置
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数与工作流配置</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>

    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArgs = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /vendor list；/vendor openai；/vendor set anthropic");
            return ChatCommandResult.Continue();
        }

        var args = rawArgs.ToLowerInvariant();
        var config = context.GetCommandServices().WorkflowConfig;
        if (config is null) {
            ChatCommandBase.HandleError("供应商切换", new InvalidOperationException("引擎未就绪：缺少 WorkflowConfig"));
            return ChatCommandResult.Continue();
        }
        var currentVendor = config.Provider?.Vendor ?? VendorKind.OpenAi.ToValue();
        var currentVendorDisplay = string.IsNullOrWhiteSpace(currentVendor) ? "未设置" : currentVendor;
        if (string.IsNullOrEmpty(args) || args is "list" or "ls") {
            ShowVendorList(context, config, currentVendor, currentVendorDisplay);
            return ChatCommandResult.Continue();
        }
        if (TryRejectInvalidArgs(args, out var normalizedArgs)) return ChatCommandResult.Continue();
        args = normalizedArgs;
        var target = VendorKindExtensions.FromValue(args);
        if (target is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知供应商: {args}。输入 /vendor 查看可用列表{AnsiStyleEnumConstants.Reset}");
            var providerPath = ExtensionPointRegistry.Get("llm-provider") is { } point
                ? ExtensionPointRegistry.DisplayPath(point)
                : string.Empty;
            if (providerPath.Length > 0)
                TerminalHelper.WriteLine($"  新增供应商属于目录扩展（不需要改配置键）：在 {providerPath} 新建 config.yml");
            return ChatCommandResult.Continue();
        }
        var targetValue = target.Value.ToValue();
        if (targetValue.Equals(currentVendor, StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"当前已是 {targetValue}，无需切换");
            return ChatCommandResult.Continue();
        }
        var wasHubManaged = string.Equals(config.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase);
        var switchService = ChatCommandBase.GetService<IProviderSwitchService>(context, typeof(IProviderSwitchService));
        if (switchService is not null) {
            await SwitchWithServiceAsync(context, config, switchService, targetValue, currentVendorDisplay, wasHubManaged).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }
        await SwitchWithoutServiceAsync(context, config, targetValue, currentVendorDisplay).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static void ShowVendorList(ChatCommandContext context, WorkflowConfig config, string currentVendor, string currentVendorDisplay) {
        TerminalHelper.WriteLine("=== 可用供应商 ===");
        var registered = ChatCommandBase.GetService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry))
            ?.GetRegisteredProviders() ?? [];
        var registeredSet = registered.Length > 0 ? new HashSet<string>(registered, StringComparer.OrdinalIgnoreCase) : null;
        var marked = false;
        foreach (var kind in Enum.GetValues<VendorKind>()) {
            var value = kind.ToValue();
            var isCurrent = value.Equals(currentVendor, StringComparison.OrdinalIgnoreCase);
            if (registeredSet is not null && !isCurrent && !registeredSet.Contains(value)) continue;
            if (isCurrent) marked = true;
            TerminalHelper.WriteLine($"  {value}{(isCurrent ? " ← 当前" : string.Empty)}");
        }
        if (!marked) {
            var suffix = string.Equals(config.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase)
                ? "Hub 托管（供应商与模型由 Hub 下发；/vendor <名称> 会脱离托管改为直连）"
                : "未设置";
            TerminalHelper.WriteLine($"  当前供应商: {currentVendorDisplay} — {suffix}");
        }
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

    private static async Task SwitchWithServiceAsync(ChatCommandContext context, WorkflowConfig config, IProviderSwitchService switchService, string targetValue, string currentVendorDisplay, bool wasHubManaged) {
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
    }

    private static async Task SwitchWithoutServiceAsync(ChatCommandContext context, WorkflowConfig config, string targetValue, string currentVendorDisplay) {
        var defaultModelId = ResolveCatalog(context)?.GetDefaultModelForProvider(targetValue) ?? string.Empty;
        var currentProvider = config.Provider ?? throw new InvalidOperationException("WorkflowConfig 缺少 Provider 配置");
        currentProvider.Vendor = targetValue;
        if (!string.IsNullOrEmpty(defaultModelId)) {
            currentProvider.ModelId = defaultModelId;
            ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService))?.SetPrimaryModel(defaultModelId);
        }
        var fallbackSaved = await PersistProfileAsync(context, targetValue).ConfigureAwait(false);
        TerminalHelper.WriteLine($"已切换供应商: {currentVendorDisplay} → {targetValue}" +
            (string.IsNullOrEmpty(defaultModelId) ? string.Empty : $"（默认模型: {defaultModelId}）"));
        TerminalHelper.WriteLine("  协议与端点仍按启动时的配置发请求，重启后完全生效。");
        if (!fallbackSaved) TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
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
