
namespace JoinCode.ChatCommands;

/// <summary>
/// /plugin 命令 — 对齐 TS plugin.tsx
/// TS 使用 React 交互式界面（Discover/Marketplace/Manage/Trust/Validate）
/// 对齐内容：list+install+uninstall+enable+disable 核心操作
/// 架构差异：TS 有 discover/marketplace/validate/trust-warning 交互式 UI，C# 为命令行操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Plugin, Description = "管理插件", Usage = "/plugin [list|install|enable|disable|uninstall|reload|validate] [name]", Category = ChatCommandCategory.Tools, Aliases = ["plugins", "marketplace"], ArgumentHint = "[list|install|enable|disable|uninstall|reload|validate]", Examples = ["/plugin list", "/plugin disable McpInit", "/plugin enable McpInit", "/plugin reload"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "插件操作: list=查看插件与启用状态(默认), install=安装外部插件, enable=启用插件, disable=禁用插件, uninstall=卸载已加载插件, reload=热重载外部插件(缺省重载全部), validate=校验 plugin.yaml 清单", Enum = new[] { "list", "install", "enable", "disable", "uninstall", "reload", "validate" })]
[ChatCommandArg("name", Type = "string", Description = "插件名称（install 时为可执行文件路径，或 git 地址 / owner/repo 简写 / URL）")]
public sealed class PluginCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /plugin 命令，管理插件列表/安装/卸载/启用/禁用
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(args)) return ShowUsage();

        var pluginManager = context.GetCommandServices().PluginManager;

        if (string.IsNullOrEmpty(args)) {
            return await ListPluginsAsync(pluginManager, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "list", out var listArgs)) {
            return await HandleListSubCommandAsync(pluginManager, listArgs, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "install", out var rawTarget)) {
            return await HandleInstallSubCommandAsync(pluginManager, rawTarget, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "uninstall", out var uninstallTarget)) {
            uninstallTarget = ChatCommandBase.Unquote(uninstallTarget);
            if (string.IsNullOrEmpty(uninstallTarget) || ChatCommandBase.IsHelpFlag(uninstallTarget)) {
                TerminalHelper.WriteLine("用法: /plugin uninstall <name>");
                return ChatCommandResult.Continue();
            }
            return await UnloadPluginAsync(pluginManager, uninstallTarget).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "enable", out var enableTarget)) {
            enableTarget = ChatCommandBase.Unquote(enableTarget);
            if (string.IsNullOrEmpty(enableTarget) || ChatCommandBase.IsHelpFlag(enableTarget)) {
                TerminalHelper.WriteLine("用法: /plugin enable <name>");
                return ChatCommandResult.Continue();
            }
            return await TogglePluginAsync(pluginManager, enableTarget, enable: true, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "disable", out var disableTarget)) {
            disableTarget = ChatCommandBase.Unquote(disableTarget);
            if (string.IsNullOrEmpty(disableTarget) || ChatCommandBase.IsHelpFlag(disableTarget)) {
                TerminalHelper.WriteLine("用法: /plugin disable <name>");
                return ChatCommandResult.Continue();
            }
            return await TogglePluginAsync(pluginManager, disableTarget, enable: false, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "validate", out var validateTarget)) {
            return await ValidatePluginAsync(validateTarget, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "reload", out var reloadTarget)) {
            return await HandleReloadSubCommandAsync(pluginManager, reloadTarget, context).ConfigureAwait(false);
        }

        TerminalHelper.WriteLine($"未知操作: {args}");
        TerminalHelper.WriteLine("支持: list, install, enable, disable, uninstall, reload, validate");
        return ChatCommandResult.Continue();
    }

    /// <summary>/plugin reload [name]（TASK413 — 对齐 Kimi Code 2.12 /plugins reload）：热重载外部进程插件 —
    /// 按原可执行路径卸载后重新加载；无参重载全部已加载的外部插件。工作流/原生插件随进程加载，不支持热重载。
    /// 别名 plugins 由属性 Aliases 覆盖，故 /plugins reload 同入口。</summary>
    private static async Task<ChatCommandResult> HandleReloadSubCommandAsync(
        IPluginManager? pluginManager, string rawTarget, ChatCommandContext context) {
        if (pluginManager is null) {
            TerminalHelper.WriteLine("插件管理器未初始化");
            return ChatCommandResult.Continue();
        }

        var target = ChatCommandBase.Unquote(rawTarget).Trim();
        if (target.Length > 0 && ChatCommandBase.IsHelpFlag(target)) {
            TerminalHelper.WriteLine("用法: /plugin reload [name]");
            return ChatCommandResult.Continue();
        }

        if (target.Length > 0) {
            await ReloadExternalPluginAsync(pluginManager, target, context).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        var externals = pluginManager.LoadedExternalPluginNames
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (externals.Count == 0) {
            TerminalHelper.WriteLine("当前没有已加载的外部插件可重载（工作流/原生插件随进程加载，需重启生效）");
            return ChatCommandResult.Continue();
        }

        var succeeded = 0;
        foreach (var name in externals) {
            if (await ReloadExternalPluginAsync(pluginManager, name, context).ConfigureAwait(false)) {
                succeeded++;
            }
        }
        TerminalHelper.WriteLine($"{TerminalColors.Success}外部插件重载完成: {succeeded}/{externals.Count}{AnsiStyleEnumConstants.Reset}");
        return ChatCommandResult.Continue();
    }

    /// <summary>重载单个外部插件 — 取已加载宿主 ExePath → 卸载 → 以同名同路径重新加载；非外部/未加载给出诱导提示。</summary>
    private static async Task<bool> ReloadExternalPluginAsync(
        IPluginManager pluginManager, string name, ChatCommandContext context) {
        if (pluginManager.GetExternalPlugin(name) is null) {
            TerminalHelper.WriteLine(pluginManager.IsPluginLoaded(name)
                ? $"插件 '{name}' 不是外部插件（工作流/原生插件随进程加载，不支持热重载，请重启 jcc）"
                : $"插件 '{name}' 未加载 — 使用 /plugin list 查看当前已加载的插件");
            return false;
        }

        var exePath = pluginManager.GetExternalPlugin(name)?.ExePath.Value;
        if (string.IsNullOrWhiteSpace(exePath)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}重载插件失败: {name}（缺少可执行文件路径）{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        try {
            var unload = await pluginManager.UnloadPluginAsync(name, context.CancellationToken).ConfigureAwait(false);
            if (!unload.IsSuccess) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}重载插件失败: {name} - 卸载失败: {unload.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
                return false;
            }

            await pluginManager.LoadExternalPluginAsync(exePath, name, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Success}已重载插件: {name}{AnsiStyleEnumConstants.Reset}");
            return true;
        } catch (Exception ex) {
            ChatCommandBase.HandleError("重载插件", ex);
            return false;
        }
    }

    private static async Task<ChatCommandResult> HandleListSubCommandAsync(
        IPluginManager? pluginManager, string listArgs, ChatCommandContext context) {
        if (!string.IsNullOrEmpty(listArgs)) {
            if (ChatCommandBase.IsHelpFlag(listArgs)) {
                TerminalHelper.WriteLine("用法: /plugin list");
                return ChatCommandResult.Continue();
            }
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {listArgs}。用法: /plugin list{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        return await ListPluginsAsync(pluginManager, context).ConfigureAwait(false);
    }

    private ChatCommandResult ShowUsage() {
        TerminalHelper.WriteLine($"用法: {Usage}");
        TerminalHelper.WriteLine("支持: list, install <exe-path|git地址|owner/repo|URL>, enable <name>, disable <name>, uninstall <name>, reload [name], validate <name|path>");
        return ChatCommandResult.Continue();
    }

    /// <summary>校验 plugin.yaml 清单（对齐 Claude Code plugin validate）：错误 = 加载必失败，警告 = 字段缺失或悬空。</summary>
    private static async Task<ChatCommandResult> ValidatePluginAsync(string rawTarget, ChatCommandContext context) {
        if (!JccFeatureFlags.PluginManifestToolsEnabled || !JccFeatureFlags.PluginValidateEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}/plugin validate 未开启：设置 JCC_PLUGIN_VALIDATE=1 后重试。{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var target = ChatCommandBase.Unquote(rawTarget).Trim();
        if (target.Length == 0 || ChatCommandBase.IsHelpFlag(target)) {
            TerminalHelper.WriteLine("用法: /plugin validate <name|path>");
            return ChatCommandResult.Continue();
        }

        var fs = context.GetCommandServices().FileSystem;
        var pluginsDir = ResolvePluginsDirectory();
        var pluginHome = target.Contains('/') || target.Contains('\\') || target.Contains(':')
            ? target
            : System.IO.Path.Combine(pluginsDir, target);
        var siblings = CollectSiblingNames(fs, pluginsDir);
        var issues = await PluginManifestValidator.ValidateAsync(fs, pluginHome, siblings, JccFeatureFlags.PluginOptionalDepsEnabled).ConfigureAwait(false);

        TerminalHelper.WriteLine($"校验插件: {pluginHome}");
        foreach (var issue in issues)
            TerminalHelper.WriteLine($"  [{(issue.IsError ? "错误" : "警告")}] {issue.Text}");
        var errors = issues.Count(static i => i.IsError);
        var warnings = issues.Count - errors;
        TerminalHelper.WriteLine(issues.Count == 0
            ? $"{TerminalColors.Success}结果: 校验通过（0 个问题）{AnsiStyleEnumConstants.Reset}"
            : $"{TerminalColors.Warning}结果: {issues.Count} 个问题（{errors} 错误 / {warnings} 警告）{AnsiStyleEnumConstants.Reset}");
        return ChatCommandResult.Continue();
    }

    /// <summary>同级插件目录名（用于 optional-dependencies 悬空检查）。</summary>
    private static List<string> CollectSiblingNames(IFileSystem fs, string pluginsHome) {
        var names = new List<string>();
        try {
            if (!fs.DirectoryExists(pluginsHome))
                return names;
            foreach (var dir in fs.GetDirectories(pluginsHome, "*", SearchOption.TopDirectoryOnly))
                names.Add(System.IO.Path.GetFileName(dir));
        } catch (Exception ex) {
            Diag.WriteLine($"[PLUGIN] 读取插件目录失败: {ex.Message}");
        }
        return names;
    }

    private static async Task<ChatCommandResult> HandleInstallSubCommandAsync(IPluginManager? pluginManager, string rawTarget, ChatCommandContext context) {
        // 含空格路径用户会加引号，不剥掉引号会按带引号的字面路径报“不存在”
        var path = ChatCommandBase.Unquote(rawTarget);
        if (string.IsNullOrEmpty(path) || ChatCommandBase.IsHelpFlag(path)) {
            TerminalHelper.WriteLine("用法: /plugin install <exe-path|git地址|owner/repo|URL>");
            TerminalHelper.WriteLine("示例: /plugin install ./tool.exe  |  /plugin install owner/repo  |  /plugin install git@github.com:owner/repo.git");
            return ChatCommandResult.Continue();
        }
        // 本地存在的文件优先按 exe 安装；否则在开关开启时把 git 地址 / owner/repo 简写 / URL 克隆进插件目录
        if (!context.GetCommandServices().FileSystem.FileExists(path)
            && JccFeatureFlags.PluginGitInstallEnabled
            && JccFeatureFlags.PluginGitInstallCloneEnabled
            && PluginInstallSource.TryParseGit(path, out var cloneTarget, out var repoName))
            return await InstallPluginFromGitAsync(cloneTarget, repoName, context).ConfigureAwait(false);
        return await InstallPluginAsync(pluginManager, path, context).ConfigureAwait(false);
    }

    private static async Task<ChatCommandResult> ListPluginsAsync(IPluginManager? pluginManager, ChatCommandContext context) {
        if (pluginManager is null) {
            TerminalHelper.WriteLine("插件管理器未初始化");
            return ChatCommandResult.Continue();
        }

        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        List<string> disabled;
        try {
            disabled = await ReadDisabledPluginsAsync(configService, context.CancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            Diag.WriteLine($"[PLUGIN] 读取 disabledPlugins 失败: {ex.Message}");
            disabled = [];
        }
        var allPlugins = CollectPluginEntries(pluginManager, disabled);

        if (allPlugins.Count == 0) {
            TerminalHelper.WriteLine("  当前无已加载的插件");
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine("使用 /plugin install <exe-path> 安装插件");
            return ChatCommandResult.Continue();
        }

        // 插件名来自字典枚举，顺序每次启动都可能不同；列成稳定顺序才好对比
        allPlugins = [.. allPlugins
            .OrderBy(p => p.Type, StringComparer.Ordinal)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];

        await DisplayPluginListAsync(allPlugins).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static List<(string Name, string Type, string Status)> CollectPluginEntries(
        IPluginManager pluginManager,
        IReadOnlyList<string> disabled) {
        var disabledSet = new HashSet<string>(disabled, StringComparer.OrdinalIgnoreCase);
        var loadedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allPlugins = new List<(string Name, string Type, string Status)>();

        foreach (var name in pluginManager.LoadedWorkflowPluginNames) {
            loadedNames.Add(name);
            allPlugins.Add((name, "工作流", disabledSet.Contains(name) ? "已加载（已禁用，重启后生效）" : "已加载"));
        }

        foreach (var name in pluginManager.LoadedExternalPluginNames) {
            loadedNames.Add(name);
            allPlugins.Add((name, "外部", disabledSet.Contains(name) ? "已加载（已禁用，重启后生效）" : "已加载"));
        }

        // 禁用后重启生效的插件不会进入已加载集合；显式列出，避免用户以为配置丢了
        foreach (var name in disabled) {
            if (!loadedNames.Contains(name)) {
                allPlugins.Add((name, "插件", "已禁用（重启后生效）"));
            }
        }
        return allPlugins;
    }

    private static async Task DisplayPluginListAsync(List<(string Name, string Type, string Status)> allPlugins) {
        // 交互模式：PaginatedList
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var list = new PaginatedList<(string Name, string Type, string Status)>(
                "插件列表",
                allPlugins.ToArray(),
                p => $"  {p.Name} ({p.Type}) — {p.Status}",
                pageSize: 10);

            await list.ShowAsync(CancellationToken.None).ConfigureAwait(false);
            return;
        }

        // 非交互模式：纯文本
        TerminalHelper.WriteLine("插件列表:");
        TerminalHelper.NewLine();
        foreach (var p in allPlugins) {
            TerminalHelper.WriteLine($"  {p.Name} ({p.Type}) — {p.Status}");
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("使用 /plugin install <exe-path> 安装插件");
    }

    /// <summary>读取 plugins.disabledPlugins（字符串数组；配置缺失返回空集合，解析/读取异常向上抛由调用方决定降级）。</summary>
    private static async Task<List<string>> ReadDisabledPluginsAsync(IConfigurationService? configService, CancellationToken ct) {
        if (configService is null) return [];
        var disabledJson = await configService.GetAsync("plugins.disabledPlugins", ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(disabledJson)
            ? []
            : RelaxedJsonSerializer.Deserialize(disabledJson, CliJsonContext.Default.ListString) ?? [];
    }

    private static async Task<ChatCommandResult> InstallPluginAsync(IPluginManager? pluginManager, string exePath, ChatCommandContext context) {
        if (pluginManager is null) {
            TerminalHelper.WriteLine("插件管理器未初始化");
            return ChatCommandResult.Continue();
        }

        if (!context.GetCommandServices().FileSystem.FileExists(exePath)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}插件路径不存在: {exePath}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var pluginName = Path.GetFileNameWithoutExtension(exePath);

        try {
            var host = await pluginManager.LoadExternalPluginAsync(exePath, pluginName, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Success}已安装并加载插件: {pluginName}{AnsiStyleEnumConstants.Reset}");

            var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
            if (configService is not null) {
                var autoLoadJson = await configService.GetAsync("plugins.autoLoadExternalPlugins", context.CancellationToken).ConfigureAwait(false);
                var autoLoad = string.IsNullOrEmpty(autoLoadJson)
                    ? new List<string>()
                    : RelaxedJsonSerializer.Deserialize(autoLoadJson, CliJsonContext.Default.ListString) ?? new List<string>();
                var autoLoadSet = new HashSet<string>(autoLoad, StringComparer.OrdinalIgnoreCase);
                if (!autoLoadSet.Contains(pluginName)) {
                    autoLoad.Add(pluginName);
                    var updatedJson = RelaxedJsonSerializer.Serialize(autoLoad, CliJsonContext.Default);
                    var saved = await configService.SetAsync("plugins.autoLoadExternalPlugins", updatedJson, context.CancellationToken).ConfigureAwait(false);
                    TerminalHelper.WriteLine(saved
                        ? $"已添加到自动加载列表: {pluginName}"
                        : $"{TerminalColors.Error}插件已加载，但自动加载列表保存失败：重启后需要重新 /plugin install{AnsiStyleEnumConstants.Reset}");
                }
            }
        } catch (Exception ex) {
            ChatCommandBase.HandleError("安装插件", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static async Task<ChatCommandResult> TogglePluginAsync(IPluginManager? pluginManager, string name, bool enable, ChatCommandContext context) {
        if (pluginManager is null) {
            TerminalHelper.WriteLine("插件管理器未初始化");
            return ChatCommandResult.Continue();
        }

        name = await ResolveRedirectAsync(name, context).ConfigureAwait(false);

        // 已加载或已被禁用（等待重启生效）的名字才算已知 —— 禁用后的插件重启不再进入已加载集合，
        // 必须允许用户用它重新 enable，否则禁用后就再也无法从命令恢复。
        var knownLoaded = pluginManager.LoadedWorkflowPluginNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            || pluginManager.LoadedExternalPluginNames.Contains(name, StringComparer.OrdinalIgnoreCase);

        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) {
            if (!knownLoaded) {
                TerminalHelper.WriteLine($"插件 '{name}' 未加载");
                TerminalHelper.WriteLine("使用 /plugin list 查看当前已加载的插件");
                return ChatCommandResult.Continue();
            }
            if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine("配置服务未初始化，无法修改插件状态");
            }
            return ChatCommandResult.Continue();
        }

        try {
            await ApplyToggleAsync(configService, name, enable, knownLoaded, context).ConfigureAwait(false);
        } catch (Exception ex) {
            ChatCommandBase.HandleError($"{(enable ? "启用" : "禁用")}插件", ex);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>按 plugins.redirects 把旧插件名重定向到受管副本（对齐 Claude Code pluginRedirects，保留启用状态）。</summary>
    private static async Task<string> ResolveRedirectAsync(string name, ChatCommandContext context) {
        if (!JccFeatureFlags.PluginManifestToolsEnabled || !JccFeatureFlags.PluginRedirectsEnabled)
            return name;
        try {
            var configService = ChatCommandBase.GetOptionalService<IConfigurationService>(context, typeof(IConfigurationService));
            if (configService is null)
                return name;
            var raw = await configService.GetAsync("plugins.redirects", context.CancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(raw))
                return name;
            var entries = RelaxedJsonSerializer.Deserialize(raw, CliJsonContext.Default.ListString);
            var target = PluginRedirectMap.ResolveTarget(entries, name);
            if (string.IsNullOrEmpty(target) || string.Equals(target, name, StringComparison.OrdinalIgnoreCase))
                return name;
            TerminalHelper.WriteLine($"{TerminalColors.Muted}插件 {name} 已重定向到 {target}（plugins.redirects）{AnsiStyleEnumConstants.Reset}");
            return target;
        } catch (Exception ex) {
            Diag.WriteLine($"[PLUGIN] 读取 plugins.redirects 失败: {ex.Message}");
            return name;
        }
    }

    private static async Task ApplyToggleAsync(IConfigurationService configService, string name, bool enable, bool knownLoaded, ChatCommandContext context) {
        var disabled = await ReadDisabledPluginsAsync(configService, context.CancellationToken).ConfigureAwait(false);
        var disabledSet = new HashSet<string>(disabled, StringComparer.OrdinalIgnoreCase);
        if (!knownLoaded && !disabledSet.Contains(name)) {
            TerminalHelper.WriteLine($"插件 '{name}' 未加载");
            TerminalHelper.WriteLine("使用 /plugin list 查看当前已加载的插件");
            return;
        }

        if (enable) {
            await EnablePluginAsync(configService, disabled, name, context).ConfigureAwait(false);
        } else {
            await DisablePluginAsync(configService, disabled, disabledSet.Contains(name), name, context).ConfigureAwait(false);
        }
    }

    private static async Task EnablePluginAsync(IConfigurationService configService, List<string> disabled, string name, ChatCommandContext context) {
        var index = disabled.FindIndex(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) {
            disabled.RemoveAt(index);
            var updatedJson = RelaxedJsonSerializer.Serialize(disabled, CliJsonContext.Default);
            var saved = await configService.SetAsync("plugins.disabledPlugins", updatedJson, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine(saved
                ? $"{TerminalColors.Success}已启用插件: {name}（重启后生效）{AnsiStyleEnumConstants.Reset}"
                : $"{TerminalColors.Error}启用插件失败: {name}（配置保存失败）{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"插件 '{name}' 未被禁用");
        }
    }

    private static async Task DisablePluginAsync(IConfigurationService configService, List<string> disabled, bool alreadyDisabled, string name, ChatCommandContext context) {
        if (!alreadyDisabled) {
            disabled.Add(name);
            var updatedJson = RelaxedJsonSerializer.Serialize(disabled, CliJsonContext.Default);
            var saved = await configService.SetAsync("plugins.disabledPlugins", updatedJson, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine(saved
                ? $"{TerminalColors.Success}已禁用插件: {name}（重启后生效）{AnsiStyleEnumConstants.Reset}"
                : $"{TerminalColors.Error}禁用插件失败: {name}（配置保存失败）{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"插件 '{name}' 已被禁用");
        }
    }

    /// <summary>从 git 仓库安装插件（对齐 Claude Code 2.1.337）：clone 到 ~/.jcc/plugins/&lt;repo&gt;，再按 plugin.yaml 报告就绪状态。</summary>
    private static async Task<ChatCommandResult> InstallPluginFromGitAsync(string cloneTarget, string repoName, ChatCommandContext context) {
        var gitRunner = ChatCommandBase.GetOptionalService<IGitCommandRunner>(context);
        if (gitRunner is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}Git 命令执行器未注册，无法从 git 安装插件{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var fs = context.GetCommandServices().FileSystem;
        var pluginsDir = ResolvePluginsDirectory();
        var targetDir = System.IO.Path.Combine(pluginsDir, repoName);
        if (fs.DirectoryExists(targetDir)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}插件目录已存在: {targetDir}（如需重装请先移走该目录）{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        try {
            if (!fs.DirectoryExists(pluginsDir))
                fs.CreateDirectory(pluginsDir);
            TerminalHelper.WriteLine($"{TerminalColors.Primary}正在克隆插件仓库: {cloneTarget}{AnsiStyleEnumConstants.Reset}");
            var clone = await gitRunner.ExecuteArgvAsync(["clone", "--depth", "1", cloneTarget, targetDir], DirectoryPath.From(pluginsDir), context.CancellationToken).ConfigureAwait(false);
            if (!clone.Success) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}克隆插件仓库失败: {clone.Error}{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            Diag.WriteLifecycle($"[PLUGIN-GIT] cloned {repoName} from {cloneTarget}");
            ReportGitInstall(fs, targetDir, repoName);
        } catch (Exception ex) {
            ChatCommandBase.HandleError("安装插件", ex);
        }
        return ChatCommandResult.Continue();
    }

    private static void ReportGitInstall(IFileSystem fs, string installTarget, string repoName) {
        if (!JccFeatureFlags.PluginGitInstallManifestEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}已安装插件仓库: {repoName}（{installTarget}）{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var manifest = System.IO.Path.Combine(installTarget, "plugin.yaml");
        TerminalHelper.WriteLine(fs.FileExists(manifest)
            ? $"{TerminalColors.Success}已安装插件: {repoName}（{installTarget}）— 检测到 plugin.yaml，插件文件监控会自动加载{AnsiStyleEnumConstants.Reset}"
            : $"{TerminalColors.Warning}已克隆插件仓库到 {installTarget}，但未找到 plugin.yaml；请确认仓库根有 plugin.yaml{AnsiStyleEnumConstants.Reset}");
    }

    private static string ResolvePluginsDirectory() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".jcc", "plugins");

    private static async Task<ChatCommandResult> UnloadPluginAsync(IPluginManager? pluginManager, string name) {
        if (pluginManager is null) {
            TerminalHelper.WriteLine("插件管理器未初始化");
            return ChatCommandResult.Continue();
        }

        if (!pluginManager.IsPluginLoaded(name)) {
            TerminalHelper.WriteLine($"插件 '{name}' 未加载");
            TerminalHelper.WriteLine("使用 /plugin list 查看当前已加载的插件");
            return ChatCommandResult.Continue();
        }

        try {
            var result = await pluginManager.UnloadPluginAsync(name).ConfigureAwait(false);
            if (result.IsSuccess) {
                TerminalHelper.WriteLine($"已卸载插件: {name}");
            } else {
                TerminalHelper.WriteLine($"卸载插件失败: {name} - {result.ErrorMessage}");
            }
        } catch (Exception ex) {
            ChatCommandBase.HandleError("卸载插件", ex);
        }

        return ChatCommandResult.Continue();
    }
}