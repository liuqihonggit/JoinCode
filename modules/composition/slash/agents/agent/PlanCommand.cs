namespace JoinCode.ChatCommands;

/// <summary>
/// /plan 命令 — 计划模式管理，支持进入/退出/查看状态/打开计划文件
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Plan, Description = "计划模式管理", Usage = "/plan [on|off|status|open] [描述]", Category = ChatCommandCategory.Agent, ArgumentHint = "[on|off|status|open]", Examples = ["/plan on 重构登录模块", "/plan status", "/plan off"], ExposeToMcp = true)]
[ChatCommandArg("action", Type = "string", Description = "计划操作: on=进入计划模式(可附目标描述), off=退出计划模式, status=查看当前状态, open=打开计划文件", Enum = new[] { "on", "off", "status", "open" })]
[ChatCommandArg("description", Type = "string", Description = "计划目标描述（仅 on 时可附带）")]
public sealed class PlanCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /plan 命令，根据子命令进入/退出/查看/打开计划模式
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /plan on 重构登录模块  |  /plan status  |  /plan off");
            return ChatCommandResult.Continue();
        }
        var parts = ChatCommandBase.GetSplitArgs(context);
        var subCommand = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;

        switch (subCommand) {
            case "":
            await ShowPlanStatusAsync(context).ConfigureAwait(false);
            break;
            case PlanSubCommandEnumConstants.On:
            case PlanSubCommandEnumConstants.Enter:
            await EnterPlanModeAsync(context, parts).ConfigureAwait(false);
            break;
            case PlanSubCommandEnumConstants.Off:
            case PlanSubCommandEnumConstants.Exit:
            if (RejectExtraArgs(parts)) break;
            await ExitPlanModeAsync(context).ConfigureAwait(false);
            break;
            case PlanSubCommandEnumConstants.Status:
            if (RejectExtraArgs(parts)) break;
            await ShowPlanStatusAsync(context).ConfigureAwait(false);
            break;
            case PlanSubCommandEnumConstants.Open:
            if (RejectExtraArgs(parts)) break;
            await OpenPlanFileAsync(context, context.GetCommandServices().FileSystem).ConfigureAwait(false);
            break;
            default:
            // 无参不再是隐式 toggle，未知 token 也不再当作计划目标：/plan statsu 会被静默带进计划模式。
            // 进入计划模式必须明确写 /plan on，拼错子命令时保持现状并给出正确写法。
            if (args.StartsWith('-')) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {args}{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {args}{AnsiStyleEnumConstants.Reset}");
            }
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("进入计划模式请用: /plan on <目标描述>（查看状态用 /plan status）");
            break;
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// status/off/open 不接受描述参数：多余词会被静默忽略，用户以为筛选条件生效。
    /// </summary>
    private static bool RejectExtraArgs(string[] parts) {
        if (parts.Length <= 1) return false;

        TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', parts[1..])}。用法: /plan {parts[0].ToLowerInvariant()}{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    private static async Task EnterPlanModeAsync(ChatCommandContext context, string? description) {
        var planModeManager = ResolvePlanModeManager(context);
        if (planModeManager is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}计划模式管理器不可用，尝试通过 PlanService 执行{AnsiStyleEnumConstants.Reset}");
            await FallbackExecutePlanAsync(context, description ?? string.Empty).ConfigureAwait(false);
            return;
        }

        var result = await planModeManager.EnterPlanModeAsync(
            description: description,
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Primary}已进入计划模式{AnsiStyleEnumConstants.Reset}");
            if (!string.IsNullOrEmpty(description)) {
                TerminalHelper.WriteLine($"  目标: {description}");
            }
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}进入计划模式失败: {result.ErrorMessage ?? "未知错误"}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static async Task EnterPlanModeAsync(ChatCommandContext context, string[] parts) {
        var description = parts.Length > 1 ? ChatCommandBase.Unquote(string.Join(" ", parts[1..])) : null;
        if (description is not null && ChatCommandBase.IsHelpFlag(description)) {
            TerminalHelper.WriteLine("用法: /plan on [目标描述]");
            TerminalHelper.WriteLine("示例: /plan on 重构登录模块");
            return;
        }
        if (description is not null && description.StartsWith('-')) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {description}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /plan on [目标描述]");
            return;
        }
        await EnterPlanModeAsync(context, description).ConfigureAwait(false);
    }

    private static async Task ExitPlanModeAsync(ChatCommandContext context) {
        var planModeManager = ResolvePlanModeManager(context);
        if (planModeManager is null) {
            TerminalHelper.WriteLine("计划模式管理器不可用");
            return;
        }

        // 没进入计划模式时引擎会抛英文 "Not currently in plan mode" — 这不是错误，直接说明现状
        if (!planModeManager.IsInPlanMode) {
            TerminalHelper.WriteLine("当前不在计划模式");
            return;
        }

        var result = await planModeManager.ExitPlanModeAsync(
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Primary}已退出计划模式{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}退出计划模式失败: {result.ErrorMessage ?? "未知错误"}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static async Task ShowPlanStatusAsync(ChatCommandContext context) {
        var planModeManager = ResolvePlanModeManager(context);
        if (planModeManager is null) {
            TerminalHelper.WriteLine("计划模式管理器不可用");
            return;
        }

        var planState = await planModeManager.GetPlanStatusAsync(context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine("=== 计划模式状态 ===");
        TerminalHelper.WriteLine($"  模式: {(planModeManager.IsInPlanMode ? $"{TerminalColors.Primary}已开启{AnsiStyleEnumConstants.Reset}" : "已关闭")}");

        if (planState is not null && planModeManager.IsInPlanMode) {
            if (!string.IsNullOrEmpty(planState.Description)) {
                TerminalHelper.WriteLine($"  目标: {planState.Description}");
            }

            if (planState.Steps.Count > 0) {
                TerminalHelper.WriteLine($"  步骤 ({planState.Steps.Count}):");
                for (var i = 0; i < planState.Steps.Count; i++) {
                    var step = planState.Steps[i];
                    var check = step.IsCompleted ? "✓" : "○";
                    TerminalHelper.WriteLine($"    {check} {i + 1}. {step.Description}");
                }
            }
        }

        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine(planModeManager.IsInPlanMode
            ? "使用 /plan off 退出计划模式；/plan open 打开计划文件"
            : "使用 /plan on [目标] 进入计划模式；/plan open 查看计划文件");
    }

    private static async Task OpenPlanFileAsync(ChatCommandContext context, IFileSystem fs) {
        var planFilePath = GetPlanFilePath();
        if (planFilePath is null || !fs.FileExists(planFilePath)) {
            TerminalHelper.WriteLine("计划文件不存在");
            TerminalHelper.WriteLine("提示: 先进入计划模式 /plan on，再使用 /plan open 编辑");
            return;
        }

        // 非交互模式(测试/管道/CI)禁止启动外部编辑器,否则会触发桌面应用弹窗
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var editor = Environment.GetEnvironmentVariable("EDITOR") ?? Environment.GetEnvironmentVariable("VISUAL") ?? "notepad";
            TerminalHelper.WriteLine($"将使用编辑器 {editor} 打开: {planFilePath}");
            return;
        }

        try {
            var processService = ChatCommandBase.GetService<IProcessService>(context);
            if (processService != null) {
                await processService.OpenAsync(planFilePath).ConfigureAwait(false);
            } else {
                var editor = Environment.GetEnvironmentVariable("EDITOR") ?? Environment.GetEnvironmentVariable("VISUAL") ?? "notepad";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                    FileName = editor,
                    Arguments = planFilePath,
                    UseShellExecute = true
                });
            }
            TerminalHelper.WriteLine($"已在编辑器中打开: {planFilePath}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("打开编辑器", ex);
            TerminalHelper.WriteLine($"计划文件路径: {planFilePath}");
        }
    }

    private static async Task FallbackExecutePlanAsync(ChatCommandContext context, string description) {
        if (context.GetCommandServices().PlanService is null) {
            TerminalHelper.WriteLine("PlanService 不可用");
            return;
        }

        if (string.IsNullOrWhiteSpace(description)) {
            TerminalHelper.WriteLine("请提供任务描述，例如: /plan 帮我创建一个TODO应用");
            return;
        }

        var result = await context.GetCommandServices().PlanService.ExecutePlanAsync(description, context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine(result);
    }

    private static IPlanModeManager? ResolvePlanModeManager(ChatCommandContext context) {
        return ChatCommandBase.GetService<IPlanModeManager>(context, typeof(IPlanModeManager));
    }

    private static string? GetPlanFilePath() {
        var appDataPath = Path.Combine(
            AppDataConstants.Paths.JccDirectory,
            "plan.md");
        return appDataPath;
    }
}