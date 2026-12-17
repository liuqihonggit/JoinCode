namespace JoinCode.ChatCommands;

/// <summary>
/// /install 命令 — 对齐 TS install.tsx
/// TS 类型为 prompt，将安装请求发送给 AI 执行
/// 对齐内容：将安装任务描述发送给 ChatService
/// 架构差异：TS 有 React 交互式确认，C# 为直接发送
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Install, Description = "让 AI 执行安装任务", Usage = "/install <package-or-command>", Category = ChatCommandCategory.Tools, ArgumentHint = "<package-or-command>")]
[ChatCommandArg("package", Type = "string", Description = "要安装的包名或命令", Required = true)]
public sealed class InstallCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /install 命令，将安装任务发送给 AI 执行
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var target = ChatCommandBase.GetNormalizedArgs(context);

        if (ChatCommandBase.IsHelpFlag(target)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /install nodejs");
            return ChatCommandResult.Continue();
        }

        if (string.IsNullOrEmpty(target)) {
            // 无参数时：StepFlow 引导选择安装目标
            var flow = new StepFlow(
            [
                new Step("选择安装类型", "按类型确定要装的名称，再用 /install <名称> 开始安装:\n\n  - 系统工具（nodejs、python、docker、git...）\n  - NuGet 包\n  - npm 包\n  - 其他\n\n例如: /install nodejs"),
                new Step("安装说明", "AI 将自动检测操作系统并使用合适的包管理器完成安装。\n\n示例:\n  /install nodejs\n  /install python\n  /install docker\n  /install <nuget-package-name>\n\n安装完成后 AI 会验证安装是否成功。"),
            ]);

            await flow.ShowAsync(context.CancellationToken).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"即将安装: {TerminalColors.Accent}{target}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("AI 将自动检测操作系统并使用合适的包管理器。");

        if (context.Confirm is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}安装需要交互确认，当前为非交互模式，已取消；请在交互式终端中重新运行 /install {target}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        if (!context.Confirm.Invoke("确认开始安装？")) {
            TerminalHelper.WriteLine("安装已取消");
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}正在请求 AI 安装: {target}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("请等待 AI 完成安装和验证...");

        var prompt = $"Please install {target} on this system. Detect the operating system and use the appropriate package manager. Verify the installation was successful after completing it.";

        try {
            var result = await context.GetCommandServices().ChatService.SendMessageAsync(prompt, context.CancellationToken).ConfigureAwait(false);
            if (ChatCommandBase.IsEmptyResponseFallback(result)) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成安装结果（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine(result);
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("安装任务已取消");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("安装任务", ex);
        }

        return ChatCommandResult.Continue();
    }
}