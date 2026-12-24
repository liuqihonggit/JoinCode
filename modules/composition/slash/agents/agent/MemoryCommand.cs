namespace JoinCode.ChatCommands;

/// <summary>
/// /memory 命令 — 编辑和管理记忆文件，支持编辑、打开、添加、搜索、列表、统计、健康检查和清理操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Memory, Description = "编辑记忆文件", Usage = "/memory [list|search|add|edit|open|db|stats|health|cleanup]", Category = ChatCommandCategory.Agent, Aliases = ["mem"], Examples = ["/memory", "/memory search 项目规则"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: list=列出记忆文件(默认), search=搜索记忆, add=添加记忆, edit=编辑指定编号文件, open=打开记忆目录, db=数据库操作, stats=统计, health=健康检查, cleanup=清理", Enum = [MemorySubCommandEnumConstants.List, MemorySubCommandEnumConstants.Search, MemorySubCommandEnumConstants.Add, MemorySubCommandEnumConstants.Edit, MemorySubCommandEnumConstants.Open, MemorySubCommandEnumConstants.Db, MemorySubCommandEnumConstants.Stats, MemorySubCommandEnumConstants.Health, MemorySubCommandEnumConstants.Cleanup])]
public sealed class MemoryCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /memory 命令，根据子命令分派到对应的记忆管理操作
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>

    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        var action = args.Length > 0 ? args[0].ToLowerInvariant() : null;

        if (action is not null && ChatCommandBase.IsHelpFlag(action)) {
            TerminalHelper.WriteLine("用法: /memory [list|search|add|edit|open|db|stats|health|cleanup]");
            TerminalHelper.WriteLine("子命令: list/db 查看列表 · search <关键词> [--type 类型] 搜索 · add <内容> 添加 · stats/health 统计与健康 · cleanup 清理");
            return ChatCommandResult.Continue();
        }
        if (action is not null && args.Length > 1 && ChatCommandBase.IsHelpFlag(args[1])) {
            WriteSubCommandHelp(action);
            return ChatCommandResult.Continue();
        }

        if (action is null) {
            await ListMemoryFilesAsync(context).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        switch (action) {
            case MemorySubCommandEnumConstants.Edit:
            await EditMemoryFileAsync(args, context).ConfigureAwait(false);
            break;
            case MemorySubCommandEnumConstants.Open:
            if (RejectExtraArgs(args, "/memory open")) return ChatCommandResult.Continue();
            await OpenMemoryDirectoryAsync(context, context.GetCommandServices().FileSystem, ChatCommandBase.GetService<IProcessService>(context)).ConfigureAwait(false);
            break;
            case MemorySubCommandEnumConstants.Add:
            await AddMemoryAsync(context, args).ConfigureAwait(false);
            break;
            case MemorySubCommandEnumConstants.Search:
            await SearchMemoryAsync(context, args).ConfigureAwait(false);
            break;
            case MemorySubCommandEnumConstants.List:
            case MemorySubCommandEnumConstants.Db:
            if (args.Length > 2) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[2]}。用法: /memory {action} [类型]{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            await ListMemoriesAsync(context, args).ConfigureAwait(false);
            break;
            case MemorySubCommandEnumConstants.Stats:
            if (RejectExtraArgs(args, "/memory stats")) return ChatCommandResult.Continue();
            await ShowStatsAsync(context).ConfigureAwait(false);
            break;
            case MemorySubCommandEnumConstants.Health:
            if (RejectExtraArgs(args, "/memory health")) return ChatCommandResult.Continue();
            await ShowHealthAsync(context).ConfigureAwait(false);
            break;
            case MemorySubCommandEnumConstants.Cleanup:
            await CleanupAsync(context, args).ConfigureAwait(false);
            break;
            default:
            TerminalHelper.WriteLine($"{TerminalColors.Error}{L.T(StringKey.HostMemoryUnknownAction, action)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryAvailableActions, string.Join(", ", Enum.GetValues<MemorySubCommand>().Select(v => v.ToValue()))));
            break;
        }

        return ChatCommandResult.Continue();
    }

    private static void WriteSubCommandHelp(string action) {
        var usage = action switch {
            MemorySubCommandEnumConstants.Search => "用法: /memory search <关键词> [--type <类型>]",
            MemorySubCommandEnumConstants.Add => "用法: /memory add <内容> [--type <User|Feedback|Project|Reference>] [--tags <标签1,标签2>]",
            MemorySubCommandEnumConstants.Edit => "用法: /memory edit <编号>",
            MemorySubCommandEnumConstants.Open => "用法: /memory open",
            MemorySubCommandEnumConstants.Stats => "用法: /memory stats",
            MemorySubCommandEnumConstants.Health => "用法: /memory health",
            MemorySubCommandEnumConstants.Cleanup => "用法: /memory cleanup [--archive-days N] [--delete-days N]",
            _ => $"用法: /memory {action} [类型]"
        };
        TerminalHelper.WriteLine(usage);
    }

    /// <summary>
    /// 列出记忆文件（交互式选择器）
    /// 对齐 TS: MemoryCommand — Dialog + MemoryFileSelector
    /// </summary>
    private static async Task ListMemoryFilesAsync(ChatCommandContext context) {
        var files = GetMemoryFilePaths(context.GetCommandServices().FileSystem, context);

        // 交互模式：使用 Selector 组件
        // 对齐 TS: MemoryFileSelector — 上下键选择记忆文件+Enter编辑+Esc取消
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var selector = new Selector<(string Label, string Path, string Description, bool Exists)>(
                "记忆文件",
                [.. files],
                f => f.Label + (f.Exists ? "" : "（新建）"),
                f => f.Description,
                enableSearch: false);

            var result = await selector.ShowAsync(context.CancellationToken).ConfigureAwait(false);

            if (result.Cancelled || result.Selected.Equals(default)) {
                TerminalHelper.WriteLine(L.T(StringKey.HostMemoryCancelled));
                return;
            }

            // 选择后打开编辑器
            await EnsureFileExistsAsync(result.Selected.Path, context.GetCommandServices().FileSystem).ConfigureAwait(false);
            await OpenInEditorAsync(result.Selected.Path, ChatCommandBase.GetService<IProcessService>(context)).ConfigureAwait(false);
            return;
        }

        // 非交互模式回退：纯文本列表
        TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Bold}{L.T(StringKey.HostMemoryFilesHeader)}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.NewLine();

        for (var i = 0; i < files.Count; i++) {
            var (label, _, desc, exists) = files[i];
            var existsLabel = exists ? "" : "（新建）";
            var color = exists ? TerminalColors.Success : TerminalColors.Muted;
            TerminalHelper.WriteLine($"  {AnsiStyleEnumConstants.Bold}{i + 1}.{AnsiStyleEnumConstants.Reset} {color}{label}{existsLabel}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"     {TerminalColors.Muted}{desc}{AnsiStyleEnumConstants.Reset}");
        }

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostMemoryEditHint)}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostMemoryDbHint)}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 编辑记忆文件（交互式选择器）
    /// 对齐 TS: MemoryFileSelector — 选择文件后打开编辑器
    /// </summary>
    private static async Task EditMemoryFileAsync(string[] args, ChatCommandContext context) {
        var files = GetMemoryFilePaths(context.GetCommandServices().FileSystem, context);

        // 有明确参数时只接受编号：把任意路径当记忆文件打开会静默创建/编辑错文件
        if (args.Length >= 2) {
            if (args.Length > 2) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /memory edit <编号>{AnsiStyleEnumConstants.Reset}");
                return;
            }

            if (!int.TryParse(args[1], out var index) || index < 1 || index > files.Count) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}无效编号: {args[1]}。可用范围 1-{files.Count}（先运行 /memory 查看列表）{AnsiStyleEnumConstants.Reset}");
                return;
            }

            var file = files[index - 1];
            await EnsureFileExistsAsync(file.Path, context.GetCommandServices().FileSystem).ConfigureAwait(false);
            await OpenInEditorAsync(file.Path, ChatCommandBase.GetService<IProcessService>(context)).ConfigureAwait(false);
            return;
        }

        // 无参数：交互式选择
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var selector = new Selector<(string Label, string Path, string Description, bool Exists)>(
                "选择要编辑的记忆文件",
                [.. files],
                f => f.Label + (f.Exists ? "" : "（新建）"),
                f => f.Description,
                enableSearch: false);

            var result = await selector.ShowAsync(context.CancellationToken).ConfigureAwait(false);

            if (result.Cancelled || result.Selected.Equals(default)) {
                TerminalHelper.WriteLine(L.T(StringKey.HostMemoryCancelled));
                return;
            }

            await EnsureFileExistsAsync(result.Selected.Path, context.GetCommandServices().FileSystem).ConfigureAwait(false);
            await OpenInEditorAsync(result.Selected.Path, ChatCommandBase.GetService<IProcessService>(context)).ConfigureAwait(false);
            return;
        }

        // 非交互模式：没有编号就不猜用户想编辑哪个文件，先展示编号列表
        await ListMemoryFilesAsync(context).ConfigureAwait(false);
    }

    private static async Task OpenMemoryDirectoryAsync(ChatCommandContext context, IFileSystem fs, IProcessService? processService) {
        var memDir = ResolveAutoMemoryDirectory(context);
        DirectoryHelper.EnsureDirectoryExists(fs, memDir);

        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            TerminalHelper.WriteLine($"{TerminalColors.Info}{L.T(StringKey.HostMemoryDirLabel, memDir)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (processService is null)
            throw new InvalidOperationException("IProcessService 未注册");

        try {
            await processService.OpenAsync(memDir).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Success}{L.T(StringKey.HostMemoryDirOpened, memDir)}{AnsiStyleEnumConstants.Reset}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("打开目录", ex);
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryDirPath, memDir));
        }
    }

    private static async Task OpenInEditorAsync(string filePath, IProcessService? processService = null) {
        var editor = Environment.GetEnvironmentVariable("EDITOR")
            ?? Environment.GetEnvironmentVariable("VISUAL")
            ?? "notepad";

        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            TerminalHelper.WriteLine($"{TerminalColors.Info}{L.T(StringKey.HostMemoryOpenEditorHint, editor, filePath)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        try {
            if (processService != null) {
                await processService.OpenAsync(filePath).ConfigureAwait(false);
            } else {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                    FileName = editor,
                    Arguments = filePath,
                    UseShellExecute = true
                });
            }
            TerminalHelper.WriteLine($"{TerminalColors.Success}{L.T(StringKey.HostMemoryOpenedInEditor, filePath)}{AnsiStyleEnumConstants.Reset}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("打开编辑器", ex);
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryFilePath, filePath));
        }
    }

    private static List<(string Label, string Path, string Description, bool Exists)> GetMemoryFilePaths(IFileSystem fs, ChatCommandContext context) {
        var homeDir = AppDataConstants.Paths.JccDirectory;
        var cwd = Environment.CurrentDirectory;
        var files = new List<(string Label, string Path, string Description, bool Exists)>();

        var userRulesPath = Path.Combine(homeDir, AppDataConstants.RulesFolderName, AppDataConstants.ProjectRulesFileName);
        files.Add(("用户记忆", userRulesPath, DisplayPath(userRulesPath), fs.FileExists(userRulesPath)));

        var projectRulesPath = Path.Combine(cwd, AppDataConstants.Paths.ProjectConfigFolderName, AppDataConstants.RulesFolderName, AppDataConstants.ProjectRulesFileName);
        files.Add(("项目记忆", projectRulesPath, DisplayPath(projectRulesPath), fs.FileExists(projectRulesPath)));

        var agentsPath = Path.Combine(cwd, "AGENTS.md");
        files.Add(("项目 AGENTS 规则", agentsPath, DisplayPath(agentsPath), fs.FileExists(agentsPath)));

        var claudePath = Path.Combine(cwd, ClaudeCompatConstants.ProjectRulesFileName);
        files.Add(("项目 CLAUDE 规则", claudePath, DisplayPath(claudePath), fs.FileExists(claudePath)));

        if (JccFeatureFlags.MetaMemoryEnabled && JccFeatureFlags.MemoryWiringEnabled && JccFeatureFlags.MemoryWiringMemoryCommandEnabled) {
            if (JccFeatureFlags.MetaMemoryTopicLayersEnabled) {
                var indexPath = MetaMemoryContract.ResolveIndexPath(cwd);
                files.Add(($"元记忆索引（项目常驻，上限 {MetaMemoryContract.GetMaxChars()} 字符）", indexPath, DisplayPath(indexPath), fs.FileExists(indexPath)));
                var topicDir = MetaMemoryContract.ResolveMemoryDirectory(cwd);
                files.Add(("项目记忆主题目录（按需读取，含索引与主题）", topicDir, DisplayPath(topicDir) + "/", fs.DirectoryExists(topicDir)));
            } else {
                var metaPath = MetaMemoryContract.ResolvePath(cwd);
                files.Add(($"元记忆（项目常驻，上限 {MetaMemoryContract.GetMaxChars()} 字符）", metaPath, DisplayPath(metaPath), fs.FileExists(metaPath)));
            }
        }

        var autoMemDir = ResolveAutoMemoryDirectory(context);
        files.Add(("自动记忆目录", autoMemDir, DisplayPath(autoMemDir) + "/", fs.DirectoryExists(autoMemDir)));

        return files;
    }

    /// <summary>
    /// 解析自动记忆目录 — MemoryWiring 开启时以 IMemoryPaths / MemdirOptions.StoragePath 为唯一真相（默认 ~/.jcc/memdir）；
    /// 关闭时回退旧展示路径 ~/.jcc/memories 便于关→开二值验收。
    /// </summary>
    private static string ResolveAutoMemoryDirectory(ChatCommandContext context) {
        if (JccFeatureFlags.MemoryWiringEnabled && JccFeatureFlags.MemoryWiringMemoryCommandEnabled) {
            return context.Services.GetService<Core.Memdir.IMemoryPaths>()?.GetBaseMemoryDirectory()
                ?? AppDataConstants.Paths.MemdirDirectory;
        }
        return Path.Combine(AppDataConstants.Paths.JccDirectory, "memories");
    }

    /// <summary>把绝对路径显示成人能读的形式：用户目录下用 <c>~</c>，项目内用 <c>./</c>，其余原样（斜杠统一）。</summary>
    private static string DisplayPath(string path) {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cwd = Environment.CurrentDirectory;

        if (path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
            return "~/" + path[(home.Length + 1)..].Replace('\\', '/');
        }
        if (path.StartsWith(cwd + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
            return "./" + path[(cwd.Length + 1)..].Replace('\\', '/');
        }
        return path.Replace('\\', '/');
    }

    private static async Task EnsureFileExistsAsync(string path, IFileSystem fs) {
        var dir = Path.GetDirectoryName(path);
        if (dir is not null && !fs.DirectoryExists(dir))
            DirectoryHelper.EnsureDirectoryExists(fs, dir);
        if (!fs.FileExists(path))
            await fs.WriteAllText(path, "").ConfigureAwait(false);
    }

    /// <summary>
    /// 添加记忆 — 解析 --type/--tags 选项后查重，再落库
    /// </summary>
    /// <summary>
    /// 解析 /memory add 的内容与选项 — 非法选项必须显式报错，不能静默按默认值落库。
    /// </summary>
    /// <param name="args">完整参数（含 add）</param>
    /// <param name="content">解析出的记忆内容</param>
    /// <param name="type">记忆类型</param>
    /// <param name="tags">标签</param>
    /// <param name="error">解析失败时的用户提示</param>
    /// <returns>解析成功返回 true</returns>
    private static bool TryParseAddArguments(string[] args, out string content, out MemoryType type, out List<string> tags, out string? error) {
        type = MemoryType.User;
        tags = [];
        error = null;
        var contentParts = new List<string>();

        for (var i = 1; i < args.Length; i++) {
            switch (args[i]) {
                case "--type":
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                    content = string.Empty;
                    error = "选项 --type 缺少取值。用法: /memory add <内容> [--type <User|Feedback|Project|Reference>] [--tags <标签1,标签2>]";
                    return false;
                }
                var typeValue = ChatCommandBase.Unquote(args[++i]);
                var parsedType = MemoryTypeExtensions.FromValue(typeValue);
                if (parsedType is null) {
                    content = string.Empty;
                    error = $"不支持的类型: {typeValue}。支持: User, Feedback, Project, Reference";
                    return false;
                }
                type = parsedType.Value;
                break;
                case "--tags":
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                    content = string.Empty;
                    error = "选项 --tags 缺少取值。用法: /memory add <内容> [--type <类型>] [--tags <标签1,标签2>]";
                    return false;
                }
                tags = ChatCommandBase.Unquote(args[++i]).Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
                if (tags.Count == 0) {
                    content = string.Empty;
                    error = "选项 --tags 至少需要一个标签（格式: 标签1,标签2）";
                    return false;
                }
                break;
                default:
                if (args[i].StartsWith("--", StringComparison.Ordinal)) {
                    content = string.Empty;
                    error = $"未知选项: {args[i]}。用法: /memory add <内容> [--type <类型>] [--tags <标签1,标签2>]";
                    return false;
                }
                contentParts.Add(args[i]);
                break;
            }
        }

        content = ChatCommandBase.Unquote(string.Join(" ", contentParts).Trim());
        return true;
    }

    private static async Task AddMemoryAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{L.T(StringKey.HostMemoryAddUsage)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var memService = context.GetCommandServices().MemoryManagementService;
        if (memService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostMemoryServiceUnavailable)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (!TryParseAddArguments(args, out var content, out var type, out var tags, out var error)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{error}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (string.IsNullOrWhiteSpace(content)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{L.T(StringKey.HostMemoryContentEmpty)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var scanResult = await memService.ScanMemoriesAsync(content, type.GetName(), limit: 1, ct: context.CancellationToken).ConfigureAwait(false);
        if (scanResult.RelevantMemories.Count > 0 && scanResult.RelevantMemories[0].RelevanceScore > 5.0) {
            var existing = scanResult.RelevantMemories[0];
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostMemorySimilarFound, existing.Memory.Id)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"  {existing.Memory.Content}");
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryScoreLabel, existing.RelevanceScore));
            return;
        }

        try {
            var memoryId = await memService.AddMemoryAsync(content, type, tags: tags.Count > 0 ? tags : null, ct: context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Success}{L.T(StringKey.HostMemoryAdded, memoryId)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryTypeLabel, type.GetName()));
            if (tags.Count > 0)
                TerminalHelper.WriteLine(L.T(StringKey.HostMemoryTagsLabel, string.Join(", ", tags)));
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryContentLabel, content));
        } catch (Exception ex) {
            ChatCommandBase.HandleError("添加记忆", ex);
        }
    }

    private static async Task SearchMemoryAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{L.T(StringKey.HostMemorySearchUsage)}{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (ChatCommandBase.IsHelpFlag(ChatCommandBase.Unquote(args[1]))) {
            TerminalHelper.WriteLine("用法: /memory search <关键词> [--type <类型>]");
            TerminalHelper.WriteLine("示例: /memory search 项目规则；/memory search 偏好 --type Feedback");
            return;
        }

        var memService = context.GetCommandServices().MemoryManagementService;
        if (memService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostMemoryServiceUnavailable)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var query = ChatCommandBase.Unquote(args[1]);
        if (!TryParseSearchOptions(args, out var category)) {
            return;
        }

        TerminalHelper.WriteLine(L.T(StringKey.HostMemorySearchHeader, query));

        var result = await memService.ScanMemoriesAsync(query, category, limit: 10, ct: context.CancellationToken).ConfigureAwait(false);

        if (result.RelevantMemories.Count == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostMemoryNoResults)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        foreach (var scored in result.RelevantMemories) {
            var m = scored.Memory;
            TerminalHelper.WriteLine($"[{m.Id}] [{m.Type.GetName()}] {L.T(StringKey.HostMemoryScoreLabel, scored.RelevanceScore)}");
            TerminalHelper.WriteLine($"  {m.Content}");
            if (m.Tags.Count > 0)
                TerminalHelper.WriteLine(L.T(StringKey.HostMemoryTagsLabel, string.Join(", ", m.Tags)));
            if (scored.MatchReason is not null)
                TerminalHelper.WriteLine(L.T(StringKey.HostMemoryMatchReasonLabel, scored.MatchReason));
            TerminalHelper.NewLine();
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostMemoryFoundRelated, result.RelevantMemories.Count)}{AnsiStyleEnumConstants.Reset}");
    }

    private static bool TryParseSearchOptions(string[] args, out string? category) {
        category = null;
        for (var i = 2; i < args.Length; i++) {
            switch (args[i]) {
                case "--type":
                if (i + 1 >= args.Length) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --type 缺少取值。用法: /memory search <关键词> [--type <类型>]{AnsiStyleEnumConstants.Reset}");
                    return false;
                }
                var parsedType = MemoryTypeExtensions.FromValue(args[++i]);
                if (parsedType is null) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}不支持的类型: {args[i]}。支持: User, Feedback, Project, Reference{AnsiStyleEnumConstants.Reset}");
                    return false;
                }
                category = parsedType.Value.GetName();
                break;
                default:
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[i]}。用法: /memory search <关键词> [--type <类型>]{AnsiStyleEnumConstants.Reset}");
                return false;
            }
        }
        return true;
    }

    private static async Task ListMemoriesAsync(ChatCommandContext context, string[] args) {
        var memService = context.GetCommandServices().MemoryManagementService;
        if (memService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostMemoryServiceUnavailable)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var category = args.Length > 1 ? args[1] : null;
        TerminalHelper.WriteLine(category is not null ? L.T(StringKey.HostMemoryCategoryHeader, category) : L.T(StringKey.HostMemoryDbHeader));
        TerminalHelper.NewLine();

        var result = await memService.ScanMemoriesAsync("*", category, limit: 20, ct: context.CancellationToken).ConfigureAwait(false);

        if (result.RelevantMemories.Count == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostMemoryNoMemories)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        foreach (var scored in result.RelevantMemories) {
            var m = scored.Memory;
            TerminalHelper.WriteLine($"[{m.Id}] [{m.Type.GetName()}] {m.CreatedAt:yyyy-MM-dd}");
            TerminalHelper.WriteLine($"  {m.Content}");
            if (m.Tags.Count > 0)
                TerminalHelper.WriteLine(L.T(StringKey.HostMemoryTagsLabel, string.Join(", ", m.Tags)));
            TerminalHelper.NewLine();
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostMemoryTotal, result.TotalMemories)}{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task ShowStatsAsync(ChatCommandContext context) {
        var memService = context.GetCommandServices().MemoryManagementService;
        if (memService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostMemoryServiceUnavailable)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryStatsHeader) + "\n");

        var health = await memService.GetHealthReportAsync(context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryTotalCount, health.TotalMemories));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryHealthyCount, health.HealthyMemories));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryNeedsAttention, health.NeedsAttention));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemorySuggestArchive, health.ShouldArchive));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemorySuggestDelete, health.ShouldDelete));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryAvgHealth, health.AverageHealthScore));

        if (health.AgeDistribution.Count > 0) {
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryAgeDistHeader));
            foreach (var (range, count) in health.AgeDistribution) {
                TerminalHelper.WriteLine($"  {range}: {count}");
            }
        }
    }

    private static async Task ShowHealthAsync(ChatCommandContext context) {
        var memService = context.GetCommandServices().MemoryManagementService;
        if (memService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostMemoryServiceUnavailable)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryHealthReportHeader) + "\n");

        var health = await memService.GetHealthReportAsync(context.CancellationToken).ConfigureAwait(false);
        var ageInfos = await memService.GetMemoryAgeInfoAsync(context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryTotalCount, health.TotalMemories));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryHealthScore, health.AverageHealthScore));

        var healthBar = new string('█', (int)(health.AverageHealthScore / 5)) + new string('░', 20 - (int)(health.AverageHealthScore / 5));
        var barColor = health.AverageHealthScore >= 70 ? TerminalColors.Success
            : health.AverageHealthScore >= 40 ? TerminalColors.Warning
            : TerminalColors.Error;
        TerminalHelper.WriteLine($"[{barColor}{healthBar}{AnsiStyleEnumConstants.Reset}]");

        if (health.ShouldArchive > 0 || health.ShouldDelete > 0) {
            TerminalHelper.WriteLine($"\n{TerminalColors.Warning}{L.T(StringKey.HostMemorySuggestions)}{AnsiStyleEnumConstants.Reset}");
            if (health.ShouldArchive > 0)
                TerminalHelper.WriteLine(L.T(StringKey.HostMemorySuggestArchiveMsg, health.ShouldArchive));
            if (health.ShouldDelete > 0)
                TerminalHelper.WriteLine(L.T(StringKey.HostMemorySuggestDeleteMsg, health.ShouldDelete));
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryCleanupHint));
        }

        if (ageInfos.Count > 0) {
            TerminalHelper.WriteLine(L.T(StringKey.HostMemoryMostActiveHeader));
            foreach (var info in ageInfos.OrderByDescending(a => a.AccessCount).Take(5)) {
                TerminalHelper.WriteLine(L.T(StringKey.HostMemoryActiveInfo, info.MemoryId, info.AccessCount, info.HealthScore));
            }
        }
    }

    private static bool RejectExtraArgs(string[] args, string usage) {
        if (args.Length <= 1) return false;
        TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}。用法: {usage}{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    private static async Task CleanupAsync(ChatCommandContext context, string[] args) {
        var memService = context.GetCommandServices().MemoryManagementService;
        if (memService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostMemoryServiceUnavailable)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        int? archiveDays = null;
        int? deleteDays = null;

        for (var i = 1; i < args.Length; i++) {
            var option = args[i];
            if (option is not ("--archive-days" or "--delete-days")) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {option}。用法: /memory cleanup [--archive-days N] [--delete-days N]{AnsiStyleEnumConstants.Reset}");
                return;
            }

            if (i + 1 >= args.Length) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}{option} 缺少天数。用法: /memory cleanup [--archive-days N] [--delete-days N]{AnsiStyleEnumConstants.Reset}");
                return;
            }

            if (!int.TryParse(args[++i], out var days) || days <= 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}{option} 需要一个正整数天数（实际: {args[i]}）{AnsiStyleEnumConstants.Reset}");
                return;
            }

            if (option == "--archive-days") archiveDays = days;
            else deleteDays = days;
        }

        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryCleaning));

        var result = await memService.CleanupOldMemoriesAsync(archiveDays, deleteDays, context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine($"{TerminalColors.Success}{L.T(StringKey.HostMemoryCleanupDone)}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryChecked, result.CheckedCount));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryArchived, result.ArchivedCount));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryDeleted, result.DeletedCount));
        TerminalHelper.WriteLine(L.T(StringKey.HostMemoryRetained, result.RetainedCount));
    }
}