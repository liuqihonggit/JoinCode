namespace JoinCode.Entry;

/// <summary>
/// CLI 启动工作流 — 交互式 Onboarding/信任确认（ADR 0143 表现层留宿主；配置文件初始化已提取至引擎 EngineConfigInitializer）
/// </summary>
internal static class StartupWorkflow {
    internal static async Task RunOnboardingIfNeededAsync(IOnboardingService onboardingService, CommandLineOptions options, IFileSystem fs, bool hasApiKey, IProviderDefinitionRegistry registry, WorkflowConfig? config = null) {
        await onboardingService.InitializeAsync().ConfigureAwait(false);

        if (onboardingService.IsOnboardingComplete) {
            return;
        }

        if (options.TrustWorkspace) {
            await onboardingService.CompleteAsync().ConfigureAwait(false);
            return;
        }

        if (hasApiKey) {
            await onboardingService.CompleteAsync().ConfigureAwait(false);
            return;
        }

        await onboardingService.StartAsync().ConfigureAwait(false);

        while (!onboardingService.IsOnboardingComplete) {
            var state = onboardingService.CurrentState;

            if (state.CurrentStep == OnboardingStep.ApiKey) {
                var (completed, newConfig) = await HandleApiKeyStepAsync(onboardingService, fs, registry, options, config).ConfigureAwait(false);
                config = newConfig;
                if (completed) return;
                continue;
            }

            if (!await HandleInteractiveStepAsync(onboardingService, state, options).ConfigureAwait(false))
                break;
        }
    }

    private static async Task<(bool Completed, WorkflowConfig? Config)> HandleApiKeyStepAsync(
        IOnboardingService onboardingService, IFileSystem fs, IProviderDefinitionRegistry registry,
        CommandLineOptions options, WorkflowConfig? config) {
        var (success, errorMessage, newConfig) = await PromptAndSaveProviderConfigAsync(config, fs, registry, options).ConfigureAwait(false);
        if (!success) {
            if (!string.IsNullOrEmpty(errorMessage)) {
                Cli.TerminalHelper.WriteLine();
                Cli.TerminalHelper.WriteLine(errorMessage);
                Cli.TerminalHelper.WriteLine("按任意键继续...");
                WaitForKeyPress();
            }
            await onboardingService.CompleteAsync().ConfigureAwait(false);
            return (true, newConfig);
        }
        await onboardingService.NextStepAsync().ConfigureAwait(false);
        return (false, newConfig);
    }

    private static async Task<bool> HandleInteractiveStepAsync(IOnboardingService onboardingService, OnboardingState state, CommandLineOptions options) {
        // 简化版 Onboarding 显示 — 纯文本，无 TUI 渲染
        Cli.TerminalHelper.WriteLine($"[{state.CurrentStepIndex + 1}/{state.TotalSteps}] {state.CurrentStep}");
        Cli.TerminalHelper.WriteLine("按 Enter 继续，Esc 跳过");

        if (!CanPromptForTrust(options)) {
            await onboardingService.CompleteAsync().ConfigureAwait(false);
            return false;
        }

        var key = Cli.TerminalHelper.ReadKey(intercept: true);
        switch (key.Key) {
            case ConsoleKey.Enter:
            if (state.CurrentStep == OnboardingStep.Complete || state.CurrentStepIndex >= state.TotalSteps - 1) {
                await onboardingService.CompleteAsync().ConfigureAwait(false);
            } else {
                await onboardingService.NextStepAsync().ConfigureAwait(false);
            }
            break;
            case ConsoleKey.Escape:
            await onboardingService.SkipAsync().ConfigureAwait(false);
            break;
        }
        return true;
    }

    /// <summary>
    /// 统一的 Provider 配置提示和保存逻辑
    /// </summary>
    /// <param name="config">当前工作流配置。</param>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="registry">供应商定义注册表。</param>
    /// <param name="options">启动选项（判定是否允许交互读取 stdin）。</param>
    internal static async Task<(bool Success, string? ErrorMessage, WorkflowConfig? NewConfig)> PromptAndSaveProviderConfigAsync(WorkflowConfig? config, IFileSystem fs, IProviderDefinitionRegistry registry, CommandLineOptions options) {
        var hint = $"首次使用需要配置 API Key，输入后将保存到 ~/{AppDataConstants.AppDataFolder}/{AppDataConstants.AuthFileName}";
        var provider = ProviderPicker.Show(VendorKind.OpenAi.ToValue(), "未检测到 API Key。", hint, registry); // P1-⑤ 委托枚举
        if (string.IsNullOrEmpty(provider)) return (false, null, config);

        var definition = registry.TryGet(provider);
        var displayName = definition?.DisplayName ?? provider;
        var envVarHint = definition?.ApiKeyEnvironmentVariable is not null
            ? $"（也可通过环境变量 {definition.ApiKeyEnvironmentVariable} 设置）"
            : "";
        Cli.TerminalHelper.WriteLine();
        Cli.TerminalHelper.WriteLine($"请粘贴 {displayName} 的 API Key{envVarHint}（直接回车退出）: ");
        if (!CanPromptForTrust(options)) return (false, null, config);

        var apiKey = Cli.TerminalHelper.ReadLine();
        if (string.IsNullOrWhiteSpace(apiKey)) return (false, null, config);
        apiKey = apiKey.Trim();

        if (!TryPromptEndpoint(definition, out var endpoint, out var endpointError))
            return (false, endpointError, config);

        // 多态：通过 IProviderDefinition.SerializeAuthCredentials 序列化凭证
        var credentials = definition?.SerializeAuthCredentials(apiKey, endpoint) ?? apiKey;
        var newConfig = BuildUpdatedConfig(config, provider, credentials, endpoint, definition);
        await SaveProviderCredentialsAsync(provider, definition, credentials, endpoint, fs).ConfigureAwait(false);
        return (true, null, newConfig);
    }

    private static bool TryPromptEndpoint(IProviderDefinition? definition, out string? endpoint, out string? errorMessage) {
        endpoint = null;
        errorMessage = null;
        if (definition?.RequiresInteractiveEndpoint != true) return true;
        // 多态：通过 IProviderDefinition.RequiresInteractiveEndpoint 消除硬编码
        // Azure 覆写为 true + EndpointPromptText + EndpointRequiredMessage；其余 Provider 默认 false
        Cli.TerminalHelper.WriteLine();
        Cli.TerminalHelper.WriteLine(definition.EndpointPromptText ?? "请输入 Endpoint:");
        Cli.TerminalHelper.WriteLine(definition.EndpointRequiredMessage ?? "Endpoint 必填。");
        var input = Cli.TerminalHelper.ReadLine();
        if (string.IsNullOrWhiteSpace(input)) {
            errorMessage = definition.EndpointRequiredMessage ?? "Endpoint 必填，配置已取消。";
            return false;
        }
        if (!Uri.TryCreate(input, UriKind.Absolute, out _)) {
            errorMessage = $"Endpoint '{input}' 不是有效的 URI 格式，请输入有效的 URI 地址。";
            return false;
        }
        endpoint = input.Trim();
        return true;
    }

    private static WorkflowConfig? BuildUpdatedConfig(
        WorkflowConfig? config, string provider, string credentials, string? endpoint, IProviderDefinition? definition) {
        if (config is null) return null;
        var p = config.Provider;
        var newApiKey = credentials;
        if (definition is not null && definition.IsCompoundAuthFormat(credentials)) {
            newApiKey = definition.TryExtractApiKeyFromCompound(credentials, out var extractedKey) ? extractedKey : credentials;
        }
        var newEndpoint = endpoint ?? p.Endpoint;
        if (definition is not null && newEndpoint is null) newEndpoint = definition.DefaultEndpoint;
        return config with {
            Provider = p with {
                Vendor = provider,
                ApiKey = newApiKey,
                Endpoint = newEndpoint,
                Definition = definition ?? p.Definition,
                Protocol = definition is not null ? definition.Protocol.ToValue() : p.Protocol,
                ModelId = definition?.DefaultModelId ?? p.ModelId,
            },
        };
    }

    private static async Task SaveProviderCredentialsAsync(
        string provider, IProviderDefinition? definition, string credentials, string? endpoint, IFileSystem fs) {
        // 多态：通过 IProviderDefinition.IsCompoundAuthFormat + TryExtractApiKeyFromCompound 保存到文件
        if (definition is not null && definition.IsCompoundAuthFormat(credentials)) {
            await ConfigLoader.SaveApiKeyToJccAsync(
                provider,
                definition.TryExtractApiKeyFromCompound(credentials, out var extractedKey) ? extractedKey : credentials,
                fs).ConfigureAwait(false);
            if (endpoint is not null) {
                await ConfigLoader.SaveSettingToSettingsJsonAsync("endpoint", endpoint, fs).ConfigureAwait(false);
            }
        } else {
            await ConfigLoader.SaveApiKeyToJccAsync(provider, credentials, fs).ConfigureAwait(false);
        }
        await ConfigLoader.SaveSettingToSettingsJsonAsync("provider", provider, fs).ConfigureAwait(false);
    }

    internal static async Task<bool> CheckWorkspaceTrustAsync(CommandLineOptions options, IFileSystem fs) {
        var workspacePath = fs.GetCurrentDirectory();
        await using var trustManager = new TrustFolderManager(fs);

        if (trustManager.IsTrusted(workspacePath)) {
            return true;
        }

        if (options.TrustWorkspace) {
            trustManager.Trust(workspacePath);
            return true;
        }

        // 纯 CLI 模式的信任确认 — 循环直到用户输入有效值（y/N），防止无效输入后卡死
        Cli.TerminalHelper.WriteLine($"工作目录 {workspacePath} 尚未被信任。");

        if (!CanPromptForTrust(options)) {
            Cli.TerminalHelper.WriteLine("非交互模式（-p/--non-interactive/CI）不读取 stdin 确认信任；请用 --trust 或把目录加入信任列表后重试。");
            return false;
        }

        Cli.TerminalHelper.WriteRaw("是否信任此目录? (y/N): ");

        while (true) {
            var response = Cli.TerminalHelper.ReadLine();
            var lower = response?.ToLowerInvariant();

            if (lower == "y") {
                trustManager.Trust(workspacePath);
                return true;
            }

            if (lower == "n" || string.IsNullOrEmpty(response)) {
                return false;
            }

            Cli.TerminalHelper.WriteLine("无效输入，请输入 y 或 N。");
            Cli.TerminalHelper.WriteRaw("是否信任此目录? (y/N): ");
        }
    }

    /// <summary>
    /// 是否允许从 stdin 读取交互确认 — 一次性提示词（-p）、--non-interactive、stream-json 与测试环境都不允许，
    /// 否则会阻塞在 ReadLine 上（脚本/Agent 驱动场景表现为静默挂起）。
    /// </summary>
    /// <param name="options">启动选项。</param>
    /// <returns>允许交互确认时返回 <see langword="true"/>。</returns>
    internal static bool CanPromptForTrust(CommandLineOptions options) =>
        !options.IsNonInteractiveMode && !Core.Utils.TestEnvironmentDetector.IsNonInteractive;

    private static void WaitForKeyPress() {
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive)
            Cli.TerminalHelper.ReadKey(intercept: true);
    }
}