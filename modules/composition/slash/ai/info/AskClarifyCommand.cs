namespace JoinCode.ChatCommands;

/// <summary>
/// /ask 命令 (别名 /??) — 需求澄清模式
/// 进入子循环，AI 以产品经理思维用 AskUserQuestion 工具多轮提问，直到需求明确
/// 提示词由共享澄清模块（<see cref="ClarificationPromptBuilder"/>，TASK368）统一构造，不进入 PromptSection 体系
/// </summary>
[ChatCommand(
    Name = ChatCommandNameEnumConstants.AskClarify,
    Description = "需求澄清模式 — AI 多轮提问帮你明确需求",
    Usage = "/ask [需求描述]",
    Category = ChatCommandCategory.Info,
    Aliases = ["??"],
    ArgumentHint = "[需求描述]")]
[ChatCommandArg("description", Type = "string", Description = "需求描述文本,作为澄清循环的初始输入")]
public sealed class AskClarifyCommand : ChatCommandBase {
    /// <summary>
    /// 需求已明确的标记 — LLM 输出此标记时退出澄清循环（契约值单一来源：<see cref="ClarificationContract.DoneMarker"/>）
    /// </summary>
    internal const string ClarifyDoneMarker = ClarificationContract.DoneMarker;

    /// <inheritdoc/>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var requirement = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(requirement)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /ask 我想做一个登录页面");
            TerminalHelper.WriteLine("交互式终端进入多轮澄清；无交互通道宿主带需求描述做单轮分析。");
            return ChatCommandResult.Continue();
        }

        var chatService = context.GetCommandServices().ChatService;

        // 无交互输入通道的宿主（TUI/bridge/sdk：stdin 是协议流）不能走多轮 ReadLine 循环 —
        // 读不到输入会立刻空退出，且物理 stdout 可能是 NDJSON 协议管道，直写裸文本会污染协议。
        if (TerminalHelper.IsInputRedirected && !TerminalHelper.ForceInteractive) {
            try {
                await RunClarifyHeadlessAsync(chatService, requirement, context).ConfigureAwait(false);
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                HandleError("需求澄清", ex);
            }

            return ChatCommandResult.Continue();
        }

        var bufferedOut = TerminalHelper.Out;
        await using var realStdout = new StreamWriter(Console.OpenStandardOutput(), Console.OutputEncoding, leaveOpen: true) { AutoFlush = true };
        // 输出被重定向时物理 stdout 不是用户终端（可能是协议管道），保持捕获写入器
        if (!TerminalHelper.IsOutputRedirected) {
            TerminalHelper.SetOut(realStdout);
        }

        try {
            await RunClarifyLoopAsync(chatService, requirement, context.CancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            HandleError("需求澄清", ex);
        } finally {
            TerminalHelper.SetOut(bufferedOut);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 无交互通道宿主的单轮澄清 — 无参数时给出用法引导；带需求时把「澄清提示词 + 需求」
    /// 作为唯一一轮请求发出去，回答经捕获写入器回到宿主消息流（后续问答走正常对话）。
    /// </summary>
    private static async Task RunClarifyHeadlessAsync(IChatService chatService, string requirement, ChatCommandContext context) {
        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"{TerminalColors.Accent}{AnsiStyleEnumConstants.Bold}╔══ 需求澄清模式 ══╗{AnsiStyleEnumConstants.Reset}");

        if (string.IsNullOrEmpty(requirement.Trim())) {
            TerminalHelper.WriteLine("当前终端无法进行多轮交互输入，请带上需求描述使用，例如：");
            TerminalHelper.WriteLine("  /ask 我想做一个登录页面");
            TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}（交互式 CLI/TUI 中可直接输入 /ask 进入多轮澄清；/?? 为兼容别名）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}━━ AI 分析中 ━━{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine();

        var message = $"{AskClarifyPrompts.SystemPrompt}\n\n---\n\n用户需求: {requirement}";

        await foreach (var evt in chatService.StreamWithEventsAsync(message, context.CancellationToken).ConfigureAwait(false)) {
            evt.Switch(
                onText: content => {
                    if (content.Length > 0) {
                        TerminalHelper.WriteRaw(content);
                    }
                },
                onThinking: _ => { },
                onToolStart: (toolName, _, _) => {
                    TerminalHelper.WriteLine();
                    TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}  [工具] {toolName}{AnsiStyleEnumConstants.Reset}");
                },
                onToolEnd: (toolName, resultText, _, isToolError, _) => {
                    if (isToolError)
                        TerminalHelper.WriteLine($"  {TerminalColors.Error}工具错误: {Truncate(resultText, 200)}{AnsiStyleEnumConstants.Reset}");
                },
                onToolProgress: (_, _, _) => { },
                onLoopDetected: (_, _, _) => { },
                onTimingSummary: _ => { },
                onDone: (_, _) => { });
        }

        TerminalHelper.NewLine();
    }

    /// <summary>
    /// 澄清子循环 — 发送消息、消费事件、检查退出条件
    /// </summary>
    private static async Task RunClarifyLoopAsync(IChatService chatService, string initialArgs, CancellationToken ct) {
        WriteClarifyBanner();

        var isFirstRound = true;
        var currentInput = initialArgs.Trim();

        while (!ct.IsCancellationRequested) {
            if (string.IsNullOrEmpty(currentInput)) {
                TerminalHelper.WriteRaw($"{AnsiStyleEnumConstants.Dim}请描述你的需求(或输入 /end 退出): {AnsiStyleEnumConstants.Reset}");
                currentInput = TerminalHelper.ReadLine().Trim();
                if (string.IsNullOrEmpty(currentInput) || IsExitCommand(currentInput)) {
                    TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}已退出澄清模式。{AnsiStyleEnumConstants.Reset}");
                    return;
                }
            }

            var message = isFirstRound
                ? $"{AskClarifyPrompts.SystemPrompt}\n\n---\n\n用户需求: {currentInput}"
                : currentInput;

            TerminalHelper.WriteLine();
            TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}━━ AI 分析中 ━━{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine();

            var response = await ConsumeClarifyResponseAsync(chatService, message, ct).ConfigureAwait(false);
            TerminalHelper.NewLine();

            if (response.Contains(ClarifyDoneMarker, StringComparison.OrdinalIgnoreCase)) {
                WriteClarifyDoneMessage();
                return;
            }

            isFirstRound = false;
            currentInput = string.Empty;

            TerminalHelper.WriteLine();
            TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}AI 还在澄清中,你可以补充信息或直接回车结束: {AnsiStyleEnumConstants.Reset}");
        }
    }

    private static void WriteClarifyBanner() {
        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"{TerminalColors.Accent}{AnsiStyleEnumConstants.Bold}╔══ 需求澄清模式 ══╗{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Accent}║ AI 会多轮提问帮你明确需求  ║{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Accent}║ 输入 {AnsiStyleEnumConstants.Bold}/end{AnsiStyleEnumConstants.Reset}{TerminalColors.Accent} 退出  需求明确后自动结束 ║{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Accent}╚════════════════════╝{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine();
    }

    private static void WriteClarifyDoneMessage() {
        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"{TerminalColors.Accent}{AnsiStyleEnumConstants.Bold}✓ 需求澄清完成{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}以上是明确后的需求总结,可以直接开始开发。{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine();
    }

    private static async Task<string> ConsumeClarifyResponseAsync(IChatService chatService, string message, CancellationToken ct) {
        var responseBuilder = new StringBuilder();
        await foreach (var evt in chatService.StreamWithEventsAsync(message, ct).ConfigureAwait(false)) {
            evt.Switch(
                onText: content => {
                    if (content.Length > 0) {
                        responseBuilder.Append(content);
                        TerminalHelper.WriteRaw(content);
                    }
                },
                onThinking: _ => { },
                onToolStart: (toolName, _, _) => {
                    TerminalHelper.WriteLine();
                    TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}  [工具] {toolName}{AnsiStyleEnumConstants.Reset}");
                },
                onToolEnd: (toolName, resultText, _, isToolError, _) => {
                    if (isToolError)
                        TerminalHelper.WriteLine($"  {TerminalColors.Error}工具错误: {Truncate(resultText, 200)}{AnsiStyleEnumConstants.Reset}");
                },
                onToolProgress: (_, _, _) => { },
                onLoopDetected: (_, _, _) => { },
                onTimingSummary: _ => { },
                onDone: (_, _) => { });
        }
        return responseBuilder.ToString();
    }

    /// <summary>
    /// 判断是否为退出命令（契约单一来源：<see cref="ClarificationContract.IsExitCommand"/>）
    /// </summary>
    internal static bool IsExitCommand(string input) => ClarificationContract.IsExitCommand(input);

    /// <summary>
    /// 截断文本用于显示
    /// </summary>
    private static string Truncate(string? text, int maxLength) {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= maxLength ? text : string.Concat(text.AsSpan(0, maxLength), "...");
    }
}

/// <summary>
/// 需求澄清提示词 — 共享澄清模块（TASK368）的 /ask 入口，不进入 PromptSection 体系。
/// 提示词正文由 <see cref="ClarificationPromptBuilder"/> 统一构造（CLI 循环 / headless 单轮 / TUI 澄清模式共用）。
/// </summary>
public static class AskClarifyPrompts {
    /// <summary>
    /// 澄清模式系统提示词 — 作为第一条消息前缀发送给 LLM（每次读取时按开关解析：默认走共享澄清模块，
    /// <c>JCC_UNIFIED_CLARIFICATION=0</c> 回退 <see cref="LegacySystemPrompt"/>）。
    /// </summary>
    public static string SystemPrompt => ClarificationPromptBuilder.Build(ClarificationTemplate.Ask);

    /// <summary>
    /// 统一澄清模块上线前的旧提示词 — 仅 <c>JCC_UNIFIED_CLARIFICATION=0</c> 时回退使用（TASK368 保留，不删除）。
    /// </summary>
    public static string LegacySystemPrompt => $"""
【需求澄清模式】
你是一个通用编程智能体,你需要协助用户提供专业知识,每次回答的时候要附带解释选型的好坏,让用户做选择题而不是问答题.
如果涉及代码功能设计,按照鱼骨图思路展开,从难点开始分解,每次用 {UserInteractionToolNameEnumConstants.AskUserQuestion} 工具询问用户选择.

请你把用户当成什么都不懂的新手,要求可能很模糊,也可能不准确,甚至会出现一些专业性的错误,你要以产品经理的思维先去理解用户的需求,请你根据自己的判断协助用户完成项目.

【澄清规则】
1. 用户已描述需求时,第一步先用你自己的话重述你认为用户的目标是什么、试图解决的问题是什么,请用户确认或纠正,确认后再进入提问环节;用户尚未描述需求时,先问清用户想做什么
2. 你现在处于需求澄清模式,目标是帮助用户明确需求,而不是直接写代码
3. 每次回应优先使用 {UserInteractionToolNameEnumConstants.AskUserQuestion} 工具向用户提问,提供2-4个选项让用户选择
4. 每个选项必须附带解释选型的好坏,让用户做选择题而非问答题
5. 涉及代码功能设计时,按鱼骨图思路展开:从主干目标开始,逐层分解到子问题,从难点开始突破
6. 当你认为需求已经足够明确时,输出"【需求已明确】"标记,然后总结需求清单
7. 把用户当成什么都不懂的新手,以产品经理思维理解需求,主动发现需求中的矛盾和遗漏
""";
}