namespace JoinCode.ChatCommands;

/// <summary>
/// /trust 命令 — 管理工作区信任目录
/// 支持添加、移除、列出、清除信任目录,信任的工作区可执行受限操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Trust, Description = "管理工作区信任目录", Usage = "/trust [list|add|remove|clear]", Category = ChatCommandCategory.Auth, ArgumentHint = "[list|add|remove|clear]", Examples = ["/trust", "/trust add", "/trust list"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: list=列出已信任目录, add=信任当前工作区, remove=移除当前工作区信任, clear=清除所有信任目录", Enum = new[] { "list", "add", "remove", "clear" }, Default = "list")]
public sealed class TrustCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /trust 命令 — 管理工作区信任目录
    /// 根据子命令执行对应操作:status 显示状态、add 添加信任、remove 移除信任、list 列出全部、clear 清除全部
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if ((parts.Length == 1 && ChatCommandBase.IsHelpFlag(parts[0]))
            || (parts.Length == 2 && ChatCommandBase.IsHelpFlag(parts[1]))) {
            ShowTrustUsage();
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var manager = ChatCommandBase.GetService<ITrustFolderManager>(context, typeof(ITrustFolderManager));
        if (manager is null)
            return Task.FromResult(ChatCommandResult.Continue());

        var workspacePath = context.GetCommandServices().FileSystem.GetCurrentDirectory();

        // 每个子命令只作用于当前工作区；/trust remove /path 里的路径不能被静默忽略。
        if (parts.Length > 1) {
            // 「未知参数: nope」读起来像拼错子命令，真正的原因是这些子命令不接受参数
            TerminalHelper.WriteLine(
                $"{TerminalColors.Error}/trust {parts[0].ToLowerInvariant()} 不接受参数（收到: {parts[1]}）—— 它只操作当前工作区: {workspacePath}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}如需管理其他目录，请先在目标目录里打开 jcc 再执行{AnsiStyleEnumConstants.Reset}");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var cmd = string.IsNullOrEmpty(args) ? "status" : args.ToLowerInvariant();
        switch (cmd) {
            case "status":
                ShowStatus(manager, workspacePath);
                break;
            case "add":
                AddTrust(manager, workspacePath);
                break;
            case "remove":
                RemoveTrust(manager, workspacePath);
                break;
            case "list":
                ListAll(manager, context.GetCommandServices().FileSystem);
                break;
            case "clear":
                ClearTrust(manager);
                break;
            default:
                ShowTrustUsage();
                break;
        }

        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static void AddTrust(ITrustFolderManager manager, string workspacePath) {
        // 已在信任清单时 Trust 是 no-op，回执不能说成刚完成一次添加
        if (manager.IsTrusted(workspacePath)) {
            TerminalHelper.WriteLine($"当前工作区已信任: {workspacePath}");
        } else {
            manager.Trust(workspacePath);
            TerminalHelper.WriteLine($"{TerminalColors.Success}已信任当前工作区: {workspacePath}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static void RemoveTrust(ITrustFolderManager manager, string workspacePath) {
        // Untrust 对未信任路径静默 no-op —— 不查就报「已移除」会让用户以为撤销了信任
        if (!manager.IsTrusted(workspacePath)) {
            TerminalHelper.WriteLine($"当前工作区未信任: {workspacePath}");
        } else {
            manager.Untrust(workspacePath);
            TerminalHelper.WriteLine($"已移除工作区信任: {workspacePath}");
        }
    }

    private static void ClearTrust(ITrustFolderManager manager) {
        var count = manager.GetAllTrustedFolders().Count;
        if (count == 0) {
            TerminalHelper.WriteLine("当前没有信任目录");
            return;
        }

        manager.ClearAll();
        TerminalHelper.WriteLine($"已清除所有信任目录 ({count} 个)");
    }

    private void ShowTrustUsage() {
        TerminalHelper.WriteLine($"用法: {Usage}");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("  /trust        显示当前工作区信任状态");
        TerminalHelper.WriteLine("  /trust add    信任当前工作区");
        TerminalHelper.WriteLine("  /trust remove 移除当前工作区信任");
        TerminalHelper.WriteLine("  /trust list   列出所有信任目录");
        TerminalHelper.WriteLine("  /trust clear  清除所有信任目录");
    }

    private static void ShowStatus(ITrustFolderManager manager, string workspacePath) {
        var isTrusted = manager.IsTrusted(workspacePath);
        if (isTrusted) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}当前工作区已信任: {workspacePath}{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"当前工作区未信任: {workspacePath}");
            TerminalHelper.WriteLine("使用 /trust add 添加信任");
        }
    }

    private static void ListAll(ITrustFolderManager manager, IFileSystem fs) {
        var folders = manager.GetAllTrustedFolders();
        if (folders.Count == 0) {
            TerminalHelper.WriteLine("暂无信任目录");
            return;
        }

        TerminalHelper.WriteLine($"信任目录 ({folders.Count} 个):");
        TerminalHelper.NewLine();
        foreach (var folder in folders) {
            var exists = fs.DirectoryExists(folder);
            var marker = exists ? " " : " [不存在]";
            TerminalHelper.WriteLine($"  {folder}{marker}");
        }
    }
}