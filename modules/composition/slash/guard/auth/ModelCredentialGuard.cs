namespace JoinCode.ChatCommands;

/// <summary>
/// AI 命令的凭据门卫 — 没登录/没配 Key 时不要发起注定超时的模型请求。
/// <para>真相与 /status、/doctor 同源 <see cref="CredentialStatus"/>；Hub 托管凭据视为可用。</para>
/// </summary>
public static class ModelCredentialGuard {
    /// <summary>
    /// 判断当前会话是否具备可用模型凭据。
    /// <para>命令测试容器可能不注入 WorkflowConfig；此时不做门禁，避免把「测试环境缺配置」误判成「用户没登录」。</para>
    /// </summary>
    /// <param name="context">命令上下文。</param>
    /// <param name="status">凭据状态，供调用方生成具体提示。</param>
    /// <returns>可用返回 true；确认缺失返回 false。</returns>
    public static bool HasUsableCredential(ChatCommandContext context, out CredentialStatus status) {
        var services = context.GetCommandServices();
        var config = services.WorkflowConfig;
        if (config is null) {
            status = new CredentialStatus(CredentialSource.LocalKey, "未注入配置");
            return true;
        }

        var provider = config.Provider;
        var providerName = string.IsNullOrWhiteSpace(provider?.Protocol)
            ? VendorKind.OpenAi.ToValue()
            : provider.Protocol;
        var definition = context.Services.GetService<IProviderDefinitionRegistry>()?.TryGet(providerName);
        status = CredentialStatus.Resolve(provider, definition);
        return status.Available;
    }
}
