namespace JoinCode.Entry;

internal sealed partial class NonInteractiveApiKeyCheckStep : ServiceEntity, IMiddleware<StartupContext> {
    /// <summary>执行非交互模式 API Key 检查中间件 — 未配置 API Key 时输出错误并短路终止管道，已配置则传递给下一个中间件</summary>
    /// <param name="context">启动上下文，包含供应商配置</param>
    /// <param name="next">下一个中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(StartupContext context, MiddlewareDelegate<StartupContext> next, CancellationToken ct) {
        Diag.WriteLine("[STEP] ApiKeyCheck start");

        // ADR 0155: Hub 协议不需要 API Key — 由 jcchub.exe 服务端统一处理认证
        if (context.Config.Provider.ProtocolKind == ProtocolKind.Hub) {
            Diag.WriteLine("[STEP] ApiKeyCheck skipped: Hub protocol (server-side auth)");
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(context.Config.Provider.ApiKey)) {
            var definition = context.Config.Provider.Definition;
            if (definition is null) {
                var vendor = context.Config.Provider.Vendor;
                var error = string.IsNullOrWhiteSpace(vendor)
                    ? Cli.Output.CliErrorCatalog.ConfigInvalid(
                        "尚未选择模型供应商，无法发起对话",
                        "请先在 jcc 交互界面输入 /login 完成登录，或设置 JCC_VENDOR 环境变量（如 JCC_VENDOR=openai）")
                    : Cli.Output.CliErrorCatalog.ConfigInvalid(
                        $"未知的 Provider '{vendor}'，请通过 JCC_VENDOR 环境变量指定正确的 Provider",
                        "如需使用自定义端点，请指定已知 Provider（如 openai）并设置 JCC_ENDPOINT");
                App.ErrorConsole.StructuredError(error);
                context.ExitCode = (int)ExitCode.ConfigurationError;
            } else {
                // 统一走 CliErrorCatalog 渲染（/login + 真实 auth.yml 路径 + 该供应商的环境变量名），禁止就地拼提示文案
                var error = Cli.Output.CliErrorCatalog.AuthApiKeyMissing(
                    context.Config.Provider.Vendor, definition.ApiKeyEnvironmentVariable);
                App.ErrorConsole.ApiError($"{error.Message}，LLM 调用将失败（{error.Code}）");
                Cli.TerminalHelper.WriteError($"  💡 {error.Hint}");
                context.ExitCode = (int)ExitCode.ApiKeyMissing;
            }
            Diag.WriteLine("[STEP] ApiKeyCheck failed: missing API key, aborting pipeline");
            return;
        }
        Diag.WriteLine("[STEP] ApiKeyCheck done, calling next");
        await next(context, ct).ConfigureAwait(false);
    }
}