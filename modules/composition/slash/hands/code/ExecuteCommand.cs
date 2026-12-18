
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
        var code = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(code)) {
            const string helpExample = "/execute System.Console.WriteLine(\"Hello World\");";
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine($"示例: {helpExample}");
            return ChatCommandResult.Continue();
        }
        if (string.IsNullOrWhiteSpace(code)) {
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
            var result = await context.GetCommandServices().CodeService.ExecuteCodeAsync(code, context.CancellationToken).ConfigureAwait(false);

            _logger?.LogInformation("执行结果:\n==============\n{Result}", result);

            // 旧实现只写日志、不写终端：成功的代码执行完全静默，用户以为命令没生效。
            // CodeService 返回的正文已带「执行结果 / [输出]」结构，命令层不再重复加标题。
            if (string.IsNullOrWhiteSpace(result)) {
                TerminalHelper.WriteLine("执行完成（无输出）");
            } else {
                // 编译失败由 CodeSandboxMiddleware 转成结果字符串返回（不抛异常），同样要裁掉 MSBuild 噪音
                TerminalHelper.WriteLine(FormatDetail(result));
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("代码执行已取消");
        } catch (CodeExecutionException ex) {
            // 编译失败/运行时异常属于用户代码问题：只展示可行动的错误正文，不把内部调用栈倒到终端。
            var detail = ex.InnerException?.Message ?? ex.Message;
            TerminalHelper.WriteLine($"{TerminalColors.Error}代码执行失败: {FormatDetail(detail)}{AnsiStyleEnumConstants.Reset}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("执行代码", ex);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 编译输出只保留可行动部分 —— MSBuild 的还原行、临时沙箱目录、重复的错误摘要与耗时统计
    /// 对用户没有信息量（TASK230 遗留：真机一屏里 80% 是这些）。
    /// </summary>
    private static string FormatDetail(string detail) {
        var lines = detail.Split('\n').Select(static line => line.TrimEnd('\r')).ToArray();

        var errorLines = lines
            .Where(static line => line.Contains(": error ", StringComparison.Ordinal))
            .Select(StripProjectSuffix)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (errorLines.Length == 0)
            return TrimDetail(detail);

        // 保留首行的 [CMPxxx] 摘要码（用户报障时要贴的就是它），其余只留可行动的错误行
        var header = lines.Length > 0 && lines[0].Contains("[CMP", StringComparison.Ordinal) ? lines[0].Trim() + "\n" : string.Empty;
        return header + string.Join('\n', errorLines);
    }

    /// <summary>去掉 MSBuild 附在错误行尾的 <c>[C:\...\Sandbox.csproj]</c> 与沙箱临时目录前缀。</summary>
    private static string StripProjectSuffix(string line) {
        var projectIndex = line.LastIndexOf(" [", StringComparison.Ordinal);
        if (projectIndex > 0 && line.EndsWith(']'))
            line = line[..projectIndex];

        // ...\Temp\csharp_sandbox_xxx\Program.cs(1,1): error CS0103: ... → Program.cs(1,1): error CS0103: ...
        var locationIndex = line.IndexOf('(');
        if (locationIndex > 0) {
            var separatorIndex = line.LastIndexOfAny(['\\', '/'], locationIndex);
            if (separatorIndex >= 0 && separatorIndex < locationIndex)
                line = line[(separatorIndex + 1)..];
        }

        return line.Trim();
    }

    /// <summary>截断过长的编译/运行输出，避免一次错误刷满整个终端。</summary>
    private static string TrimDetail(string detail) {
        var maxLength = FeatureFlagCatalog.GetInt("ExecuteCommand.MaxOutputDetailChars"); // yaml默认 4000
        return detail.Length <= maxLength ? detail : detail[..maxLength] + "\n...（输出已截断）";
    }
}