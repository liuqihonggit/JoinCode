
namespace JoinCode.ChatCommands;

/// <summary>
/// /login 命令 — 对齐 TS login.tsx
/// TS 使用 ConsoleOAuthFlow React 组件，C# 使用命令行交互
/// 对齐内容：API Key登录+OAuth登录+登录后刷新(成本重置+速率限制重置)
/// 架构差异：TS 有 trustedDevice/growthbook/policyLimits 等 Anthropic 专有刷新，C# 为多 Provider 架构
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Login, Description = "登录到 AI 服务", Usage = "/login [provider] [--oauth] | /login status", Category = ChatCommandCategory.Auth, ArgumentHint = "[provider|status] [--oauth]", Examples = ["/login status", "/login openai", "/login openai --oauth"])]
[ChatCommandArg("provider", Type = "string", Description = "AI 服务供应商名称；status 查看当前凭据状态（省略时进入交互式选择）")]
[ChatCommandArg("oauth", Type = "boolean", Description = "使用 OAuth 登录而非 API Key", Default = "false")]
public sealed class LoginCommand : ChatCommandBase {
    private static readonly string AuthPath = AppDataConstants.Paths.AuthFilePath;

    /// <summary>
    /// 执行 /login 命令 — 登录到指定 AI 服务供应商
    /// 支持 API Key 登录和 OAuth 登录两种方式,登录成功后刷新成本与速率限制状态
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length == 1 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /login status  |  /login openai  |  /login openai --oauth");
            return ChatCommandResult.Continue();
        }
        if (args.Length > 0 && args[0].Equals("status", StringComparison.OrdinalIgnoreCase)) {
            PrintLoginStatus(context, args);
            return ChatCommandResult.Continue();
        }
        if (!TryResolveLoginTarget(context, args, Usage, out var useOAuth, out var providerName)) {
            return ChatCommandResult.Continue();
        }

        var definition = ResolveProviderDefinition(context, providerName);
        if (definition is null) {
            PrintProviderListHelp(context, prefix: $"不支持的提供商: {providerName}",
                hint: "在交互式终端不带参数运行 /login 可按列表选择，例如直接输入供应商名称或序号。",
                errorColor: TerminalColors.Error);
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"=== 登录到 {definition.DisplayName} ===\n");
        var guide = JccFeatureFlags.LoginGuideEnabled ? VendorGuideCatalog.TryGet(providerName) : null;
        if (guide is not null) {
            PrintLoginGuide(definition, guide);
        }
        var eventConsumer = context.GetCommandServices().EventConsumer;
        eventConsumer?.OnAuthStatus(isAuthenticating: true);
        var loginSuccess = useOAuth && definition.SupportsOAuth
            ? await LoginWithOAuthAsync(context, definition).ConfigureAwait(false)
            : await LoginWithApiKeyAsync(context, definition, guide).ConfigureAwait(false);

        if (loginSuccess) {
            eventConsumer?.OnAuthStatus(isAuthenticating: false);
            await PostLoginRefreshAsync(context).ConfigureAwait(false);
            WarnWhenEnvironmentVariableOverridesLogin(definition);
        } else {
            eventConsumer?.OnAuthStatus(isAuthenticating: false, error: "登录失败");
        }
        return ChatCommandResult.Continue();
    }

    private static bool TryResolveLoginTarget(ChatCommandContext context, string[] args, string usage, out bool useOAuth, out string providerName) {
        // 先分离旗标再定供应商：provider 可省略，/login --oauth 应在交互终端走选择器，
        // 而不是把 "--oauth" 当成供应商名报「不支持的提供商」。
        useOAuth = false;
        var positional = new List<string>();
        foreach (var arg in args) {
            if (arg.Equals("--oauth", StringComparison.OrdinalIgnoreCase) || arg.Equals("-o", StringComparison.OrdinalIgnoreCase)) {
                useOAuth = true;
            } else {
                positional.Add(arg);
            }
        }

        // 登录会写入/覆盖凭据：拼错的旗标（如 --oauth2）不能被静默忽略后走 API Key 登录。
        var unknownFlags = positional.Where(a => a.StartsWith('-')).ToArray();
        if (unknownFlags.Length > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', unknownFlags)}。用法: {usage}{AnsiStyleEnumConstants.Reset}");
            providerName = string.Empty;
            return false;
        }

        if (positional.Count > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', positional[1..])}。用法: {usage}{AnsiStyleEnumConstants.Reset}");
            providerName = string.Empty;
            return false;
        }

        var providerArg = positional.Count == 1 ? positional[0].ToLowerInvariant() : null;
        if (providerArg is null && (context.Prompt is null || context.ReadPassword is null)) {
            PrintProviderListHelp(context, prefix: "当前环境没有交互式输入通道，请显式指定供应商",
                hint: "用法: /login <provider>；查看登录状态: /login status；在交互式终端直接运行 /login 可按列表选择。",
                errorColor: TerminalColors.Warning);
            providerName = string.Empty;
            return false;
        }

        providerName = providerArg ?? PickProviderName(context);
        return true;
    }

    private static void PrintLoginStatus(ChatCommandContext context, string[] args) {
        if (args.Length > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /login status");
            return;
        }
        var providerConfig = context.GetCommandServices().WorkflowConfig?.Provider;
        if (providerConfig is null || string.IsNullOrWhiteSpace(providerConfig.Vendor)) {
            TerminalHelper.WriteLine("当前没有已加载的供应商配置；使用 /login <provider> 登录");
            return;
        }
        var credential = CredentialStatus.Resolve(providerConfig, providerConfig.Definition);
        TerminalHelper.WriteLine("登录状态:");
        TerminalHelper.WriteLine($"  供应商: {providerConfig.Vendor}");
        TerminalHelper.WriteLine($"  凭据: {credential.Display}");
        if (!string.IsNullOrWhiteSpace(providerConfig.ModelId)) TerminalHelper.WriteLine($"  模型: {providerConfig.ModelId}");
    }

    private static void PrintProviderListHelp(ChatCommandContext context, string prefix, string hint, string errorColor) {
        var registry = ChatCommandBase.GetService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry));
        var providers = registry?.GetRegisteredProviders() ?? [];
        if (providers.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未配置任何 AI 服务供应商{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"请在 {AppDataConstants.Paths.SettingsFilePath} 的 vendor 节点添加配置后重试");
            return;
        }
        TerminalHelper.WriteLine($"{errorColor}{prefix}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"支持的提供商: {string.Join(", ", providers)}");
        if (JccFeatureFlags.LoginGuideEnabled) {
            foreach (var provider in providers) {
                var line = FormatProviderChoice(provider);
                if (!string.IsNullOrEmpty(line)) TerminalHelper.WriteLine($"  {line}");
            }
        }
        TerminalHelper.WriteLine(hint);
    }

    /// <summary>带引导信息的供应商一行：显示名、内置接入点、注册/创建 Key 网址（单一真相来自 VendorGuideCatalog）。</summary>
    private static string FormatProviderChoice(string provider) {
        var guide = VendorGuideCatalog.TryGet(provider);
        var name = guide?.DisplayName ?? provider;
        var endpoint = guide?.DefaultEndpoint is { } url
            ? $"默认接入点 {url}"
            : "无内置接入点（需自备）";
        var signup = guide?.SignupUrl is { } signupUrl
            ? $" · 注册/创建 Key: {signupUrl}"
            : string.Empty;
        return $"{provider} · {name} · {endpoint}{signup}";
    }

    /// <summary>
    /// 登录后刷新 — 对齐 TS login.tsx 中的 post-login refresh
    /// TS: resetCostState + refreshRemoteManagedSettings + refreshPolicyLimits + resetUserCache + etc.
    /// C#: 成本重置 + 速率限制清除 + 服务刷新
    /// </summary>
    private static Task PostLoginRefreshAsync(ChatCommandContext context, ILogger? logger = null) {
        // 重置成本追踪 — 对齐 TS resetCostState
        var costTracker = context.GetCommandServices().CostTracker;
        if (costTracker is not null) {
            try {
                costTracker.Reset();
            } catch (Exception ex) {
                // 成本重置失败不影响登录
                logger?.LogWarning(ex, "成本重置失败");
            }
        }

        // 清除速率限制缓存 — 对齐 TS refreshPolicyLimits
        var rateLimitTracker = context.GetCommandServices().RateLimitTracker;
        rateLimitTracker?.Clear();

        TerminalHelper.WriteLine($"{TerminalColors.Muted}  已重置成本和速率限制数据{AnsiStyleEnumConstants.Reset}");

        // Hub 形态（ADR 0155）：凭据落在本机登录存储，Hub 每次请求都按名读同一份凭据，
        // 所以登录即生效，不需要重启 jcchub —— 这句提示是给「以为要重启守护进程」的用户看的。
        // TASK211 — 不点名具体文件：Hub 的凭据也可能来自供应商环境变量，点名文件会把用户引到错的地方。
        if (IsHubProvider(context.GetCommandServices().WorkflowConfig?.Provider))
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  Hub 与 jcc 共用同一份登录凭据，凭据即时生效{AnsiStyleEnumConstants.Reset}");

        return Task.CompletedTask;
    }

    /// <summary>环境变量优先级高于登录写入 — 不提醒的话，用户 /login 成功但请求仍用旧 Key，表现为「登录没生效」。</summary>
    private static void WarnWhenEnvironmentVariableOverridesLogin(IProviderDefinition definition) {
        if (string.IsNullOrWhiteSpace(definition.ResolveApiKeyFromEnv())) return;
        TerminalHelper.WriteLine(
            $"{TerminalColors.Warning}注意：环境变量 {definition.ApiKeyEnvironmentVariable} 优先于登录凭据；若它已失效，请更新该环境变量后重启 jcchub（jcc 只在 Hub 未运行时自动拉起新 Hub）{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 裸 <c>/login</c> 先列供应商让用户选序号 — 新手不知道供应商名时无从下手（对齐 opencode /connect）。
    /// 输入走 <see cref="ChatCommandContext.Prompt"/>（TUI 安全通道）；无 Prompt 回调（脚本/测试）时回落默认 openai。
    /// 列表标注是否内置端点：azure/agnes/sensenova 需要用户自备 Endpoint，选错会多一步交互。
    /// </summary>
    private static string PickProviderName(ChatCommandContext context) {
        // 默认供应商取当前生效的供应商：硬编码 openai 时 deepseek 用户会把 key 贴进 openai 项，
        // 登录成功但请求仍无凭据（真机：标题显示 deepseek、/login 却提示输入 openai API Key）。
        // Hub 是会话路由而不是可登录的供应商：直接把 hub 当默认值会让裸 /login 报「不支持的提供商: hub」。
        var registry = ChatCommandBase.GetService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry));
        var configured = context.GetCommandServices().WorkflowConfig?.Provider?.Vendor;
        var defaultProvider = !string.IsNullOrWhiteSpace(configured)
            && registry?.TryGet(configured.Trim().ToLowerInvariant()) is not null
            ? configured.Trim().ToLowerInvariant()
            : VendorKind.OpenAi.ToValue();
        if (registry is null || context.Prompt is null) return defaultProvider;

        var providers = registry.GetRegisteredProviders();
        if (providers.Length == 0) return defaultProvider;

        // 列表直接并入 Prompt 消息：TUI 命令输出在命令返回前不会上屏，
        // 先 WriteLine 再 Prompt 会让用户只看到“请输入序号 1-7”却在选择时看不到选项（真机走查）。
        // 同时兼容 CLI 的 WriteRaw(msg)（内嵌换行正常显示）与 TUI 多行 CommandDialogItem。
        var promptLines = new List<string> { "请选择要登录的供应商（按序号或名称；直接回车默认当前供应商）:" };
        for (var i = 0; i < providers.Length; i++) {
            var provider = providers[i];
            if (JccFeatureFlags.LoginGuideEnabled) {
                promptLines.Add($"  {i + 1}. {FormatProviderChoice(provider)}");
            } else {
                var definition = registry.TryGet(provider);
                var hint = definition?.RequiresInteractiveEndpoint == true
                    ? "（需自备 Endpoint）"
                    : definition?.DefaultEndpoint is not null ? "（内置端点）" : string.Empty;
                promptLines.Add($"  {i + 1}. {provider}{hint}");
            }
        }

        promptLines.Add($"请输入供应商序号或名称（1-{providers.Length}，如 {providers[0]}；直接回车默认 {defaultProvider}）:");
        var input = context.Prompt(string.Join('\n', promptLines))?.Trim();
        if (int.TryParse(input, out var index) && index >= 1 && index <= providers.Length)
            return providers[index - 1].ToLowerInvariant();
        if (!string.IsNullOrEmpty(input)) {
            foreach (var provider in providers) {
                if (string.Equals(provider, input, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(registry.TryGet(provider)?.DisplayName, input, StringComparison.OrdinalIgnoreCase)) {
                    return provider.ToLowerInvariant();
                }
            }
        }

        return defaultProvider;
    }

    private static IProviderDefinition? ResolveProviderDefinition(ChatCommandContext context, string providerName) {
        var registry = ChatCommandBase.GetService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry));
        return registry?.TryGet(providerName);
    }

    private async Task<bool> LoginWithApiKeyAsync(ChatCommandContext context, IProviderDefinition definition, VendorGuide? guide) {
        var fs = context.GetCommandServices().FileSystem;
        var hasInputChannel = context.ReadPassword is not null;
        var prompt = guide is not null ? BuildLoginPrompt(definition, guide) : $"请输入 {definition.DisplayName} API Key:";
        var signupUrl = JccFeatureFlags.LoginGuideOpenBrowserEnabled ? guide?.SignupUrl : null;
        var apiKey = ReadApiKey(context, prompt, signupUrl);

        // 无输入通道（脚本/管道）：给凭据文件位置与格式，避免停在「不能为空」无从下手。
        // 判定只看回调是否存在 —— TUI 恒置 ForceNonInteractive=true（命令侧禁止自读 stdin），
        // 用 IsNonInteractive 判断会在交互式 TUI 里谎报「非交互模式」（真机：ESC 取消后照此打印）。
        if (!hasInputChannel) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}API Key 不能为空{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}当前宿主没有密钥输入通道：可直接编辑 {AppDataConstants.Paths.AuthFilePath}（格式: {definition.ProviderName}: <api-key>），或在交互式终端运行 jcc 后执行 /login{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        // 取消（ESC）与「空提交」是两件事：前者是用户决定，不能报成输入错误
        if (apiKey is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已取消登录{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        if (string.IsNullOrWhiteSpace(apiKey)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}API Key 不能为空{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        // 多态：通过 IProviderDefinition.RequiresInteractiveEndpoint + SerializeAuthCredentials 消除 `if (definition.Kind == VendorKind.Azure)` 硬编码
        // Azure 覆写为收集 Endpoint + 返回 JSON 对象；其余 Provider 默认直接返回 apiKey
        string? endpoint = null;
        if (definition.RequiresInteractiveEndpoint) {
            endpoint = context.Prompt?.Invoke(definition.EndpointPromptText ?? "请输入 Endpoint:");
            if (string.IsNullOrWhiteSpace(endpoint)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}{definition.EndpointRequiredMessage ?? "Endpoint 不能为空"}{AnsiStyleEnumConstants.Reset}");
                return false;
            }
        }

        var credentials = definition.SerializeAuthCredentials(apiKey, endpoint);
        await SaveAuthAsync(definition.ProviderName, credentials, fs).ConfigureAwait(false);

        TerminalHelper.WriteLine($"{TerminalColors.Success}{definition.DisplayName} 登录成功！{AnsiStyleEnumConstants.Reset}");
        if (guide is not null) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  接入点：{guide.DefaultEndpoint ?? "未设置内置接入点（请在配置文件填写）"}；若供应商更换端点，改 {guide.SettingsFilePath} 的 {guide.EndpointConfigKey}（或 {guide.EndpointEnvVar}）{AnsiStyleEnumConstants.Reset}");
        }
        ApplyLoginToActiveSession(context, definition, apiKey);
        return true;
    }

    /// <summary>
    /// 读取 API Key；引导开启时允许输入 o 打开注册页再重问。
    /// <para>TUI 命令输出在命令返回前不上屏，注册网址与接入点说明必须一并放进密码框消息里，
    /// 用户在输入时才能看见（否则只看到「请输入 API Key」，又得去翻文档）。</para>
    /// </summary>
    private static string? ReadApiKey(ChatCommandContext context, string prompt, string? signupUrl) {
        var apiKey = context.ReadPassword?.Invoke(prompt);
        if (signupUrl is null || apiKey is null) return apiKey;

        var attempts = 0;
        while (apiKey.Trim().Equals("o", StringComparison.OrdinalIgnoreCase)) {
            if (attempts >= 3) {
                TerminalHelper.WriteLine($"请先在浏览器完成注册并创建 Key，然后重新运行 /login");
                return null;
            }
            attempts++;
            TryOpenSignupUrl(signupUrl);
            apiKey = context.ReadPassword?.Invoke(prompt);
            if (apiKey is null) return null;
        }
        return apiKey;
    }

    /// <summary>登录引导正文（写进命令输出，供 CLI/管道与会话回看）。</summary>
    private static void PrintLoginGuide(IProviderDefinition definition, VendorGuide guide) {
        TerminalHelper.WriteLine($"第 1 步：注册账号并创建 API Key → {guide.SignupUrl ?? "请使用供应商官方控制台"}");
        TerminalHelper.WriteLine(guide.DescribeEndpointOverride());
        if (JccFeatureFlags.LoginGuideOpenBrowserEnabled && guide.SignupUrl is not null) {
            TerminalHelper.WriteLine("第 2 步：在密码框输入 o 可在浏览器打开注册页，或直接粘贴 API Key（Esc 取消）");
        }
    }

    /// <summary>密码框消息 — 内嵌注册网址、默认接入点与手改文件，TUI 对话框可见。</summary>
    private static string BuildLoginPrompt(IProviderDefinition definition, VendorGuide guide) {
        var lines = new List<string> {
            $"登录 {guide.DisplayName}（{definition.ProviderName}）",
            guide.SignupUrl is not null
                ? $"  1) 注册/创建 API Key：{guide.SignupUrl}"
                : "  1) 请到供应商官方控制台注册并创建 API Key",
            $"  2) {guide.DescribeEndpointOverride().Replace("\n", "\n     ")}",
        };
        if (JccFeatureFlags.LoginGuideOpenBrowserEnabled && guide.SignupUrl is not null) {
            lines.Add("  输入 o 打开注册页，或直接粘贴 API Key（Esc 取消）：");
        } else {
            lines.Add("  请粘贴 API Key（Esc 取消）：");
        }
        return string.Join('\n', lines);
    }

    /// <summary>用系统默认浏览器打开已核实的供应商注册页；失败只回退为手动复制网址，不阻断登录。</summary>
    private static void TryOpenSignupUrl(string url) {
        try {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                FileName = url,
                UseShellExecute = true,
            });
            TerminalHelper.WriteLine($"已尝试在浏览器打开 {url}；注册并创建 Key 后回到这里粘贴。");
        } catch (Exception) {
            TerminalHelper.WriteLine($"无法自动打开浏览器，请手动复制网址访问：{url}");
        }
    }

    /// <summary>
    /// 登录结果写回运行态 — /login 只落盘 auth.yml 时，同一进程的 /status、banner、登录门仍读启动时加载的
    /// <see cref="ProviderConfig.ApiKey"/>（空），出现「登录成功」与「未登录 · 运行 /login」同屏，
    /// 且 /model 等需登录命令继续被拦（真机隔离 appdata 复现）。ProviderConfig.ApiKey 本就声明可运行时更新
    /// （GUI 模型页同款就地写），这里补齐直连模式的等价行为。
    /// <para>登录的供应商与当前会话供应商不一致时只提示不改路由：用户没要求切供应商，静默切换会让下一轮请求
    /// 换供应商却不换模型（更容易出 401）。</para>
    /// </summary>
    private static void ApplyLoginToActiveSession(ChatCommandContext context, IProviderDefinition definition, string apiKey) {
        var provider = context.GetCommandServices().WorkflowConfig?.Provider;
        if (provider is null) return;

        // Hub 是会话路由而不是可切换供应商：Hub 每次请求按名读取本机共享凭据，
        // 登录即生效（与 PostLoginRefreshAsync 的说明一致），不能再说“本次会话不会使用”。
        if (IsHubProvider(provider)) return;

        if (!string.Equals(provider.Vendor, definition.ProviderName, StringComparison.OrdinalIgnoreCase)) {
            var active = string.IsNullOrWhiteSpace(provider.Vendor) ? "（未设置）" : provider.Vendor;
            TerminalHelper.WriteLine(
                $"{TerminalColors.Warning}注意：当前会话供应商是 {active}，刚登录的是 {definition.DisplayName}；凭据已保存，但本次会话不会使用。运行 /vendor {definition.ProviderName} 切换供应商后生效{AnsiStyleEnumConstants.Reset}");
            return;
        }

        provider.ApiKey = apiKey;
    }

    /// <summary>当前 Provider 是否 Hub 会话路由（Vendor 或 Protocol 任一标为 hub）。</summary>
    private static bool IsHubProvider(ProviderConfig? provider) =>
        provider is not null
        && (string.Equals(provider.Vendor, "hub", StringComparison.OrdinalIgnoreCase)
            || string.Equals(provider.Protocol, "hub", StringComparison.OrdinalIgnoreCase));

    private async Task<bool> LoginWithOAuthAsync(ChatCommandContext context, IProviderDefinition definition) {
        var services = context.GetCommandServices();
        if (services.PkceGenerator is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}PKCE 生成器未初始化，无法使用 OAuth 登录{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        if (services.TokenStorage is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}Token 存储未初始化{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        try {
            var config = definition.GetOAuthConfig();
            if (config is null) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}{definition.DisplayName} 不支持 OAuth 登录{AnsiStyleEnumConstants.Reset}");
                return false;
            }

            var pkce = services.PkceGenerator.Generate();
            var state = Guid.NewGuid().ToString("N");

            var httpClientProvider = HttpClientProviderFactory.Create();
            await using var oauthClient = new OAuthClient(httpClientProvider, null);

            var authUrl = oauthClient.BuildAuthorizationUrl(config, state, pkce);

            TerminalHelper.WriteLine("请在浏览器中打开以下链接进行授权:");
            TerminalHelper.WriteLine(authUrl);
            TerminalHelper.WriteLine("\n授权完成后，请输入授权码:");

            var code = context.Prompt?.Invoke("")?.Trim();

            if (string.IsNullOrEmpty(code)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}授权码不能为空{AnsiStyleEnumConstants.Reset}");
                return false;
            }

            TerminalHelper.WriteLine("正在获取访问令牌...");
            var token = await oauthClient.ExchangeCodeAsync(config, code, pkce, context.CancellationToken).ConfigureAwait(false);

            await services.TokenStorage.SaveTokenAsync(definition.ProviderName, token, context.CancellationToken).ConfigureAwait(false);

            TerminalHelper.WriteLine($"{TerminalColors.Success}{definition.DisplayName} OAuth 登录成功！{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"令牌过期时间: {token.ExpiresAt:yyyy-MM-dd HH:mm:ss}");
            return true;
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("登录已取消。");
            return false;
        } catch (OAuthException ex) {
            ChatCommandBase.HandleError("OAuth登录", ex);
            return false;
        } catch (Exception ex) {
            ChatCommandBase.HandleError("登录", ex);
            return false;
        }
    }

    private async Task SaveAuthAsync(string provider, string credentials, IFileSystem fs) {
        var directory = Path.GetDirectoryName(AuthPath);
        if (!string.IsNullOrEmpty(directory) && !fs.DirectoryExists(directory)) {
            DirectoryHelper.EnsureDirectoryExists(fs, directory);
        }

        try {
            await fs.EditFileAsync<bool>(AuthPath, async (bytes, ct) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                Dictionary<string, string> authData;
                try {
                    authData = RelaxedJsonSerializer.Deserialize(ConfigTextFormat.ToJson(AuthPath, content), CliJsonContext.Default.DictionaryStringString) ?? new Dictionary<string, string>();
                } catch {
                    authData = new Dictionary<string, string>();
                }
                authData[provider] = credentials;
                var json = JsonSerializer.Serialize(authData, CliIndentedJsonContext.Default.DictionaryStringString);
                var newBytes = FileEncodingDetector.EncodeString(ConfigTextFormat.FromJson(AuthPath, json), encoding);
                return new EditFileTransformResult<bool>(newBytes, true);
            }, CancellationToken.None).ConfigureAwait(false);
        } catch (FileNotFoundException) {
            var authData = new Dictionary<string, string> { [provider] = credentials };
            var json = JsonSerializer.Serialize(authData, CliIndentedJsonContext.Default.DictionaryStringString);
            await fs.WriteAllTextAsync(AuthPath, ConfigTextFormat.FromJson(AuthPath, json)).ConfigureAwait(false);
        }
    }
}