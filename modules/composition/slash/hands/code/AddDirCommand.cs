
namespace JoinCode.ChatCommands;

/// <summary>
/// /add-dir 命令 — 添加额外的工作目录到当前会话工作区
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.AddDir, Description = "添加额外的工作目录", Usage = "/add-dir <path> [--remember]", Category = ChatCommandCategory.Code, ArgumentHint = "<path> [--remember]")]
[ChatCommandArg("path", Type = "string", Description = "要添加的工作目录路径", Required = true)]
[ChatCommandArg("remember", Type = "boolean", Description = "是否记住此目录供后续会话使用", Default = "false")]
public sealed class AddDirCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /add-dir 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);

        if (string.IsNullOrEmpty(args)) {
            ShowCurrentDirectories(context);
            return ChatCommandResult.Continue();
        }

        var remember = false;
        var pathPart = args;
        if (args.EndsWith(" --remember", StringComparison.OrdinalIgnoreCase)) {
            remember = true;
            pathPart = args[..^11].Trim();
        }

        var fs = context.GetCommandServices().FileSystem;
        if (!fs.DirectoryExists(pathPart)) {
            // 文件也存在时不能报「目录不存在」：用户看到的是自己明明有的路径
            TerminalHelper.WriteLine(fs.FileExists(pathPart) ? $"路径不是目录: {pathPart}" : $"目录不存在: {pathPart}");
            return ChatCommandResult.Continue();
        }

        var fullPath = Path.GetFullPath(pathPart);
        if (string.Equals(
                Path.TrimEndingDirectorySeparator(fullPath),
                Path.TrimEndingDirectorySeparator(fs.GetCurrentDirectory()),
                StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"当前目录已在工作区中: {fullPath}");
            return ChatCommandResult.Continue();
        }

        var workspaceService = context.GetCommandServices().WorkspaceService;
        if (workspaceService is null) {
            if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine("工作区服务未初始化");
            }
            return ChatCommandResult.Continue();
        }

        var added = workspaceService.AddDirectory(fullPath);

        if (added) {
            TrustDirectory(context, fullPath);

            if (remember) {
                var saved = await PersistDirectoryAsync(context, fullPath).ConfigureAwait(false);
                TerminalHelper.WriteLine(saved
                    ? $"已添加工作目录: {fullPath} (已保存到本地设置)"
                    : $"{TerminalColors.Error}已添加工作目录: {fullPath}（本次生效，但保存设置失败）{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine($"已添加工作目录: {fullPath} (仅本次会话)");
            }

            TerminalHelper.WriteLine("使用 /permissions workspace 管理工作区目录");
        } else {
            TerminalHelper.WriteLine($"目录已存在: {fullPath}");
        }

        ShowCurrentDirectories(context);
        return ChatCommandResult.Continue();
    }

    private static void TrustDirectory(ChatCommandContext context, string fullPath) {
        var trustManager = ChatCommandBase.GetService<ITrustFolderManager>(context, typeof(ITrustFolderManager));
        if (trustManager is null) return;

        if (!trustManager.IsTrusted(fullPath)) {
            trustManager.Trust(fullPath);
        }
    }

    /// <summary>持久化额外目录；返回是否真的写盘成功（无变更视为成功）。</summary>
    private static async Task<bool> PersistDirectoryAsync(ChatCommandContext context, string fullPath, ILogger? logger = null) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) return false;

        try {
            var existing = await configService.GetAsync("permissions.additionalDirectories",
                context.CancellationToken).ConfigureAwait(false);
            var dirs = string.IsNullOrEmpty(existing) ? [] : existing.Split(';', StringSplitOptions.RemoveEmptyEntries);
            var dirSet = new HashSet<string>(dirs, StringComparer.OrdinalIgnoreCase);
            if (dirSet.Contains(fullPath)) return true;
            dirs = [.. dirs, fullPath];
            return await configService.SetAsync("permissions.additionalDirectories",
                string.Join(";", dirs), context.CancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            // 持久化失败不影响本次会话生效，但调用方必须按失败告知
            logger?.LogWarning(ex, "持久化目录设置失败");
            return false;
        }
    }

    private static void ShowCurrentDirectories(ChatCommandContext context) {
        var workspaceService = context.GetCommandServices().WorkspaceService;
        if (workspaceService is null) {
            // 服务缺失（如非 TUI 宿主）时也必须给用户可执行的信息，而不是一行空白
            TerminalHelper.WriteLine("工作区服务不可用。用法: /add-dir <path> [--remember]");
            return;
        }

        var dirs = workspaceService.GetAdditionalDirectories();
        if (dirs.Any()) {
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine("当前额外工作目录:");
            foreach (var dir in dirs) {
                TerminalHelper.WriteLine($"  {dir}");
            }
            return;
        }

        TerminalHelper.WriteLine("当前没有额外工作目录");
        TerminalHelper.WriteLine("用法: /add-dir <path> [--remember]");
    }
}