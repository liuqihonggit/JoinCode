namespace JoinCode.ChatCommands;

/// <summary>
/// /vendor 自定义供应商部分 — add / test / remove（共享实现来自 L1 Guard.Configuration，
/// 与 GUI 供应商面板同一套校验、存储与连接测试，ADR 0255）。
/// </summary>
public sealed partial class VendorCommand {
    private static async Task<bool> TryExecuteCustomAsync(ChatCommandContext context, string rawArgs) {
        if (ChatCommandBase.TryTakeSubCommand(rawArgs, "add", out _)) {
            await AddCustomVendorAsync(context).ConfigureAwait(false);
            return true;
        }
        if (ChatCommandBase.TryTakeSubCommand(rawArgs, "test", out _)) {
            await TestVendorConnectionAsync(context).ConfigureAwait(false);
            return true;
        }
        if (ChatCommandBase.TryTakeSubCommand(rawArgs, "remove", out _) || ChatCommandBase.TryTakeSubCommand(rawArgs, "rm", out _)) {
            await RemoveCustomVendorAsync(context).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    private static bool EnsureCustomVendorEnabled(string action) {
        if (JccFeatureFlags.CustomVendorEnabled) return true;
        TerminalHelper.WriteLine($"{TerminalColors.Warning}自定义供应商功能已关闭（开关 JCC_CUSTOM_VENDOR=false），{action}不可用{AnsiStyleEnumConstants.Reset}");
        return false;
    }

    private static void PrintAddUsage() {
        TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /vendor add <名称> <协议> <接入点> <模型> [思考深度] [API Key]{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("  例: /vendor add my-deepseek openai-compatible https://api.deepseek.com deepseek-chat high");
        TerminalHelper.WriteLine("  字段省略时进入交互输入；API Key 写 - 走密码框，写 env:变量名 引用环境变量");
    }

    private static async Task AddCustomVendorAsync(ChatCommandContext context) {
        if (!EnsureCustomVendorEnabled("新增自定义供应商")) return;
        var tokens = ChatCommandBase.GetSplitArgs(context);
        var positional = tokens.Length > 1 ? tokens[1..] : [];
        var input = positional.Length == 0 ? PromptAddInput(context) : InputFromTokens(context, positional);
        if (input is null) return;
        await SaveAndActivateAsync(context, input).ConfigureAwait(false);
    }

    private static VendorProfileInput? InputFromTokens(ChatCommandContext context, string[] tokens) {
        if (tokens.Length is < 4 or > 6) {
            PrintAddUsage();
            return null;
        }
        var effort = tokens.Length > 4 ? tokens[4] : string.Empty;
        if (effort == "-") effort = string.Empty;
        var (apiKey, envVar, ok) = ResolveApiKeyArgument(context, tokens[0], tokens.Length > 5 ? tokens[5] : null);
        if (!ok) return null;
        return new VendorProfileInput {
            Vendor = tokens[0],
            Protocol = tokens[1],
            Endpoint = tokens[2],
            Model = tokens[3],
            Effort = effort,
            ApiKey = SecretString.From(apiKey),
            ApiKeyEnvVar = envVar,
        };
    }

    /// <summary>API Key 参数解析：env:变量名 引用环境变量；- 或省略走密码框（有输入通道时）。</summary>
    private static (string ApiKey, string EnvVar, bool Ok) ResolveApiKeyArgument(ChatCommandContext context, string vendor, string? token) {
        if (token is not null && token.StartsWith("env:", StringComparison.OrdinalIgnoreCase)) {
            return (string.Empty, token[4..].Trim(), true);
        }
        if (token is not null && token != "-") return (token, string.Empty, true);
        if (context.ReadPassword is null) {
            if (token is null) return (string.Empty, string.Empty, true);
            TerminalHelper.WriteLine($"{TerminalColors.Error}当前环境没有密钥输入通道：请把 API Key 直接写在参数末尾，或写 env:变量名 引用环境变量{AnsiStyleEnumConstants.Reset}");
            return (string.Empty, string.Empty, false);
        }
        var secret = context.ReadPassword($"请输入 {vendor} 的 API Key（粘贴后回车；Esc 取消）：");
        if (secret is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已取消{AnsiStyleEnumConstants.Reset}");
            return (string.Empty, string.Empty, false);
        }
        return (secret.Trim(), string.Empty, true);
    }

    private static VendorProfileInput? PromptAddInput(ChatCommandContext context) {
        if (context.Prompt is null || context.ReadPassword is null) {
            PrintAddUsage();
            return null;
        }
        var vendor = context.Prompt("供应商名称（小写字母开头，可含数字/下划线/连字符，如 my-deepseek）")?.Trim();
        if (string.IsNullOrEmpty(vendor)) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已取消新增自定义供应商{AnsiStyleEnumConstants.Reset}");
            return null;
        }
        var protocol = context.Prompt("协议（openai-compatible / anthropic / azure / responses，简写 openai/claude 亦可）[openai-compatible]")?.Trim();
        var endpoint = context.Prompt("接入点 URL（如 https://api.example.com/v1）")?.Trim();
        var model = context.Prompt("模型名称（如 deepseek-chat）")?.Trim();
        var effort = context.Prompt("思考深度（low / medium / high / max / auto，留空为 auto）")?.Trim();
        if (protocol is null || endpoint is null || model is null || effort is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已取消新增自定义供应商{AnsiStyleEnumConstants.Reset}");
            return null;
        }
        if (endpoint.Length == 0 || model.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}接入点与模型名称必填，已取消{AnsiStyleEnumConstants.Reset}");
            return null;
        }
        var (apiKey, envVar, ok) = ResolveApiKeyArgument(context, vendor, null);
        if (!ok) return null;
        return new VendorProfileInput {
            Vendor = vendor,
            Protocol = protocol.Length == 0 ? "openai-compatible" : protocol,
            Endpoint = endpoint,
            Model = model,
            Effort = effort,
            ApiKey = SecretString.From(apiKey),
            ApiKeyEnvVar = envVar,
        };
    }

    private static async Task SaveAndActivateAsync(ChatCommandContext context, VendorProfileInput input) {
        var fs = context.GetCommandServices().FileSystem;
        VendorProfile profile;
        try {
            profile = await VendorProfileStore.SaveCustomAsync(fs, input, cancellationToken: context.CancellationToken).ConfigureAwait(false);
        } catch (VendorValidationException ex) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{ex.Message}{AnsiStyleEnumConstants.Reset}");
            return;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            ChatCommandBase.HandleError("保存自定义供应商", ex);
            return;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Success}已保存自定义供应商：{profile.Vendor}（{profile.DisplayName}）{AnsiStyleEnumConstants.Reset}");
        foreach (var line in profile.DescribeEndpointOverride().Split('\n')) TerminalHelper.WriteLine($"  {line}");
        await ReloadRegistryAsync(context).ConfigureAwait(false);
        await ActivateSavedProfileAsync(context, profile).ConfigureAwait(false);
        TerminalHelper.WriteLine($"  下一步：运行 /vendor test {profile.Vendor} 验证连通性；以后用 /vendor set {profile.Vendor} 切换。");
    }

    private static async Task ReloadRegistryAsync(ChatCommandContext context) {
        var registry = ChatCommandBase.GetOptionalService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry));
        if (registry is null) return;
        try {
            await Core.Configuration.Providers.ProviderDefinitionRegistry.ReloadIfSupportedAsync(registry).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[VENDOR] 重新加载供应商定义失败: {ex.Message}");
        }
    }

    private static async Task ActivateSavedProfileAsync(ChatCommandContext context, VendorProfile profile) {
        var config = context.GetCommandServices().WorkflowConfig;
        if (config is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}引擎未就绪：本次仅保存配置，重启后运行 /vendor set {profile.Vendor} 生效{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var currentVendor = config.Provider?.Vendor ?? VendorKind.OpenAi.ToValue();
        var currentDisplay = string.IsNullOrWhiteSpace(currentVendor) ? "未设置" : currentVendor;
        var switchService = ChatCommandBase.GetOptionalService<IProviderSwitchService>(context, typeof(IProviderSwitchService));
        if (switchService is not null) {
            var wasHub = string.Equals(config.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase);
            await SwitchWithServiceAsync(context, config, switchService, profile.Vendor, currentDisplay, wasHub, profile).ConfigureAwait(false);
            return;
        }
        await SwitchWithoutServiceAsync(context, config, profile.Vendor, currentDisplay, profile).ConfigureAwait(false);
    }

    private static async Task TestVendorConnectionAsync(ChatCommandContext context) {
        if (!EnsureCustomVendorEnabled("连接测试")) return;
        var tokens = ChatCommandBase.GetSplitArgs(context);
        if (tokens.Length > 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /vendor test [名称]{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var vendor = tokens.Length == 2
            ? tokens[1].Trim().ToLowerInvariant()
            : context.GetCommandServices().WorkflowConfig?.Provider?.Vendor ?? string.Empty;
        if (string.IsNullOrWhiteSpace(vendor)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未指定供应商且当前没有生效供应商；用法: /vendor test <名称>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var profile = await FindProfileAsync(context, vendor).ConfigureAwait(false);
        if (profile is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知供应商: {vendor}。输入 /vendor list 查看可用列表，或先运行 /vendor add 新增{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (!JccFeatureFlags.CustomVendorTestConnectionEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}连接测试已关闭（开关 JCC_CUSTOM_VENDOR_TEST=false）：配置已保存，不发起探测{AnsiStyleEnumConstants.Reset}");
            return;
        }
        TerminalHelper.WriteLine($"正在测试 {profile.Vendor}（{profile.Protocol}）→ {profile.Endpoint} ...");
        var fs = context.GetCommandServices().FileSystem;
        var tester = ChatCommandBase.GetOptionalService<VendorConnectionTester>(context, typeof(VendorConnectionTester)) ?? new VendorConnectionTester();
        VendorConnectionTestResult result;
        try {
            result = await tester.TestProfileAsync(profile, fs, cancellationToken: context.CancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            ChatCommandBase.HandleError("连接测试", ex);
            return;
        }
        PrintTestResult(profile.Vendor, result);
    }

    private static void PrintTestResult(string vendor, VendorConnectionTestResult result) {
        var color = result.Success ? TerminalColors.Success : TerminalColors.Error;
        TerminalHelper.WriteLine($"{color}{(result.Success ? "✓" : "✗")} {result.Message}{AnsiStyleEnumConstants.Reset}");
        if (!string.IsNullOrEmpty(result.TestUrl))
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  请求地址: {result.TestUrl}（{result.ElapsedMs} ms）{AnsiStyleEnumConstants.Reset}");
        if (result.Success) return;
        if (result.Status is "unauthorized" or "forbidden" or "missing_api_key")
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  可运行 /login {vendor} 重填 API Key，或 /vendor add {vendor} ... 更新配置{AnsiStyleEnumConstants.Reset}");
        if (result.Status is "not_found")
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  若供应商更换了接入点，编辑 {VendorProfileStore.GetVendorsFilePath()} 的对应 endpoint，或重新 /vendor add 更新{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task RemoveCustomVendorAsync(ChatCommandContext context) {
        if (!EnsureCustomVendorEnabled("删除自定义供应商")) return;
        var tokens = ChatCommandBase.GetSplitArgs(context);
        if (tokens.Length != 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /vendor remove <名称>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var name = tokens[1].Trim().ToLowerInvariant();
        var fs = context.GetCommandServices().FileSystem;
        bool removed;
        try {
            removed = await VendorProfileStore.RemoveCustomAsync(fs, name, cancellationToken: context.CancellationToken).ConfigureAwait(false);
        } catch (VendorValidationException ex) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{ex.Message}{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (!removed) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}未找到自定义供应商: {name}（内置预设不可删除；输入 /vendor list 查看）{AnsiStyleEnumConstants.Reset}");
            return;
        }
        await ReloadRegistryAsync(context).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Success}已删除自定义供应商: {name}（同时从 auth.yml 移除了对应 API Key）{AnsiStyleEnumConstants.Reset}");
        var current = context.GetCommandServices().WorkflowConfig?.Provider?.Vendor;
        if (string.Equals(current, name, StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}当前会话仍指向 {name}：请运行 /vendor set <其他供应商> 切换，或重启 jcc 重新选择{AnsiStyleEnumConstants.Reset}");
        }
    }

    /// <summary>把供应商档案的思考深度应用到运行态并持久化（与 /effort 同一键 <see cref="ConfigKeys.EffortLevel"/>）。</summary>
    internal static async Task ApplyEffortAsync(ChatCommandContext context, string effortText) {
        var parsed = EffortLevelHelper.ParseEffortLevel((effortText ?? string.Empty).Trim().ToLowerInvariant()) ?? EffortLevel.Auto;
        var services = context.GetCommandServices();
        if (services.ExecutionSettingsProvider is not null) services.ExecutionSettingsProvider.EffortLevel = parsed;
        if (services.StatusBarData is not null) services.StatusBarData.EffortLevel = parsed;
        var configService = ChatCommandBase.GetOptionalService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) return;
        if (parsed == EffortLevel.Auto) {
            await configService.RemoveAsync(ConfigKeys.EffortLevel, context.CancellationToken).ConfigureAwait(false);
            return;
        }
        await configService.SetAsync(ConfigKeys.EffortLevel, parsed.ToValue(), context.CancellationToken).ConfigureAwait(false);
    }
}
