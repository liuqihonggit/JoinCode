
namespace JoinCode.ChatCommands;

/// <summary>
/// /generate 命令 - 生成代码
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Generate, Description = "生成代码", Usage = "/generate <描述>", Category = ChatCommandCategory.Agent)]
[ChatCommandArg("description", Type = "string", Description = "要生成的代码描述", Required = true)]
public sealed partial class GenerateCommand : ChatCommandBase {
    private readonly ILogger<GenerateCommand>? _logger;

    /// <summary>
    /// 构造 GenerateCommand 实例
    /// </summary>
    /// <param name="logger">可选的日志记录器</param>
    public GenerateCommand(ILogger<GenerateCommand>? logger = null) {
        _logger = logger;
    }

    /// <summary>
    /// 执行 /generate 命令，根据描述生成代码
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        Diag.WriteLine($"[GenerateCommand] ExecuteAsync entry, Arguments='{context.Arguments}'");
        var description = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(description)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /generate 创建一个 Hello World 程序");
            return ChatCommandResult.Continue();
        }
        if (string.IsNullOrWhiteSpace(description)) {
            _logger?.LogWarning("请提供代码描述，例如: /generate 创建一个Hello World程序");
            TerminalHelper.WriteLine("请提供代码描述，例如: /generate 创建一个Hello World程序");
            Diag.WriteLine("[GenerateCommand] returning Continue (no args)");
            return ChatCommandResult.Continue();
        }

        _logger?.LogInformation("正在生成代码...");
        TerminalHelper.WriteLine("正在生成代码...");

        try {
            var result = await context.GetCommandServices().CodeService.GenerateCodeAsync(description, context.CancellationToken).ConfigureAwait(false);

            // 与 /analyze 同一类空响应：不要只让用户看到「生成代码失败」而无从排查。
            if (string.IsNullOrWhiteSpace(result)
                || result.StartsWith(L.T(StringKey.CodeServiceGenerateCodeFailed), StringComparison.Ordinal)) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成代码（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
            } else {
                _logger?.LogInformation("生成的代码:\n==============\n{Result}", result);
                TerminalHelper.WriteLine($"生成的代码:\n==============\n{result}");
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("代码生成已取消");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("生成代码", ex);
        }

        return ChatCommandResult.Continue();
    }
}