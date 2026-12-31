
namespace JoinCode.ChatCommands;

/// <summary>
/// /oauth-refresh 命令 — 刷新 OAuth Token
/// 使用已存储的 Refresh Token 获取新的 Access Token,延长登录会话有效期
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.OauthRefresh, Description = "刷新 OAuth Token", Usage = "/oauth-refresh [provider]", Category = ChatCommandCategory.Auth, ArgumentHint = "[provider]", IsHidden = true)]
[ChatCommandArg("provider", Type = "string", Description = "要刷新 Token 的供应商名称")]
public sealed class OauthRefreshCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /oauth-refresh 命令 — 刷新指定供应商的 OAuth Token
    /// 未指定供应商时刷新第一个已存储 Token 的供应商
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArgs = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("刷新已存储的 OAuth Token；省略 provider 时刷新第一个已存储 Token 的供应商");
            return ChatCommandResult.Continue();
        }
        if (rawArgs.StartsWith('-')) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {rawArgs}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var services = context.GetCommandServices();
        if (services.TokenStorage is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}OAuth Token 存储不可用{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var oauthClient = ChatCommandBase.GetService<IOAuthClient>(context, typeof(IOAuthClient));
        if (oauthClient is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}OAuth 客户端不可用{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var optionsFactory = ChatCommandBase.GetService<IOptions<OAuthOptions>>(context, typeof(IOptions<OAuthOptions>));
        if (optionsFactory?.Value is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}OAuth 配置不可用{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var provider = await ResolveProviderAsync(services.TokenStorage, context).ConfigureAwait(false);
        if (provider is null) {
            return ChatCommandResult.Continue();
        }

        await RefreshProviderTokenAsync(context, services.TokenStorage, oauthClient, optionsFactory.Value, provider).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static async Task<string?> ResolveProviderAsync(ITokenStorage tokenStorage, ChatCommandContext context) {
        var rawArgs = ChatCommandBase.GetNormalizedArgs(context);
        if (!string.IsNullOrEmpty(rawArgs)) {
            var parts = rawArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', parts[1..])}。用法: /oauth-refresh [provider]{AnsiStyleEnumConstants.Reset}");
                return null;
            }
            // Token 按供应商名存盘；登录侧统一小写，这里不归一会让 /oauth-refresh OpenAI 找不到 Token
            return parts[0].ToLowerInvariant();
        }

        var providers = await tokenStorage.GetStoredProvidersAsync(context.CancellationToken).ConfigureAwait(false);
        if (providers.Count == 0) {
            TerminalHelper.WriteLine("无已存储的 OAuth Token，请先使用 /login --oauth 登录");
            return null;
        }

        var provider = providers[0];
        if (providers.Count > 1) {
            TerminalHelper.WriteLine($"发现 {providers.Count} 个供应商，默认刷新: {provider}");
            TerminalHelper.WriteLine($"使用 /oauth-refresh <provider> 指定供应商");
        }
        return provider;
    }

    private static async Task RefreshProviderTokenAsync(
        ChatCommandContext context,
        ITokenStorage tokenStorage,
        IOAuthClient oauthClient,
        OAuthOptions options,
        string provider) {
        // TASK073 Phase 3 — Token 刷新开始：触发 auth_status 事件（对齐基准侧 AwsAuthStatusManager.startAuthentication）
        var eventConsumer = context.GetCommandServices().EventConsumer;

        try {
            var existingToken = await tokenStorage.LoadTokenAsync(provider, context.CancellationToken).ConfigureAwait(false);
            if (existingToken is null) {
                TerminalHelper.WriteLine($"供应商 '{provider}' 无已存储的 Token");
                return;
            }

            var refreshToken = existingToken.RefreshToken;
            if (refreshToken is null || refreshToken.Value.IsEmpty) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}供应商 '{provider}' 无 Refresh Token，无法刷新{AnsiStyleEnumConstants.Reset}");
                TerminalHelper.WriteLine("请使用 /login --oauth 重新登录");
                return;
            }

            TerminalHelper.WriteLine($"正在刷新供应商 '{provider}' 的 Token...");
            eventConsumer?.OnAuthStatus(isAuthenticating: true);

            var config = options.ToOAuthConfig(provider);
            var newToken = await oauthClient.RefreshTokenAsync(config, refreshToken.Value.Reveal(), context.CancellationToken).ConfigureAwait(false);

            await tokenStorage.SaveTokenAsync(provider, newToken, context.CancellationToken).ConfigureAwait(false);

            TerminalHelper.WriteLine($"{TerminalColors.Success}Token 刷新成功{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"  供应商: {provider}");
            TerminalHelper.WriteLine($"  过期时间: {newToken.ExpiresAt:yyyy-MM-dd HH:mm:ss UTC}");
            // TASK073 Phase 3 — Token 刷新成功：触发 auth_status 事件（对齐基准侧 AwsAuthStatusManager.endAuthentication(success: true)）
            eventConsumer?.OnAuthStatus(isAuthenticating: false);
        } catch (Exception ex) {
            ChatCommandBase.HandleError("Token刷新", ex);
            TerminalHelper.WriteLine("请使用 /login --oauth 重新登录");
            // TASK073 Phase 3 — Token 刷新失败：触发 auth_status 事件（对齐基准侧 AwsAuthStatusManager.endAuthentication(success: false)）
            eventConsumer?.OnAuthStatus(isAuthenticating: false, error: ChatCommandBase.FormatUserError(ex));
        }
    }
}