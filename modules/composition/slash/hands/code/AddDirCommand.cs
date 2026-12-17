
namespace JoinCode.ChatCommands;

/// <summary>
/// /add-dir 命令 — 添加额外的工作目录到当前会话工作区
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.AddDir, Description = "添加额外的工作目录", Usage = "/add-dir <path> [--remember]", Category = ChatCommandCategory.Code, ArgumentHint = "<path> [--remember]", IsAvailableWithoutLogin = true)]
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

        if (string.IsNullOrEmpty(args) || ChatCommandBase.IsHelpFlag(args)) {
            ShowCurrentDirectories(context);
            return ChatCommandResult.Continue();
        }

        var remember = false;
        var pathPart = args;
        if (args.EndsWith(" --remember", StringComparison.OrdinalIgnoreCase)) {
            remember = true;
            pathPart = args[..^11].Trim();
        }
        // 带空格路径通常会被引号包住；引号留在路径里会让 DirectoryExists 必然失败
        pathPart = ChatCommandBase.Unquote(pathPart);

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
            await ReportAddedDirectoryAsync(context, fullPath, remember).ConfigureAwait(false);
        } else {
            TerminalHelper.WriteLine($"目录已存在: {fullPath}");
        }

        ShowCurrentDirectories(context);
        return ChatCommandResult.Continue();
    }

    private static async Task ReportAddedDirectoryAsync(ChatCommandContext context, string fullPath, bool remember) {
        if (remember) {
            var saved = await PersistDirectoryAsync(context, fullPath).ConfigureAwait(false);
            TerminalHelper.WriteLine(saved
                ? $"已添加工作目录: {fullPath} (已保存到本地设置)"
                : $"{TerminalColors.Error}已添加工作目录: {fullPath}（本次生效，但保存设置失败）{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"已添加工作目录: {fullPath} (仅本次会话)");
        }

        TerminalHelper.WriteLine("使用 /permissions workspace 管理工作区目录");
    }

    private static void TrustDirectory(ChatCommandContext context, string fullPath) {
        var trustManager = ChatCommandBase.GetService<ITrustFolderManager>(context, typeof(ITrustFolderManager));
        if (trustManager is null) return;

        if (!trustManager.IsTrusted(fullPath)) {
            trustManager.Trust(fullPath);
        }
    }

    /// <summary>
    /// 持久化额外目录到 <c>current.permissions.additionalDirectories</c>（字符串数组）。
    /// <para>不能走 IConfigurationService：它只写标量，旧实现把分号串写进一个未注册的键，
    /// 写入回读恒为空 → <c>--remember</c> 永远报「保存设置失败」。数组字段必须直接定点改 JSON 树。</para>
    /// </summary>
    /// <returns>写入成功（含已存在）返回 true；异常返回 false。</returns>
    private static async Task<bool> PersistDirectoryAsync(ChatCommandContext context, string fullPath, ILogger? logger = null) {
        var fs = context.GetCommandServices().FileSystem;
        var settingsPath = AppDataConstants.Paths.SettingsFilePath;

        try {
            await fs.EditFileAsync<bool>(settingsPath, (bytes, _) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                var root = JsonNode.Parse(ConfigTextFormat.ToJson(settingsPath, content)) as JsonObject ?? new JsonObject();
                var current = root["current"] as JsonObject ?? new JsonObject();
                root["current"] = current;
                var permissions = current["permissions"] as JsonObject ?? new JsonObject();
                current["permissions"] = permissions;
                var dirs = permissions["additionalDirectories"] as JsonArray ?? new JsonArray();
                permissions["additionalDirectories"] = dirs;

                if (!ContainsDirectory(dirs, fullPath)) {
                    // 显式转 JsonNode 以选中 Add(JsonNode?) 非泛型重载：
                    // Add<T>(T) 带 RequiresUnreferencedCode/RequiresDynamicCode，AOT 下不可用。
                    dirs.Add((JsonNode?)fullPath);
                }

                var output = ConfigTextFormat.FromJson(settingsPath, root.ToJsonString());
                return Task.FromResult(new EditFileTransformResult<bool>(
                    FileEncodingDetector.EncodeString(output, encoding), true));
            }, context.CancellationToken).ConfigureAwait(false);
            return true;
        } catch (FileNotFoundException) {
            var root = new JsonObject {
                ["current"] = new JsonObject {
                    ["permissions"] = new JsonObject {
                        ["additionalDirectories"] = new JsonArray(fullPath),
                    },
                },
            };
            var settingsDir = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrEmpty(settingsDir)) {
                fs.CreateDirectory(settingsDir);
            }
            var output = ConfigTextFormat.FromJson(settingsPath, root.ToJsonString());
            await fs.WriteAllTextAsync(settingsPath, output, context.CancellationToken).ConfigureAwait(false);
            return true;
        } catch (Exception ex) {
            // 持久化失败不影响本次会话生效，但调用方必须按失败告知
            logger?.LogWarning(ex, "持久化目录设置失败");
            return false;
        }
    }

    private static bool ContainsDirectory(JsonArray dirs, string fullPath) {
        foreach (var node in dirs) {
            if (node is JsonValue value && value.TryGetValue<string>(out var existing)
                && string.Equals(existing, fullPath, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }
        return false;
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