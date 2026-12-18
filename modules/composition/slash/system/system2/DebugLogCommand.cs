namespace JoinCode.ChatCommands;

/// <summary>
/// /debuglog 子选项标志枚举 — [EnumValue] 由 EnumMetadataGenerator 自动生成 DebugLogFlagEnumConstants + DebugLogFlagExtensions
/// </summary>
public enum DebugLogFlag {
    /// <summary>
    /// 仅显示错误
    /// </summary>
    [EnumValue("--error")]
    [EnumValue("-e")]
    Error,
    /// <summary>
    /// 显示警告与错误
    /// </summary>
    [EnumValue("--warn")]
    [EnumValue("-w")]
    Warn,
    /// <summary>
    /// 仅显示初始化信息
    /// </summary>
    [EnumValue("--init")]
    [EnumValue("-i")]
    Init,
    /// <summary>
    /// 仅显示系统提示词
    /// </summary>
    [EnumValue("--prompt")]
    [EnumValue("-p")]
    Prompt,
    /// <summary>
    /// 仅显示诊断日志
    /// </summary>
    [EnumValue("--log")]
    [EnumValue("-l")]
    Log,
    /// <summary>
    /// 显示全部信息
    /// </summary>
    [EnumValue("--all")]
    [EnumValue("-a")]
    All,
    /// <summary>
    /// 清空日志缓冲区
    /// </summary>
    [EnumValue("--clear")]
    [EnumValue("-c")]
    Clear,
}

/// <summary>
/// /debuglog 命令 — 显示运行流程全貌：初始化状态、警告、错误、日志、系统提示词
/// /debuglog          全部信息（等同 --all）
/// /debuglog -a       全部信息
/// /debuglog -e       仅错误
/// /debuglog -w       仅警告+错误
/// /debuglog -i       仅初始化信息
/// /debuglog -p       仅系统提示词
/// /debuglog -l       仅诊断日志
/// /debuglog -c       清空日志缓冲区
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.DebugLog, Description = "显示运行流程全貌（初始化|警告|错误|日志|系统提示词）",
    Usage = "/debuglog [-a|-e|-w|-i|-p|-l|-c]",
    Category = ChatCommandCategory.System, ArgumentHint = "[-a|--all|-e|--error|-w|--warn|-i|--init|-p|--prompt|-l|--log|-c|--clear]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("flags", Type = "string", Description = "显示标志（可组合）", Enum = new[] { "-a", "--all", "-e", "--error", "-w", "--warn", "-i", "--init", "-p", "--prompt", "-l", "--log", "-c", "--clear" })]
public sealed class DebugLogCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /debuglog 命令 — 根据标志位渲染对应的诊断信息或清空日志缓冲区
    /// </summary>
    /// <param name="context">命令执行上下文，包含参数与服务容器</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = GetSplitArgs(context);
        if (args.Length == 1 && IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /debuglog  |  /debuglog -e  |  /debuglog --prompt");
            return ChatCommandResult.Continue();
        }
        var (sectionFlags, clear, unknown) = ParseFlags(args);

        // 拼错标志不能静默回退成「全部显示」：用户以为只看错误，实际刷出全部诊断
        if (unknown is not null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {unknown}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        if (clear) {
            var buffer = GetService<IDebugLogBuffer>(context);
            if (buffer is not null) {
                buffer.Clear();
                TerminalHelper.WriteLine($"{TerminalColors.Success}日志缓冲区已清空{AnsiStyleEnumConstants.Reset}");
            }
            return ChatCommandResult.Continue();
        }

        var content = await RenderSectionsAsync(sectionFlags, context).ConfigureAwait(false);
        TerminalHelper.WriteLine(content);
        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 根据标志位渲染对应的内容 — 委托给 DebugLogRenderer 公共实现
    /// 决策: 复用 DebugLogRenderer，避免与启动流程（InitDebugDumpStep）代码重复
    /// 优先级保持与原实现一致: Error > Warn > Log > Prompt > Init > All
    /// 原逻辑中 Init/Prompt/Log 检查顺序执行且都会 sb.Clear() 覆盖，最终优先级为 Log > Prompt > Init
    /// </summary>
    private static async Task<string> RenderSectionsAsync(DebugSection sectionFlags, ChatCommandContext context) {
        var services = context.Services;
        var ct = context.CancellationToken;

        if (sectionFlags.HasFlag(DebugSection.Error)) {
            return DebugLogRenderer.RenderErrors(services);
        }

        if (sectionFlags.HasFlag(DebugSection.Warn)) {
            return DebugLogRenderer.RenderWarningsAndErrors(services);
        }

        if (sectionFlags.HasFlag(DebugSection.Log)) {
            return DebugLogRenderer.RenderLogs(services);
        }

        if (sectionFlags.HasFlag(DebugSection.Prompt)) {
            return await DebugLogRenderer.RenderSystemPromptAsync(services).ConfigureAwait(false);
        }

        if (sectionFlags.HasFlag(DebugSection.Init)) {
            return await DebugLogRenderer.RenderInitAsync(services, ct).ConfigureAwait(false);
        }

        return await DebugLogRenderer.RenderAllAsync(services, ct).ConfigureAwait(false);
    }

    private static (DebugSection Flags, bool Clear, string? Unknown) ParseFlags(string[] args) {
        var flags = DebugSection.None;
        var clear = false;

        foreach (var arg in args) {
            var flag = DebugLogFlagExtensions.FromValue(arg);
            if (flag is null) return (flags, clear, arg);
            switch (flag.Value) {
                case DebugLogFlag.Error: flags |= DebugSection.Error; break;
                case DebugLogFlag.Warn: flags |= DebugSection.Warn; break;
                case DebugLogFlag.Init: flags |= DebugSection.Init; break;
                case DebugLogFlag.Prompt: flags |= DebugSection.Prompt; break;
                case DebugLogFlag.Log: flags |= DebugSection.Log; break;
                case DebugLogFlag.All: flags = DebugSection.All; break;
                case DebugLogFlag.Clear: clear = true; break;
            }
        }

        if (flags == DebugSection.None && !clear)
            flags = DebugSection.All;

        return (flags, clear, null);
    }

    [Flags]
    private enum DebugSection {
        None = 0,
        Init = 1,
        Error = 2,
        Warn = 4,
        Log = 8,
        Prompt = 16,
        All = Init | Error | Warn | Log | Prompt,
    }
}