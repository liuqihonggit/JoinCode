namespace JoinCode.Adapters;

/// <summary>
/// CLI 权限确认处理器 — ^ 提示符交互式确认
/// 输入通过 ReplLoopStep 的 readTask 单通道路由，避免 stdin 竞争。
/// 只返回用户选择；批准副作用由 <c>PermissionAwareToolExecutor</c> 独占（TASK161）。
/// </summary>
public sealed class CliPermissionConfirmationHandler : IPermissionConfirmationHandler {
    private readonly IConfirmationGate? _confirmationGate;

    /// <summary>初始化 <see cref="CliPermissionConfirmationHandler"/> 实例</summary>
    /// <param name="confirmationGate">可选的确认门，用于在 REPL 单通道中路由用户输入</param>
    public CliPermissionConfirmationHandler(IConfirmationGate? confirmationGate = null) {
        _confirmationGate = confirmationGate;
    }

    /// <summary>在控制台显示权限确认提示并解析用户响应</summary>
    /// <param name="toolName">待确认的工具名称</param>
    /// <param name="confirmationPrompt">展示给用户的确认提示文本</param>
    /// <param name="ruleContent">触发本次确认的规则内容（TASK069-P5 — 非空时随提示打印原因与 /permissions 引导）</param>
    /// <param name="cancellationToken">取消令牌 — 取消视为拒绝</param>
    /// <returns>用户选择的确认动作（允许/始终允许/拒绝）；非交互环境自动拒绝。CLI 提示符形态不提供反馈输入，Feedback 恒 null</returns>
    public Task<PermissionConfirmResult> ConfirmAsync(string toolName, string confirmationPrompt, string? ruleContent = null, CancellationToken cancellationToken = default) {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(PermissionConfirmResult.Of(PermissionConfirmAction.Deny));

        return Task.FromResult(ConfirmBlocking(toolName, confirmationPrompt, ruleContent));
    }

    /// <summary>同步阻塞确认 — 复用 REPL 单通道门控读取 stdin（CLI 专属交互形态）</summary>
    private PermissionConfirmResult ConfirmBlocking(string toolName, string confirmationPrompt, string? ruleContent) {
        Cli.TerminalHelper.WriteLine();
        using (Cli.TerminalHelper.SetColor(ConsoleColor.Cyan))
            Cli.TerminalHelper.WriteRaw("^ ");
        using (Cli.TerminalHelper.SetColor(ConsoleColor.Yellow))
            Cli.TerminalHelper.WriteLine($"权限确认: {confirmationPrompt}");

        // TASK069-P5 — 触发原因区（对齐基准 PermissionRuleExplanation）：结构化规则内容存在时说明「为什么问我」
        if (!string.IsNullOrEmpty(ruleContent)) {
            using (Cli.TerminalHelper.SetColor(ConsoleColor.DarkGray)) {
                Cli.TerminalHelper.WriteLine($"  触发原因: {toolName}({ruleContent})");
                Cli.TerminalHelper.WriteLine("  /permissions 更新规则");
            }
        }

        using (Cli.TerminalHelper.SetColor(ConsoleColor.Cyan))
            Cli.TerminalHelper.WriteRaw("^ ");
        using (Cli.TerminalHelper.SetColor(ConsoleColor.DarkGray))
            Cli.TerminalHelper.WriteRaw("(y)允许 / (a)始终允许 / (n)拒绝 [n]: ");

        if (Cli.TerminalHelper.IsInputRedirected || Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            Cli.TerminalHelper.WriteLine("非交互环境，无法询问，已自动拒绝（交互界面里重试会弹确认）");
            return PermissionConfirmResult.Of(PermissionConfirmAction.Deny, automaticDenial: true);
        }

        try {
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _confirmationGate?.SetPending(tcs);

            var input = tcs.Task.GetAwaiter().GetResult();  // style-allow: sync-block — 同步确认契约: 权限确认接口同步返回用户选择

            _confirmationGate?.Clear();

            Cli.TerminalHelper.NewLine();

            return PermissionConfirmResult.Of(input.Trim().ToLowerInvariant() switch {
                "y" or "yes" => PermissionConfirmAction.Allow,
                "a" or "always" => PermissionConfirmAction.AlwaysAllow,
                _ => PermissionConfirmAction.Deny
            });
        } catch {
            _confirmationGate?.Clear();
            return PermissionConfirmResult.Of(PermissionConfirmAction.Deny);
        }
    }
}
