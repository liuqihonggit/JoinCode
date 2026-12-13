namespace Core.Skills;

/// <summary>
/// 代码沙箱执行中间件 — Execute 操作的沙箱执行
/// </summary>
public sealed partial class CodeSandboxMiddleware : ServiceEntity, ICodeMiddleware {
    private readonly ICodeSandboxService _sandboxService;
    private readonly WorkflowConfig _config;

    /// <inheritdoc />

    /// <inheritdoc />

    /// <summary>
    /// 创建 CodeSandboxMiddleware
    /// </summary>
    public CodeSandboxMiddleware(ICodeSandboxService sandboxService, IOptions<WorkflowConfig> configOptions) {
        _sandboxService = sandboxService;
        _config = configOptions.Value;
    }

    /// <inheritdoc />
    public async Task InvokeAsync(CodeContext context, MiddlewareDelegate<CodeContext> next, CancellationToken ct) {
        // 仅 Execute 操作使用沙箱
        if (context.Operation != CodeOperation.Execute) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        var timeoutMs = _config.CodeExecution.ExecutionTimeoutSeconds * 1000;
        try {
            var result = await _sandboxService.ExecuteAsync(context.Input, timeoutMs, ct).ConfigureAwait(false);
            context.Result = L.T(StringKey.CodeServiceExecutionResult, result);
        } catch (InvalidOperationException ex) {
            // 编译失败是用户代码问题，不是管道故障：若让异常冒泡，管道会打一行 fail + 内部堆栈，
            // CodeService 还会用「代码不能为空」兜底，误导用户。转成结果由命令层统一裁剪展示。
            context.Result = $"{L.T(StringKey.CodeServiceExecuteFailed)}: {ex.Message}";
            return;
        }

        await next(context, ct).ConfigureAwait(false);
    }
}