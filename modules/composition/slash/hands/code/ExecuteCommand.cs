
namespace JoinCode.ChatCommands;

/// <summary>
/// /execute 命令 - 执行代码
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Execute, Description = "在沙箱中编译并执行 C# 代码", Usage = "/execute <C# 代码>", Category = ChatCommandCategory.Code)]
[ChatCommandArg("code", Type = "string", Description = "要执行的 C# 代码")]
public sealed partial class ExecuteCommand : ChatCommandBase {
    private readonly ILogger<ExecuteCommand>? _logger;
    /// <summary>
    /// 构造执行命令实例
    /// </summary>
    /// <param name="logger">可选的日志记录器</param>
    public ExecuteCommand(ILogger<ExecuteCommand>? logger = null) {
        _logger = logger;
    }

    /// <summary>
    /// 异步执行 /execute 命令，执行给定代码
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        if (string.IsNullOrWhiteSpace(context.Arguments)) {
            // 沙箱执行的是 C# 源码，示例必须是可编译的 C# —— 旧示例 print('Hello World') 是 Python 语法，
            // 用户照抄会先看到一屏编译错误和堆栈。
            const string example = "/execute System.Console.WriteLine(\"Hello World\");";
            _logger?.LogWarning("请提供要执行的 C# 代码，例如: {Example}", example);
            TerminalHelper.WriteLine($"请提供要执行的 C# 代码，例如: {example}");
            return ChatCommandResult.Continue();
        }

        _logger?.LogInformation("正在执行代码...");
        TerminalHelper.WriteLine("正在执行代码...");

        try {
            var result = await context.GetCommandServices().CodeService.ExecuteCodeAsync(context.Arguments, context.CancellationToken).ConfigureAwait(false);

            _logger?.LogInformation("执行结果:\n==============\n{Result}", result);

            // 旧实现只写日志、不写终端：成功的代码执行完全静默，用户以为命令没生效。
            // CodeService 返回的正文已带「执行结果 / [输出]」结构，命令层不再重复加标题。
            if (string.IsNullOrWhiteSpace(result)) {
                TerminalHelper.WriteLine("执行完成（无输出）");
            } else {
                TerminalHelper.WriteLine(TrimDetail(result));
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("代码执行已取消");
        } catch (CodeExecutionException ex) {
            // 编译失败/运行时异常属于用户代码问题：只展示可行动的错误正文，不把内部调用栈倒到终端。
            var detail = ex.InnerException?.Message ?? ex.Message;
            TerminalHelper.WriteLine($"{TerminalColors.Error}代码执行失败: {TrimDetail(detail)}{AnsiStyleEnumConstants.Reset}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("执行代码", ex);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>截断过长的编译/运行输出，避免一次错误刷满整个终端。</summary>
    private static string TrimDetail(string detail) {
        const int maxLength = 4000;
        return detail.Length <= maxLength ? detail : detail[..maxLength] + "\n...（输出已截断）";
    }
}