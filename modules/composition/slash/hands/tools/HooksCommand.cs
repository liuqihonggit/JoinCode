
namespace JoinCode.ChatCommands;

/// <summary>
/// /hooks 命令 — 管理 Hook 配置，支持 list/add/remove/test 操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Hooks, Description = "管理 Hook 配置", Usage = "/hooks [list|add|remove|test] [args]", Category = ChatCommandCategory.Tools, ArgumentHint = "[list|add|remove|test]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: list=列出当前 Hook, add=添加 Hook, remove=移除 Hook, test=试运行指定 Hook", Enum = new[] { "list", "add", "remove", "test" })]
[ChatCommandArg("args", Type = "string", Description = "操作参数: add <事件名> <命令>，remove/test 接事件名或 Hook 标识")]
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

        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /hooks list  |  /hooks add PreToolUse 'echo 检查权限'  |  /hooks test PreToolUse");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
            return ChatCommandResult.Continue();
        }

        if (string.IsNullOrEmpty(args)) {
            return await ListHooksAsync(hookManager).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "list", out var listArgs)) {
            if (ChatCommandBase.IsHelpFlag(listArgs)) {
                TerminalHelper.WriteLine("用法: /hooks list");
                return ChatCommandResult.Continue();
            }
            if (!string.IsNullOrEmpty(listArgs)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {listArgs}。用法: /hooks list{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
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

    /// <summary>剥离整串外层引号 — 帮助示例与 shell 习惯都会给带空格的命令加引号，配置里应存裸命令。</summary>
    private static string StripWrappingQuotes(string value) {
        if (value.Length >= 2 && ((value[0] == '\'' && value[^1] == '\'') || (value[0] == '"' && value[^1] == '"'))) {
            return value[1..^1];
        }
        return value;
    }

    private sealed record HookEntry(string Source, string Event, string Matcher, string Command);

    private static async Task<ChatCommandResult> AddHookAsync(
        IHookConfigurationManager? hookManager,
        string args,
        CancellationToken ct) {
        var parts = args.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && ChatCommandBase.IsHelpFlag(parts[1])) {
            TerminalHelper.WriteLine("用法: /hooks add <event> <command>");
            TerminalHelper.WriteLine("示例: /hooks add PreToolUse 'echo 检查权限'");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
            return ChatCommandResult.Continue();
        }
        if (hookManager is null) {
            TerminalHelper.WriteLine("Hook 配置管理器未初始化");
            return ChatCommandResult.Continue();
        }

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

        // 帮助示例写作 /hooks add PreToolUse 'echo 检查权限'：引号是手输分隔符，写进配置后会变成
        // 名为「echo 检查权限」的可执行文件，hook 必然执行失败
        var commandText = StripWrappingQuotes(parts[2]);
        var hook = new BashCommandHook { Command = commandText };

        try {
            // 重复添加同一 event+command 会在每次工具调用时执行两遍（列表里也重复显示）
            var existing = await hookManager.GetHooksForEventAsync(evt, null, ct).ConfigureAwait(false);
            if (existing.Any(h => h.Source == HookSource.UserSettings
                && h.Command is BashCommandHook bash
                && string.Equals(bash.Command, commandText, StringComparison.Ordinal))) {
                TerminalHelper.WriteLine($"该 Hook 已存在，未重复添加: 事件={evt}, 命令={commandText}");
                return ChatCommandResult.Continue();
            }

            await hookManager.AddHookAsync(HookSource.UserSettings, evt, null, hook, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"已添加 Hook: 事件={evt}, 命令={commandText}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("添加Hook", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static async Task<ChatCommandResult> RemoveHookAsync(
        IHookConfigurationManager? hookManager,
        string args,
        CancellationToken ct) {
        var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && ChatCommandBase.IsHelpFlag(parts[1])) {
            TerminalHelper.WriteLine("用法: /hooks remove <event> <command>");
            TerminalHelper.WriteLine("示例: /hooks remove PreToolUse 'echo 检查权限'");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
            return ChatCommandResult.Continue();
        }
        if (hookManager is null) {
            TerminalHelper.WriteLine("Hook 配置管理器未初始化");
            return ChatCommandResult.Continue();
        }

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

        // 与 add 同口径剥引号；已存在配置里带引号的旧条目也按剥离后比较，避免「明明有却删不掉」
        var commandText = StripWrappingQuotes(removeParts[1]);

        try {
            // 移除不存在的 Hook 时 provider 静默 no-op —— 先查再删，避免假报「已移除」
            var group = await hookManager.LoadAllHooksAsync(ct).ConfigureAwait(false);
            var existing = group.GetAllHooksForEvent(evt)
                .FirstOrDefault(h => h.Source == HookSource.UserSettings
                    && h.Command is BashCommandHook bash
                    && StripWrappingQuotes(bash.Command) == commandText);
            if (existing is null) {
                TerminalHelper.WriteLine($"未找到 Hook: 事件={evt}, 命令={commandText}");
                return ChatCommandResult.Continue();
            }

            await hookManager.RemoveHookAsync(HookSource.UserSettings, evt, null, existing.Command, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"已移除 Hook: 事件={evt}, 命令={commandText}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("移除Hook", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static ChatCommandResult TestHook(string args) {
        // 这里拿到的是完整参数串（含 test），按 3 段拆才能把 event 与可选 matcher 分开；
        // 旧写法 split 2 会把 "PreToolUse x" 整串当事件，Usage 声明的 matcher 永远无法使用
        var parts = args.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && ChatCommandBase.IsHelpFlag(parts[1])) {
            TerminalHelper.WriteLine("用法: /hooks test <event> [matcher]");
            TerminalHelper.WriteLine($"支持的事件: {SupportedEvents}");
            return ChatCommandResult.Continue();
        }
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
        if (parts.Length > 2) {
            TerminalHelper.WriteLine($"匹配器: {StripWrappingQuotes(parts[2])}");
        }
        TerminalHelper.WriteLine("Hook 测试功能需要通过实际事件触发来验证");
        return ChatCommandResult.Continue();
    }
}