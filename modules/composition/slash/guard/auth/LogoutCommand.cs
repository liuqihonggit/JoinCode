namespace JoinCode.ChatCommands;

/// <summary>
/// /logout 命令 — 对齐 TS logout.tsx
/// TS 使用 performLogout + clearAuthRelatedCaches + gracefulShutdownSync
/// 对齐内容：API Key删除+Token清除+认证缓存清除+登出后退出
/// 架构差异：TS 有 trustedDevice/growthbook/policyLimits 等 Anthropic 专有缓存，C# 为多 Provider 架构
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Logout, Description = "登出 AI 服务", Usage = "/logout [provider]", Category = ChatCommandCategory.Auth)]
[ChatCommandArg("provider", Type = "string", Description = "要登出的供应商名称,省略则登出当前")]
public sealed class LogoutCommand : ChatCommandBase {
    private static readonly string AuthPath = AppDataConstants.Paths.AuthFilePath;

    /// <summary>
    /// 执行 /logout 命令 — 登出指定或全部 AI 服务
    /// 清除 API Key、OAuth Token 及认证相关缓存,登出全部服务后退出应用
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,登出全部返回 Exit,其余返回 Continue</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var services = context.GetCommandServices();
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("省略供应商或传 all 时登出全部；传供应商名只登出该供应商");
            return ChatCommandResult.Continue();
        }
        // /logout 只接受一个供应商名：多出来的 token（如 --force/--dry-run）若是拼错的旗标，
        // 静默忽略会真的删凭据，必须先拒绝
        if (args.Length > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        var provider = args.Length > 0 ? args[0].ToLowerInvariant() : "all";

        if (provider == "all") {
            // 对齐 TS: Dialog 确认框 — 登出前确认
            if (await ConfirmLogoutAllAsync(context).ConfigureAwait(false))
                return await PerformLogoutAllAsync(context).ConfigureAwait(false);

            // 拒绝后必须留回执 —— 否则终端只剩一个悬空的确认提问，用户不知道是否已登出
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已取消登出{AnsiStyleEnumConstants.Reset}");
        } else {
            // 清除指定 Provider 的 OAuth Token
            if (services.TokenStorage is not null && await services.TokenStorage.HasTokenAsync(provider, context.CancellationToken).ConfigureAwait(false)) {
                await services.TokenStorage.DeleteTokenAsync(provider, context.CancellationToken).ConfigureAwait(false);
                TerminalHelper.WriteLine($"{TerminalColors.Success}已登出 {provider} (OAuth){AnsiStyleEnumConstants.Reset}");

                await PostLogoutRefreshAsync(context, provider).ConfigureAwait(false);
                return ChatCommandResult.Continue();
            }

            // 清除指定 Provider 的 API Key（auth.yml；迁移窗口内旧 auth.json 也可能存在）
            var removed = false;
            if (services.FileSystem.FileExists(AuthPath) || services.FileSystem.FileExists(ConfigTextFormat.LegacyJsonPath(AuthPath))) {
                try {
                    removed = await services.FileSystem.EditFileAsync<bool>(AuthPath, (bytes, ct) => Task.FromResult(RemoveProviderFromAuthData(bytes, provider)), context.CancellationToken).ConfigureAwait(false);
                } catch (FileNotFoundException) {
                    removed = false;
                }
            }

            if (removed) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已登出 {provider}{AnsiStyleEnumConstants.Reset}");
                await PostLogoutRefreshAsync(context, provider).ConfigureAwait(false);
                return ChatCommandResult.Continue();
            }

            TerminalHelper.WriteLine($"未登录 {provider}");
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 确认登出全部 — context.Confirm 回调优先（GUI 弹窗/TUI 对话框注入），null 降级 CLI 终端 y/N
    /// <para>对齐 CommitCommand/ExitCommand 先例：回调可注入使确认分支可单测触达，
    /// 未注入时保持静态 Dialog.ConfirmAsync 行为（非交互环境恒拒绝）零回退</para>
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>用户确认返回 true，否则返回 false</returns>
    private static async Task<bool> ConfirmLogoutAllAsync(ChatCommandContext context) {
        const string message = "确定要登出所有服务吗？";
        if (context.Confirm is { } confirm)
            return confirm(message);
        return await Confirmation.ConfirmAsync(message, context.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 从 auth.json 原始字节中移除指定 Provider 的 API Key — 保留其余 Provider 与原文件编码
    /// </summary>
    /// <param name="bytes">auth.json 原始字节内容</param>
    /// <param name="provider">要移除的供应商名称</param>
    /// <returns>重写后的字节与是否成功移除；未包含该 provider 时 Success=false</returns>
    private static EditFileTransformResult<bool> RemoveProviderFromAuthData(byte[] bytes, string provider) {
        var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
        Dictionary<string, string> authData;
        try {
            authData = RelaxedJsonSerializer.Deserialize(ConfigTextFormat.ToJson(AuthPath, content), CliJsonContext.Default.DictionaryStringString) ?? new Dictionary<string, string>();
        } catch {
            authData = new Dictionary<string, string>();
        }
        if (!authData.Remove(provider)) return new EditFileTransformResult<bool>(null, false);
        var json = JsonSerializer.Serialize(authData, CliIndentedJsonContext.Default.DictionaryStringString);
        var newBytes = FileEncodingDetector.EncodeString(ConfigTextFormat.FromJson(AuthPath, json), encoding);
        return new EditFileTransformResult<bool>(newBytes, true);
    }

    /// <summary>
    /// 执行登出全部服务 — 删除 API Key、清除 OAuth Token、刷新缓存后返回 Exit
    /// </summary>
    private static async Task<ChatCommandResult> PerformLogoutAllAsync(ChatCommandContext context) {
        var services = context.GetCommandServices();

        // 删除 API Key 文件 — 对齐 TS removeApiKey（yml 主文件 + 迁移窗口旧 json）
        if (services.FileSystem.FileExists(AuthPath))
            services.FileSystem.DeleteFile(AuthPath);
        var legacyAuthPath = ConfigTextFormat.LegacyJsonPath(AuthPath);
        if (services.FileSystem.FileExists(legacyAuthPath))
            services.FileSystem.DeleteFile(legacyAuthPath);

        // 清除 OAuth Token 存储 — 对齐 TS secureStorage.delete
        if (services.TokenStorage is not null) {
            var providers = await services.TokenStorage.GetStoredProvidersAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var p in providers)
                await services.TokenStorage.DeleteTokenAsync(p, context.CancellationToken).ConfigureAwait(false);
        }

        // 清除认证相关缓存 — 对齐 TS clearAuthRelatedCaches
        await PostLogoutRefreshAsync(context).ConfigureAwait(false);

        TerminalHelper.WriteLine($"{TerminalColors.Success}已登出所有服务{AnsiStyleEnumConstants.Reset}");

        // 登出后退出 — 对齐 TS gracefulShutdownSync(0, 'logout')
        TerminalHelper.WriteLine($"{TerminalColors.Muted}登出后将退出应用...{AnsiStyleEnumConstants.Reset}");
        return ChatCommandResult.Exit();
    }

    /// <summary>
    /// 登出后刷新 — 对齐 TS logout.tsx 中的 clearAuthRelatedCaches
    /// TS: clearOAuthTokenCache + clearTrustedDeviceTokenCache + clearBetasCaches + clearToolSchemaCache
    ///     + resetUserCache + refreshGrowthBook + clearRemoteManagedSettings + clearPolicyLimitsCache
    /// C#: 成本重置 + 速率限制清除（多 Provider 架构下的等价操作）
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <param name="provider">要清运行态凭据的供应商；null 表示全部（登出全部）</param>
    /// <param name="logger">可选日志器</param>
    private static Task PostLogoutRefreshAsync(ChatCommandContext context, string? provider = null, ILogger? logger = null) {
        // 重置成本追踪 — 对齐 TS clearAuthRelatedCaches 中的成本相关缓存
        var costTracker = context.GetCommandServices().CostTracker;
        if (costTracker is not null) {
            try {
                costTracker.Reset();
            } catch (Exception ex) {
                // 成本重置失败不影响登出
                logger?.LogWarning(ex, "成本重置失败");
            }
        }

        // 清除速率限制缓存 — 对齐 TS clearPolicyLimitsCache
        var rateLimitTracker = context.GetCommandServices().RateLimitTracker;
        rateLimitTracker?.Clear();

        // 清运行态凭据 — auth.yml 删掉后 Provider.ApiKey 仍是旧值：同进程 /status 继续显示「已配置」，
        // 下一轮请求还夹带已登出的 Key。环境变量仍提供 Key 时以环境值为准（登出只清文件凭据）。
        var runtime = context.GetCommandServices().WorkflowConfig?.Provider;
        if (runtime is not null
            && (provider is null || string.Equals(runtime.Vendor, provider, StringComparison.OrdinalIgnoreCase))) {
            runtime.ApiKey = runtime.Definition?.ResolveApiKeyFromEnv() ?? string.Empty;
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}  已清除认证相关缓存{AnsiStyleEnumConstants.Reset}");

        return Task.CompletedTask;
    }
}