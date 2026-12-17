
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
        // 全新配置里 Vendor 可能是空串：切换回执里显示 " → anthropic" 会让用户以为当前供应商丢了
        var currentVendorDisplay = string.IsNullOrWhiteSpace(currentVendor) ? "未设置" : currentVendor;

        // 无参 / list → 列出已注册供应商（枚举顺序 + 注册表过滤，避免列出选了会失败的未注册项）并标记当前
        if (string.IsNullOrEmpty(args) || args is "list" or "ls") {
            TerminalHelper.WriteLine("=== 可用供应商 ===");
            var registered = ChatCommandBase.GetService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry))
                ?.GetRegisteredProviders() ?? [];
            var registeredSet = registered.Length > 0
                ? new HashSet<string>(registered, StringComparer.OrdinalIgnoreCase)
                : null;
            var marked = false;
            foreach (var kind in Enum.GetValues<VendorKind>()) {
                var value = kind.ToValue();
                var isCurrent = value.Equals(currentVendor, StringComparison.OrdinalIgnoreCase);
                if (registeredSet is not null && !isCurrent && !registeredSet.Contains(value)) {
                    continue;
                }

                if (isCurrent) marked = true;
                TerminalHelper.WriteLine($"  {value}{(isCurrent ? " ← 当前" : string.Empty)}");
            }
            if (!marked) {
                // 默认配置走 Hub 托管、hub 不在 VendorKind 枚举里：没有这行就整页没有任何「当前」标记
                var suffix = string.Equals(config.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase)
                    ? "Hub 托管（供应商与模型由 Hub 下发；/vendor <名称> 会脱离托管改为直连）"
                    : "未设置";
                TerminalHelper.WriteLine($"  当前供应商: {currentVendorDisplay} — {suffix}");
            }
            return ChatCommandResult.Continue();
        }

        // list/ls 是只读子命令：带多余参数时必须报用法，不能落到「未知供应商: list extra」
        if (args.StartsWith("list ", StringComparison.Ordinal) || args.StartsWith("ls ", StringComparison.Ordinal)) {
            TerminalHelper.WriteLine($"用法: /vendor list{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        // 支持 /vendor set <name> 的动词写法；供应商名本身不含空格
        if (args.Equals("set", StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"用法: /vendor set <provider>{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        if (args.StartsWith("set ", StringComparison.OrdinalIgnoreCase)) {
            args = args[4..].Trim();
            if (args.Length == 0 || args.Contains(' ', StringComparison.Ordinal)) {
                TerminalHelper.WriteLine($"用法: /vendor set <provider>{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
        }

        // 校验目标供应商（FromValue 大小写不敏感由枚举值精确匹配保证）
        var target = VendorKindExtensions.FromValue(args);
        if (target is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知供应商: {args}。输入 /vendor 查看可用列表{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var targetValue = target.Value.ToValue();
        if (targetValue.Equals(currentVendor, StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"当前已是 {targetValue}，无需切换");
            return ChatCommandResult.Continue();
        }

        // Hub 托管下供应商由 Hub 按模型调度；本地切换会把协议/端点改回直连 —— 必须明说已脱离托管
        var wasHubManaged = string.Equals(config.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase);

        var switchService = ChatCommandBase.GetService<IProviderSwitchService>(context, typeof(IProviderSwitchService));
        if (switchService is not null) {
            var switched = switchService.SwitchTo(targetValue);
            if (!switched.Applied) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}{switched.Error}{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            var saved = await PersistProfileAsync(context, targetValue).ConfigureAwait(false);
            TerminalHelper.WriteLine($"已切换供应商: {currentVendorDisplay} → {switched.Vendor}" +
                (string.IsNullOrEmpty(switched.ModelId) ? string.Empty : $"（默认模型: {switched.ModelId}）"));
            foreach (var note in switched.Notes) {
                TerminalHelper.WriteLine($"  {note}");
            }
            // 端点是切换后唯一直观可见的「请求到底发去哪」凭据：此前只在单测里验过，
            // 用户与探针都只能猜（TASK151 §8.1）。
            TerminalHelper.WriteLine($"  端点: {DescribeEndpoint(config)}");
            if (wasHubManaged) {
                TerminalHelper.WriteLine($"  {TerminalColors.Warning}已退出 Hub 托管：后续请求直连 {switched.Vendor}，不再经本机 Hub 路由；如需回到托管请重启 jcc{AnsiStyleEnumConstants.Reset}");
            }
            if (!saved) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
            }
            return ChatCommandResult.Continue();
        }

        // 降级：装配里没有配置域（精简启动/测试装配）时只改 Vendor + 默认模型，并说明重启才完全生效。
        // 生产路径由 IProviderSwitchService 一次写齐六项（ADR 0170），这里不再重复那套解析。
        // 目录缺失（精简启动）时默认模型保持原值不跟随（TASK065 补测代理登记 bug —
        // 原 [APP003] 未捕获异常传播 REPL，对齐 ModelCommand/EffortCommand 降级先例）
        var defaultModelId = ResolveCatalog(context)?.GetDefaultModelForProvider(targetValue) ?? string.Empty;
        var currentProvider = config.Provider
            ?? throw new InvalidOperationException("WorkflowConfig 缺少 Provider 配置");
        currentProvider.Vendor = targetValue;
        if (!string.IsNullOrEmpty(defaultModelId)) {
            currentProvider.ModelId = defaultModelId;
        }

        if (!string.IsNullOrEmpty(defaultModelId)) {
            var fastModeService = ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService));
            fastModeService?.SetPrimaryModel(defaultModelId);
        }

        var fallbackSaved = await PersistProfileAsync(context, targetValue).ConfigureAwait(false);

        TerminalHelper.WriteLine($"已切换供应商: {currentVendorDisplay} → {targetValue}" +
            (string.IsNullOrEmpty(defaultModelId) ? string.Empty : $"（默认模型: {defaultModelId}）"));
        // 说清哪一半已生效、哪一半要重启：这条降级路径不换协议实现。
        TerminalHelper.WriteLine("  协议与端点仍按启动时的配置发请求，重启后完全生效。");
        if (!fallbackSaved) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
        }
        return ChatCommandResult.Continue();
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