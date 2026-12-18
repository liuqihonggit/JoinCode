namespace JoinCode.ChatCommands;

/// <summary>
/// /ultraplan 命令 — 对齐 TS ultraplan.tsx
/// TS 使用深度规划模式，多步骤规划+执行
/// 对齐内容：深度规划+步骤执行+进度跟踪
/// 架构差异：TS 有 React 交互式计划面板，C# 为命令行操作
/// 待办：需要 PlanService 扩展支持多步骤执行器
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Ultraplan, Description = "超级计划模式：深度规划+执行", Usage = "/ultraplan [goal] [--steps N] [--execute]", Category = ChatCommandCategory.Agent, Aliases = ["up"], ArgumentHint = "[goal]")]
[ChatCommandArg("goal", Type = "string", Description = "规划目标描述")]
[ChatCommandArg("steps", Type = "number", Description = "规划步骤数")]
[ChatCommandArg("execute", Type = "boolean", Description = "是否自动执行计划", Default = "false")]
public sealed class UltraplanCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /ultraplan 命令，深度规划目标并可选自动执行计划步骤
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);

        if (args.Length == 0 || ChatCommandBase.IsHelpFlag(args[0])) {
            ShowHelp();
            return ChatCommandResult.Continue();
        }

        var (ok, goal, steps, autoExecute) = ParseUltraplanArgs(args);
        if (!ok) {
            return ChatCommandResult.Continue();
        }

        if (string.IsNullOrEmpty(goal)) {
            ShowHelp();
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"{TerminalColors.Primary}=== 超级计划模式 ==={AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"目标: {goal}");
        TerminalHelper.WriteLine($"最大步骤: {steps}");
        TerminalHelper.WriteLine($"自动执行: {(autoExecute ? "是" : "否")}");
        TerminalHelper.NewLine();

        try {
            if (autoExecute) {
                // --execute: 复用 PlanService.ExecutePlanWithResultAsync（已配置 ToolChoice.AutoInvoke）
                // LLM 会自动调用工具执行步骤，无需在命令层重复实现执行器
                await ExecutePlanViaPlanServiceAsync(context, goal, steps).ConfigureAwait(false);
            } else {
                // 默认: 仅生成并展示计划文本
                var prompt = $"Create a detailed step-by-step plan (maximum {steps} steps) to accomplish the following goal. For each step, specify: 1) What to do, 2) Why it's needed, 3) How to verify it succeeded.\n\nGoal: {goal}";

                var result = await context.GetCommandServices().ChatService.SendMessageAsync(prompt, context.CancellationToken).ConfigureAwait(false);
                if (ChatCommandBase.IsEmptyResponseFallback(result)) {
                    TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成计划（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
                } else {
                    TerminalHelper.WriteLine(result);
                }
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("计划已取消");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("超级计划", ex);
        }

        return ChatCommandResult.Continue();
    }

    private (bool Ok, string Goal, int Steps, bool AutoExecute) ParseUltraplanArgs(string[] args) {
        var goal = string.Empty;
        var steps = 5;
        var autoExecute = false;

        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg.Equals("--steps", StringComparison.OrdinalIgnoreCase)) {
                if (i + 1 >= args.Length || !int.TryParse(args[i + 1], out var parsedSteps) || parsedSteps <= 0) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}--steps 需要正整数。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
                    return (false, string.Empty, steps, autoExecute);
                }
                steps = parsedSteps;
                i++;
            } else if (arg.StartsWith("--steps=", StringComparison.OrdinalIgnoreCase)) {
                if (!int.TryParse(arg["--steps=".Length..], out var parsedSteps) || parsedSteps <= 0) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}--steps 需要正整数。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
                    return (false, string.Empty, steps, autoExecute);
                }
                steps = parsedSteps;
            } else if (arg is "--execute" or "-e") {
                autoExecute = true;
            } else if (arg.StartsWith("-", StringComparison.Ordinal)) {
                // 拼错的选项不能静默落进目标文本，否则计划会按默认参数生成
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {arg}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
                return (false, string.Empty, steps, autoExecute);
            } else {
                goal = string.IsNullOrEmpty(goal) ? arg : $"{goal} {arg}";
            }
        }

        return (true, ChatCommandBase.Unquote(goal), steps, autoExecute);
    }

    private static async Task ExecutePlanViaPlanServiceAsync(ChatCommandContext context, string goal, int steps) {
        var planService = context.GetCommandServices().PlanService;
        var prompt = $"[计划约束: 最多 {steps} 步]\n\n{goal}";
        var executionResult = await planService.ExecutePlanWithResultAsync(prompt, context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.NewLine();
        if (executionResult.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}=== 计划执行完成 ==={AnsiStyleEnumConstants.Reset}");
            if (!string.IsNullOrEmpty(executionResult.Result)) {
                TerminalHelper.WriteLine(executionResult.Result);
            }
            TerminalHelper.WriteLine($"{TerminalColors.Secondary}耗时: {executionResult.ExecutionTimeMs}ms{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}=== 计划执行失败 ==={AnsiStyleEnumConstants.Reset}");
            if (!string.IsNullOrEmpty(executionResult.Error)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}{executionResult.Error}{AnsiStyleEnumConstants.Reset}");
            }
        }
    }

    private static void ShowHelp() {
        TerminalHelper.WriteLine("=== 超级计划模式 ===\n");
        TerminalHelper.WriteLine("用法: /ultraplan <goal> [--steps N] [--execute]");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("深度规划+执行模式，AI 将:");
        TerminalHelper.WriteLine("  1. 分析目标并拆解为步骤");
        TerminalHelper.WriteLine("  2. 为每个步骤制定详细计划");
        TerminalHelper.WriteLine("  3. 逐步执行并验证结果");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("选项:");
        TerminalHelper.WriteLine("  --steps N    最大步骤数 (默认: 5)");
        TerminalHelper.WriteLine("  --execute    自动执行计划步骤");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("示例:");
        TerminalHelper.WriteLine("  /ultraplan 重构用户认证模块");
        TerminalHelper.WriteLine("  /ultraplan 添加单元测试 --steps 10");
        TerminalHelper.WriteLine("  /ultraplan 修复所有编译错误 --execute");
    }
}