
namespace JoinCode.ChatCommands;

/// <summary>
/// /hooks 命令 — 管理 Hook 配置，支持 list/add/remove/test 操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Hooks, Description = "管理 Hook 配置", Usage = "/hooks [list|add|remove|test] [args]", Category = ChatCommandCategory.Tools, ArgumentHint = "[list|add|remove|test]")]
[ChatCommandArg("action", Type = "string", Description = "Hook 操作", Enum = new[] { "list", "add", "remove", "test" })]
[ChatCommandArg("args", Type = "string", Description = "操作特定参数,如 add 的 Hook 配置")]
public sealed class HooksCommand : ChatCommandBase {
    /// <summary>支持的 Hook 事件清单（错误提示与列表页脚共用）。</summary>
    private const string SupportedEvents = "PreToolUse, PostToolUse, Notification, Stop, SessionStart, SubagentStart, SubagentStop, PreCompact, PostCompact";

    /// <summary>
    /// 异步执行 /hooks 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var hookManager = context.GetCommandServices().HookConfigurationManager;
        var args = ChatCommandBase.GetNormalizedArgs(context);

        if (string.IsNullOrEmpty(args) || args.Equals("list", StringComparison.OrdinalIgnoreCase)) {
            return await ListHooksAsync(hookManager).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "add", out _)) {
            return await AddHookAsync(hookManager, args, context.CancellationToken).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "remove", out _)) {
            return await RemoveHookAsync(hookManager, args, context.CancellationToken).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "test", out _)) {
            return TestHook(args);
        }

        TerminalHelper.WriteLine($"未知操作: {args}");
        TerminalHelper.WriteLine("支持的操作: list, add, remove, test");
        return ChatCommandResult.Continue();
    }

    private static async Task<ChatCommandResult> ListHooksAsync(IHookConfigurationManager? hookManager) {
        if (hookManager is null) {
            TerminalHelper.WriteLine("Hook 配置管理器未初始化");
            return ChatCommandResult.Continue();
        }

        try {
            var group = await hookManager.LoadAllHooksAsync().ConfigureAwait(false);
            var allHooks = group.Groups
                .SelectMany(g => g.Value.SelectMany(m => m.Value))
                .ToList();

            if (allHooks.Count == 0) {
                TerminalHelper.WriteLine("Hook 配置列表:");
                TerminalHelper.NewLine();
                TerminalHelper.WriteLine("  当前无已配置的 Hook");
                if (!WriteLoadDiagnostics(hookManager)) {
                    TerminalHelper.NewLine();
                }
                TerminalHelper.WriteLine("使用 /hooks add <event> <command> 添加 Hook");
                TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
                return ChatCommandResult.Continue();
            }

            // 交互模式：Selector 选择 Hook 查看详情
            if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                var selector = new Selector<HookEntry>(
                    "Hook 配置列表",
                    allHooks.Select(h => new HookEntry(h.Source.ToString(), h.Event.ToString() ?? "", h.Matcher ?? "*", h.Command.GetDisplayText())).ToArray(),
                    h => $"[{h.Source}] {h.Event} matcher={h.Matcher}",
                    h => $"命令: {h.Command}");

                var result = await selector.ShowAsync(CancellationToken.None).ConfigureAwait(false);
                if (!result.Cancelled && result.Selected is not null) {
                    TerminalHelper.NewLine();
                    TerminalHelper.WriteLine($"  来源: {result.Selected.Source}");
                    TerminalHelper.WriteLine($"  事件: {result.Selected.Event}");
                    TerminalHelper.WriteLine($"  匹配: {result.Selected.Matcher}");
                    TerminalHelper.WriteLine($"  命令: {result.Selected.Command}");
                }
            } else {
                // 非交互模式：纯文本列表
                TerminalHelper.WriteLine("Hook 配置列表:");
                TerminalHelper.NewLine();
                foreach (var hook in allHooks) {
                    var matcher = string.IsNullOrEmpty(hook.Matcher) ? "*" : hook.Matcher;
                    TerminalHelper.WriteLine($"  [{hook.Source}] {hook.Event} matcher={matcher} → {hook.Command.GetDisplayText()}");
                }
            }

            TerminalHelper.NewLine();
            WriteLoadDiagnostics(hookManager);
            TerminalHelper.WriteLine("使用 /hooks add <event> <command> 添加 Hook");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("加载Hook配置", ex);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>配置文件写错时给出可定位的一行说明——静默「当前无 Hook」是最难查的失败形态。</summary>
    private static bool WriteLoadDiagnostics(IHookConfigurationManager hookManager) {
        var diagnostics = hookManager.GetLoadDiagnostics();
        if (diagnostics.Count == 0) return false;

        TerminalHelper.WriteLine($"  ⚠ {diagnostics.Count} 个 Hook 配置文件读取失败（已跳过）:");
        foreach (var line in diagnostics) {
            TerminalHelper.WriteLine($"    {line}");
        }
        TerminalHelper.NewLine();
        return true;
    }

    private sealed record HookEntry(string Source, string Event, string Matcher, string Command);

    private static async Task<ChatCommandResult> AddHookAsync(
        IHookConfigurationManager? hookManager,
        string args,
        CancellationToken ct) {
        if (hookManager is null) {
            TerminalHelper.WriteLine("Hook 配置管理器未初始化");
            return ChatCommandResult.Continue();
        }

        var parts = args.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) {
            TerminalHelper.WriteLine("用法: /hooks add <event> <command>");
            TerminalHelper.WriteLine("示例: /hooks add PreToolUse 'echo 检查权限'");
            return ChatCommandResult.Continue();
        }

        var hookEvent = HookEventExtensions.FromValue(parts[1]);
        if (hookEvent is not { } evt) {
            TerminalHelper.WriteLine($"未知事件: {parts[1]}");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
            return ChatCommandResult.Continue();
        }

        var hook = new BashCommandHook { Command = parts[2] };

        try {
            await hookManager.AddHookAsync(HookSource.UserSettings, evt, null, hook, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"已添加 Hook: 事件={evt}, 命令={parts[2]}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("添加Hook", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static async Task<ChatCommandResult> RemoveHookAsync(
        IHookConfigurationManager? hookManager,
        string args,
        CancellationToken ct) {
        if (hookManager is null) {
            TerminalHelper.WriteLine("Hook 配置管理器未初始化");
            return ChatCommandResult.Continue();
        }

        var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) {
            TerminalHelper.WriteLine("用法: /hooks remove <event> <command>");
            TerminalHelper.WriteLine("示例: /hooks remove PreToolUse 'echo 检查权限'");
            return ChatCommandResult.Continue();
        }

        var removeParts = parts[1].Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (removeParts.Length < 2) {
            TerminalHelper.WriteLine("用法: /hooks remove <event> <command>");
            return ChatCommandResult.Continue();
        }

        var hookEvent = HookEventExtensions.FromValue(removeParts[0]);
        if (hookEvent is not { } evt) {
            TerminalHelper.WriteLine($"未知事件: {removeParts[0]}");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
            return ChatCommandResult.Continue();
        }

        var hook = new BashCommandHook { Command = removeParts[1] };

        try {
            // 移除不存在的 Hook 时 provider 静默 no-op —— 先查再删，避免假报「已移除」
            var group = await hookManager.LoadAllHooksAsync(ct).ConfigureAwait(false);
            var exists = group.GetAllHooksForEvent(evt)
                .Any(h => h.Source == HookSource.UserSettings && h.Command.IsEqualTo(hook));
            if (!exists) {
                TerminalHelper.WriteLine($"未找到 Hook: 事件={evt}, 命令={removeParts[1]}");
                return ChatCommandResult.Continue();
            }

            await hookManager.RemoveHookAsync(HookSource.UserSettings, evt, null, hook, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"已移除 Hook: 事件={evt}, 命令={removeParts[1]}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("移除Hook", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static ChatCommandResult TestHook(string args) {
        var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) {
            TerminalHelper.WriteLine("用法: /hooks test <event> [matcher]");
            return ChatCommandResult.Continue();
        }

        var hookEvent = HookEventExtensions.FromValue(parts[1]);
        if (hookEvent is null) {
            TerminalHelper.WriteLine($"未知事件: {parts[1]}");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"测试 Hook 事件: {hookEvent}");
        TerminalHelper.WriteLine("Hook 测试功能需要通过实际事件触发来验证");
        return ChatCommandResult.Continue();
    }
}