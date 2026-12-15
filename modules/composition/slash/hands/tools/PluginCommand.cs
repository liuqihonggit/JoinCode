
namespace JoinCode.ChatCommands;

/// <summary>
/// /plugin 命令 — 对齐 TS plugin.tsx
/// TS 使用 React 交互式界面（Discover/Marketplace/Manage/Trust/Validate）
/// 对齐内容：list+install+uninstall+enable+disable 核心操作
/// 架构差异：TS 有 discover/marketplace/validate/trust-warning 交互式 UI，C# 为命令行操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Plugin, Description = "管理插件", Usage = "/plugin [list|install|uninstall|enable|disable] [name]", Category = ChatCommandCategory.Tools, Aliases = ["plugins", "marketplace"], ArgumentHint = "[list|install|uninstall|enable|disable]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "插件操作", Enum = new[] { "list", "install", "uninstall", "enable", "disable" })]
[ChatCommandArg("name", Type = "string", Description = "插件名称")]
public sealed class PluginCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /plugin 命令，管理插件列表/安装/卸载/启用/禁用
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var pluginManager = context.GetCommandServices().PluginManager;
        var args = ChatCommandBase.GetNormalizedArgs(context);

        if (string.IsNullOrEmpty(args)) {
            return await ListPluginsAsync(pluginManager).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "list", out var listArgs)) {
            if (!string.IsNullOrEmpty(listArgs)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {listArgs}。用法: /plugin list{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            return await ListPluginsAsync(pluginManager).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "install", out var path)) {
            if (string.IsNullOrEmpty(path)) {
                TerminalHelper.WriteLine("用法: /plugin install <exe-path>");
                return ChatCommandResult.Continue();
            }
            return await InstallPluginAsync(pluginManager, path, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "uninstall", out var uninstallTarget)) {
            if (string.IsNullOrEmpty(uninstallTarget)) {
                TerminalHelper.WriteLine("用法: /plugin uninstall <name>");
                return ChatCommandResult.Continue();
            }
            return await UnloadPluginAsync(pluginManager, uninstallTarget).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "enable", out var enableTarget)) {
            if (string.IsNullOrEmpty(enableTarget)) {
                TerminalHelper.WriteLine("用法: /plugin enable <name>");
                return ChatCommandResult.Continue();
            }
            return await TogglePluginAsync(pluginManager, enableTarget, enable: true, context).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "disable", out var disableTarget)) {
            if (string.IsNullOrEmpty(disableTarget)) {
                TerminalHelper.WriteLine("用法: /plugin disable <name>");
                return ChatCommandResult.Continue();
            }
            return await TogglePluginAsync(pluginManager, disableTarget, enable: false, context).ConfigureAwait(false);
        }

        TerminalHelper.WriteLine($"未知操作: {args}");
        TerminalHelper.WriteLine("支持: list, install, uninstall, enable, disable");
        return ChatCommandResult.Continue();
    }

    private static Task<ChatCommandResult> ListPluginsAsync(IPluginManager? pluginManager) {
        if (pluginManager is null) {
            TerminalHelper.WriteLine("插件管理器未初始化");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var allPlugins = new List<(string Name, string Type, string Status)>();

        foreach (var name in pluginManager.LoadedWorkflowPluginNames) {
            allPlugins.Add((name, "工作流", "已加载"));
        }

        foreach (var name in pluginManager.LoadedExternalPluginNames) {
            allPlugins.Add((name, "外部", "已加载"));
        }

        if (allPlugins.Count == 0) {
            TerminalHelper.WriteLine("  当前无已加载的插件");
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine("使用 /plugin install <exe-path> 安装插件");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        // 插件名来自字典枚举，顺序每次启动都可能不同；列成稳定顺序才好对比
        allPlugins = [.. allPlugins
            .OrderBy(p => p.Type, StringComparer.Ordinal)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];

        // 交互模式：PaginatedList
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var list = new PaginatedList<(string Name, string Type, string Status)>(
                "插件列表",
                allPlugins.ToArray(),
                p => $"  {p.Name} ({p.Type}) — {p.Status}",
                pageSize: 10);

            return list.ShowAsync(CancellationToken.None)
                .ContinueWith(_ => ChatCommandResult.Continue(), TaskContinuationOptions.ExecuteSynchronously);
        }

        // 非交互模式：纯文本
        TerminalHelper.WriteLine("插件列表:");
        TerminalHelper.NewLine();
        foreach (var p in allPlugins) {
            TerminalHelper.WriteLine($"  {p.Name} ({p.Type}) — {p.Status}");
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("使用 /plugin install <exe-path> 安装插件");
        return Task.FromResult(ChatCommandResult.Continue());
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

        // 只有已加载的插件才可启用/禁用 —— 旧实现会把任意拼错的名字写进 disabledPlugins，
        // 回执还报「已禁用」，配置里从此多出一个不存在的插件
        var known = pluginManager.LoadedWorkflowPluginNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            || pluginManager.LoadedExternalPluginNames.Contains(name, StringComparer.OrdinalIgnoreCase);
        if (!known) {
            TerminalHelper.WriteLine($"插件 '{name}' 未加载");
            TerminalHelper.WriteLine("使用 /plugin list 查看当前已加载的插件");
            return ChatCommandResult.Continue();
        }

        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) {
            if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine("配置服务未初始化，无法修改插件状态");
            }
            return ChatCommandResult.Continue();
        }

        try {
            var disabledJson = await configService.GetAsync("plugins.disabledPlugins", context.CancellationToken).ConfigureAwait(false);
            var disabled = string.IsNullOrEmpty(disabledJson)
                ? new List<string>()
                : RelaxedJsonSerializer.Deserialize(disabledJson, CliJsonContext.Default.ListString) ?? new List<string>();

            if (enable) {
                if (disabled.Remove(name)) {
                    var updatedJson = RelaxedJsonSerializer.Serialize(disabled, CliJsonContext.Default);
                    var saved = await configService.SetAsync("plugins.disabledPlugins", updatedJson, context.CancellationToken).ConfigureAwait(false);
                    TerminalHelper.WriteLine(saved
                        ? $"{TerminalColors.Success}已启用插件: {name}（重启后生效）{AnsiStyleEnumConstants.Reset}"
                        : $"{TerminalColors.Error}启用插件失败: {name}（配置保存失败）{AnsiStyleEnumConstants.Reset}");
                } else {
                    TerminalHelper.WriteLine($"插件 '{name}' 未被禁用");
                }
            } else {
                var disabledSet = new HashSet<string>(disabled, StringComparer.OrdinalIgnoreCase);
                if (!disabledSet.Contains(name)) {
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
        } catch (Exception ex) {
            ChatCommandBase.HandleError($"{(enable ? "启用" : "禁用")}插件", ex);
        }

        return ChatCommandResult.Continue();
    }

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