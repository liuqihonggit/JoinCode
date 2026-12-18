
namespace JoinCode.ChatCommands;

/// <summary>
/// /analyze 命令 - 分析代码
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Analyze, Description = "分析代码", Usage = "/analyze <代码>", Category = ChatCommandCategory.Code, ExposeToMcp = true)]
[ChatCommandArg("code", Type = "string", Description = "要分析的代码内容", Required = true)]
public sealed partial class AnalyzeCommand : ChatCommandBase {
    private readonly ILogger<AnalyzeCommand>? _logger;
    /// <summary>
    /// 构造分析命令实例
    /// </summary>
    /// <param name="logger">可选的日志记录器</param>
    public AnalyzeCommand(ILogger<AnalyzeCommand>? logger = null) {
        _logger = logger;
    }

    /// <summary>
    /// 异步执行 /analyze 命令，分析给定代码
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        // slash_call 经 MCP 调用时把参数规范化为 JSON 放进 Arguments，这里必须解包回原始文本
        var code = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(code)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /analyze function test() { return 1; }");
            return ChatCommandResult.Continue();
        }
        if (string.IsNullOrWhiteSpace(code)) {
            TerminalHelper.WriteLine("请提供要分析的代码，例如: /analyze function test()");
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine("正在分析代码...");
        try {
            var result = await context.GetCommandServices().CodeService.AnalyzeCodeAsync(code, context.CancellationToken).ConfigureAwait(false);

            // 上游没有返回内容时 CodeService 会回落到通用失败文案；直接原样打印会让用户
            // 只看到「分析代码失败」却不知道下一步做什么。
            if (string.IsNullOrWhiteSpace(result)
                || result.StartsWith(L.T(StringKey.CodeServiceAnalyzeCodeFailed), StringComparison.Ordinal)) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成分析结果（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine($"分析结果:\n{result}");
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("代码分析已取消");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("分析代码", ex);
        }

        return ChatCommandResult.Continue();
    }
}