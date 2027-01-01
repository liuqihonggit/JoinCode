namespace JoinCode.ChatCommands;

/// <summary>
/// /config 命令 — 管理配置设置
/// 支持获取、设置、列出、移除配置项,提供已知配置项的元数据描述
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Config, Description = "管理配置设置", Usage = "/config [list|get|set|remove|where|check|guide] [key] [value]", Category = ChatCommandCategory.Config, ArgumentHint = "[list|get|set|remove|where|check|guide]", Examples = ["/config", "/config guide", "/config get profile", "/config set fastMode true", "/config where theme", "/config check"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "配置操作: list=查看当前配置与已知项(默认), guide=多步交互逐项配置, get=读取单个键, set=写入键值, remove=移除单个键恢复默认, where=查看某个键存在哪个文件的哪个字段, check=配置健康自检(旧源/类型/选项/凭据)", Enum = [ConfigActionEnumConstants.List, ConfigActionEnumConstants.Get, ConfigActionEnumConstants.Set, ConfigActionEnumConstants.Remove, ConfigActionEnumConstants.Where, ConfigActionEnumConstants.Check, ConfigActionEnumConstants.Guide])]
[ChatCommandArg("key", Type = "string", Description = "配置键名（get/set/remove 时需要）")]
[ChatCommandArg("value", Type = "string", Description = "配置值（set 时需要；含空格时直接写在后面）")]
public sealed class ConfigCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /config 命令 — 根据子命令分发到对应配置操作
    /// 支持 get/set/list/remove 四种操作,默认 list
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("子命令: list（默认）, get <key>, set <key> <value>, remove <key>, where <key>, check, guide");
            TerminalHelper.WriteLine("示例: /config guide  |  /config get profile  |  /config set fastMode true  |  /config where theme  |  /config check");
            return ChatCommandResult.Continue();
        }
        var action = args.Length > 0 ? args[0].ToLowerInvariant() : "list";

        switch (action) {
            case "get":
            await GetConfigAsync(context, args).ConfigureAwait(false);
            break;
            case "where":
            WhereConfigAsync(args);
            break;
            case "check":
            await CheckConfigAsync(context).ConfigureAwait(false);
            break;
            case "guide":
            case "wizard":
            await GuideConfigAsync(context).ConfigureAwait(false);
            break;
            case "set":
            await SetConfigAsync(context, args).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Remove:
            case CrudActionEnumConstants.Delete:
            case CrudActionEnumConstants.Rm:
            case "unset":
            await RemoveConfigAsync(context, args).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.List:
            case CrudActionEnumConstants.Ls:
            if (args.Length > 1 && ChatCommandBase.IsHelpFlag(args[1])) {
                TerminalHelper.WriteLine("用法: /config list");
                return ChatCommandResult.Continue();
            }
            var expandRequested = args.Length > 1 && IsListExpandToken(args[1]);
            if (args.Length > 1 && !expandRequested) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}。用法: /config list{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            await ListConfigAsync(context, expandRequested).ConfigureAwait(false);
            break;
            // 拼错的子命令不能静默退化成列表：/config sett 看起来「执行成功」，实际什么也没改
            default:
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {args[0]}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            break;
        }

        return ChatCommandResult.Continue();
    }

    private static async Task GetConfigAsync(ChatCommandContext context, string[] args) {
        if (args.Length > 1 && ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /config get <key>");
            return;
        }
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /config get <key>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (args.Length > 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[2..])}。用法: /config get <key>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var key = ChatCommandBase.Unquote(args[1]);
        var configService = ResolveConfigService(context);
        // 存储源由配置服务按 ConfigKeyRegistry 决定 —— 与 config_get 工具读同一个文件（TASK089）
        var value = await configService.GetAsync(key, context.CancellationToken).ConfigureAwait(false);
        if (value is not null) {
            TerminalHelper.WriteLine($"{key} = {value}");
        } else if (ConfigKeyRegistry.Get(key) is { } setting) {
            // 已注册但尚未写入：不能报「不存在」——那会让用户以为键名打错了
            var options = ConfigKeyRegistry.OptionsOf(key) is { Length: > 0 } choices
                ? $"（可选: {string.Join("/", choices)}）"
                : "";
            TerminalHelper.WriteLine($"{key} = (未设置)  {setting.Description}{options}");
        } else {
            var hint = string.Join(", ", ConfigKeyRegistry.Suggest(key));
            TerminalHelper.WriteLine($"配置项 '{key}' 不存在" +
                (hint.Length > 0 ? $"；你是不是想用: {hint}？" : "；已知项见 /config list"));
            TerminalHelper.WriteLine(ExtensionPointRegistry.BuildShortHint());
        }
    }

    /// <summary>
    /// /config where &lt;key&gt; —— 直接回答「这个键到底在哪个文件的哪个字段」（DSG070 扩展诱导）。
    /// </summary>
    /// <param name="args">命令参数（args[1] 为键名）。</param>
    private static void WhereConfigAsync(string[] args) {
        if (args.Length > 1 && ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /config where <key>");
            return;
        }
        if (args.Length != 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /config where <key>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var key = ChatCommandBase.Unquote(args[1]);
        var setting = ConfigKeyRegistry.Get(key);
        if (setting is null) {
            var hint = string.Join(", ", ConfigKeyRegistry.Suggest(key));
            TerminalHelper.WriteLine($"配置项 '{key}' 不存在" +
                (hint.Length > 0 ? $"；你是不是想用: {hint}？" : "；已知项见 /config list"));
            TerminalHelper.WriteLine(ExtensionPointRegistry.BuildShortHint());
            return;
        }

        var file = AppDataConstants.Paths.SettingsFilePath;
        var path = setting.Path is { Length: > 0 }
            ? string.Join('.', setting.Path.Select(segment =>
                segment == ConfigKeyRegistry.ProfilePlaceholder ? "{当前供应商}" : segment))
            : $"current.{key}";
        TerminalHelper.WriteLine($"  {key} → {file}");
        TerminalHelper.WriteLine($"  字段: {path}{(setting.Advanced ? "（高级键，不在默认清单展示）" : "")}");
        TerminalHelper.WriteLine($"  说明: {setting.Description}");
    }

    private static async Task SetConfigAsync(ChatCommandContext context, string[] args) {
        if (args.Length > 1 && ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /config set <key> <value>");
            return;
        }
        if (args.Length < 3) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /config set <key> <value>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var key = ChatCommandBase.Unquote(args[1]);
        var value = ChatCommandBase.Unquote(string.Join(" ", args[2..]));

        // 说明文字取自唯一清单 —— 与 config_set/config_list 用的是同一份描述
        // 不在清单里的键在这里不拦：真正写不进去时由下方失败分支统一报「不在已知配置项清单」，
        // 避免先预告「可能失败」再报「设置失败」两条重复消息；拼写建议只附在那一条失败消息里。
        var unknownKeyHint = string.Empty;
        if (ConfigKeyRegistry.Get(key) is { } setting) {
            TerminalHelper.WriteLine($"  {key}: {setting.Description}");
        } else {
            unknownKeyHint = string.Join(", ", ConfigKeyRegistry.Suggest(key));
        }

        if (!TryValidateConfigValue(key, value, out value)) return;

        var configService = ResolveConfigService(context);

        // model 落在 vendor.{当前供应商}.model：没有 current.profile 时底层只能报「未能写入」，
        // 用户看不出缺的是供应商选择。这里先判一次，把可执行的下一步直接说出来。
        if (string.Equals(key, ConfigKeys.Model, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(await configService.GetAsync(ConfigKeys.Profile, context.CancellationToken).ConfigureAwait(false))) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}设置失败: model（尚未选择供应商 — 先运行 /vendor <名称> 或 /config set profile <名称>，再设置模型）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var saved = await configService.SetAsync(key, value, context.CancellationToken).ConfigureAwait(false);
        if (!saved) {
            // 写盘失败（含「路径无法解析，什么都没写」）不能报成功 —— 否则用户以为改了，下次启动还是旧值。
            // 原因不能写「见上方日志」：CLI 里上方什么都没有，用户只能干瞪眼。
            var reason = ConfigKeyRegistry.Get(key) is null
                ? unknownKeyHint.Length > 0
                    ? $"该键不在已知配置项清单，未写入；你是不是想用: {unknownKeyHint}？ 用 /config list 查看可写键"
                    : "该键不在已知配置项清单，未写入；用 /config list 查看可写键"
                : "未能写入配置文件；设 JCC_DEBUGLOG=1 重跑可看详细日志";
            TerminalHelper.WriteLine($"{TerminalColors.Error}设置失败: {key}（{reason}）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine($"{TerminalColors.Success}已设置: {key} = {value}{AnsiStyleEnumConstants.Reset}");
    }

    private static bool TryValidateConfigValue(string key, string rawValue, out string value) {
        value = rawValue;
        // profile 指向 vendor 预设名；写进未知名后 /vendor 无法切换、运行态也没有对应端点。
        // 与 /vendor 共用 VendorKind 唯一真相，避免 config 入口绕过校验。
        if (string.Equals(key, ConfigKeys.Profile, StringComparison.OrdinalIgnoreCase)) {
            var target = VendorKindExtensions.FromValue(value.ToLowerInvariant());
            if (target is null) {
                var available = string.Join("/", Enum.GetValues<VendorKind>().Select(static kind => kind.ToValue()));
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知供应商: {value}（可选: {available}；用 /vendor 查看当前供应商）{AnsiStyleEnumConstants.Reset}");
                PrintProviderExtensionHint();
                return false;
            }
            value = target.Value.ToValue();
        }

        // 插件清单是 JSON 字符串数组：写进 not-json 后 /plugin 读取会抛错，
        // 用户却只看到「已设置」。这里先按同一份源码生成上下文验一遍。
        if (key is "plugins.disabledPlugins" or "plugins.autoLoadExternalPlugins" or "plugins.redirects") {
            try {
                if (RelaxedJsonSerializer.Deserialize(value, CliJsonContext.Default.ListString) is null) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}无效取值: {key} = {value}（需要 JSON 字符串数组，如 [\"plugin-name\"]）{AnsiStyleEnumConstants.Reset}");
                    return false;
                }
            } catch (System.Text.Json.JsonException) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}无效取值: {key} = {value}（需要 JSON 字符串数组，如 [\"plugin-name\"]）{AnsiStyleEnumConstants.Reset}");
                return false;
            }
        }

        // 已知布尔键：非 true/false 写入后运行时解析失败只能静默回落（与 config_set 工具同口径）
        if (ConfigKeyRegistry.Get(key) is { Type: "boolean" }) {
            var lower = value.ToLowerInvariant();
            if (lower is not ("true" or "false")) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}无效取值: {key} = {value}（可选: true/false）{AnsiStyleEnumConstants.Reset}");
                return false;
            }
            value = lower;
        }

        // 已知键且声明了可选值：非法值写进配置后运行时只能静默回落，用户以为改成功了。
        // 大小写不敏感，写入规范值。
        if (ConfigKeyRegistry.OptionsOf(key) is { Length: > 0 } options) {
            var candidate = value;
            var canonical = options.FirstOrDefault(o => string.Equals(o, candidate, StringComparison.OrdinalIgnoreCase));
            if (canonical is null) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}无效取值: {key} = {value}（可选: {string.Join("/", options)}）{AnsiStyleEnumConstants.Reset}");
                PrintOutputStyleExtensionHint(key);
                return false;
            }
            value = canonical;
        }
        return true;
    }

    /// <summary>
    /// /config check —— 配置健康自检（DSG070）：读取/语法/字段类型/选项/供应商引用/旧源冲突/凭据文件。
    /// </summary>
    private static async Task CheckConfigAsync(ChatCommandContext context) {
        var fs = context.GetCommandServices().FileSystem;
        var report = await Core.Configuration.SettingsSelfCheck
            .RunAsync(fs, cancellationToken: context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine("配置健康检查");
        foreach (var item in report.Items) {
            var prefix = item.Level switch {
                SettingsCheckLevel.Ok => $"{TerminalColors.Success}✓{AnsiStyleEnumConstants.Reset}",
                SettingsCheckLevel.Warning => $"{TerminalColors.Warning}⚠{AnsiStyleEnumConstants.Reset}",
                _ => $"{TerminalColors.Error}✗{AnsiStyleEnumConstants.Reset}",
            };
            TerminalHelper.WriteLine($"  {prefix} {item.Message}");
            if (!string.IsNullOrEmpty(item.Hint))
                TerminalHelper.WriteLine($"    {TerminalColors.Muted}→ {item.Hint}{AnsiStyleEnumConstants.Reset}");
        }
        TerminalHelper.NewLine();
        if (report.HasErrors) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}结果: 发现 {report.ErrorCount} 个错误、{report.WarningCount} 个警告 —— 请按上面的 → 提示修复{AnsiStyleEnumConstants.Reset}");
            return;
        }
        TerminalHelper.WriteLine(report.WarningCount > 0
            ? $"{TerminalColors.Warning}结果: 配置可用，有 {report.WarningCount} 个建议项{AnsiStyleEnumConstants.Reset}"
            : $"{TerminalColors.Success}结果: 配置健康{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>未知供应商值的扩展诱导（DSG070：新增供应商是目录扩展，不改配置键）。</summary>
    private static void PrintProviderExtensionHint() {
        if (ExtensionPointRegistry.Get("llm-provider") is not { } point) return;
        TerminalHelper.WriteLine($"  新增供应商：在 {ExtensionPointRegistry.DisplayPath(point)} 新建 config.yml（目录扩展，不需要改配置键）");
    }

    /// <summary>outputStyle 非法值时的扩展诱导（DSG070：自定义风格放 output-styles/ 目录）。</summary>
    private static void PrintOutputStyleExtensionHint(string key) {
        if (key != ConfigKeys.OutputStyle) return;
        if (ExtensionPointRegistry.Get("output-styles") is not { } point) return;
        TerminalHelper.WriteLine($"  自定义输出风格：按 {ExtensionPointRegistry.DisplayPath(point)} 的形态新建 Markdown 文件（文件名即风格名，需写 frontmatter name/description）");
    }

    /// <summary>
    /// /config guide —— 共享 L1 <see cref="UserConfigCatalog"/> 驱动的多步交互配置（ADR 0262）。
    /// 逐项展示键说明、可选值、当前值与真实手改位置；写入经共享服务落盘并回读自证。
    /// </summary>
    private static async Task GuideConfigAsync(ChatCommandContext context) {
        if (!JccFeatureFlags.UnifiedConfigCenterEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}通用配置引导已关闭（开关 JCC_UNIFIED_CONFIG_CENTER=false）；请使用 /config list、/config get、/config set。{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (context.Prompt is null) {
            TerminalHelper.WriteLine("当前为非交互入口，无法使用 /config guide；请使用 /config list 或 /config set <key> <value>");
            return;
        }

        var catalog = new UserConfigCatalog(ResolveConfigService(context), AppDataConstants.Paths);
        var entries = await catalog.DescribeAsync(context.CancellationToken).ConfigureAwait(false);
        PrintGuideList(entries);
        if (TryPickEntry(context, entries) is not { } selected) return;
        PrintEntryDetail(selected);
        await ApplyGuideChoiceAsync(context, catalog, selected).ConfigureAwait(false);
    }

    /// <summary>打印公开键清单与真实配置文件路径。</summary>
    private static void PrintGuideList(IReadOnlyList<UserConfigEntry> entries) {
        TerminalHelper.WriteLine("通用配置引导（逐项配置，回车取消）");
        for (var i = 0; i < entries.Count; i++) {
            var item = entries[i];
            var current = item.CurrentValue is null ? "(未设置)" : item.CurrentValue;
            TerminalHelper.WriteLine($"  {i + 1}. {item.Key} = {current}  — {item.Description}");
        }
        TerminalHelper.WriteLine($"  配置文件: {AppDataConstants.Paths.SettingsFilePath}（也可直接编辑）");
    }

    /// <summary>由用户输入序号选出一项；空输入或非法序号返回 null。</summary>
    private static UserConfigEntry? TryPickEntry(ChatCommandContext context, IReadOnlyList<UserConfigEntry> entries) {
        var prompt = context.Prompt;
        var choiceRaw = prompt?.Invoke("选择要修改的配置项序号（回车取消）")?.Trim();
        if (string.IsNullOrEmpty(choiceRaw)) {
            TerminalHelper.WriteLine("已取消，未修改配置");
            return null;
        }
        if (!int.TryParse(choiceRaw, out var index) || index < 1 || index > entries.Count) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}无效序号: {choiceRaw}（可选 1-{entries.Count}）{AnsiStyleEnumConstants.Reset}");
            return null;
        }
        return entries[index - 1];
    }

    /// <summary>打印单键说明、可选值、手改位置。</summary>
    private static void PrintEntryDetail(UserConfigEntry selected) {
        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"  {selected.Key}: {selected.Description}");
        TerminalHelper.WriteLine($"  当前值: {selected.CurrentValue ?? "(未设置)"}");
        TerminalHelper.WriteLine($"  文件: {selected.FilePath}");
        TerminalHelper.WriteLine($"  字段: {selected.FieldPath}");
        if (selected.Options.Count > 0) {
            TerminalHelper.WriteLine($"  可选值: {string.Join(" / ", selected.Options)}");
            for (var i = 0; i < selected.Options.Count; i++) {
                TerminalHelper.WriteLine($"    {i + 1}. {selected.Options[i]}");
            }
        }
    }

    /// <summary>按用户输入调共享目录写入或恢复默认，并回显结果与手改位置。</summary>
    private static async Task ApplyGuideChoiceAsync(ChatCommandContext context, UserConfigCatalog catalog, UserConfigEntry selected) {
        var options = selected.Options;
        var prompt = context.Prompt;
        var valueRaw = prompt?.Invoke(
            options.Count > 0
                ? "输入选项序号、直接输入值，或输入 - 恢复默认（回车取消）"
                : "输入新值，或输入 - 恢复默认（回车取消）")?.Trim();
        if (string.IsNullOrEmpty(valueRaw)) {
            TerminalHelper.WriteLine("已取消，未修改配置");
            return;
        }
        UserConfigResult result;
        if (valueRaw == "-") {
            result = await catalog.RemoveAsync(selected.Key, context.CancellationToken).ConfigureAwait(false);
        } else {
            var input = valueRaw;
            if (options.Count > 0 && int.TryParse(valueRaw, out var optionIndex) && optionIndex >= 1 && optionIndex <= options.Count) {
                input = options[optionIndex - 1];
            }
            result = await catalog.SetAsync(selected.Key, input, context.CancellationToken).ConfigureAwait(false);
        }
        TerminalHelper.WriteLine(result.Ok
            ? $"{TerminalColors.Success}{result.Message}{AnsiStyleEnumConstants.Reset}"
            : $"{TerminalColors.Error}{result.Message}{AnsiStyleEnumConstants.Reset}");
        if (result.Ok) {
            TerminalHelper.WriteLine($"  手改位置: {selected.FilePath} 的 {selected.FieldPath}");
            TerminalHelper.WriteLine("  继续运行 /config guide 配置下一项");
        }
    }

    private static async Task RemoveConfigAsync(ChatCommandContext context, string[] args) {
        if (args.Length > 1 && ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /config remove <key>");
            return;
        }
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /config remove <key>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (args.Length > 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[2..])}。用法: /config remove <key>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var key = ChatCommandBase.Unquote(args[1]);
        var configService = ResolveConfigService(context);
        var removed = await configService.RemoveAsync(key, context.CancellationToken).ConfigureAwait(false);
        if (!removed) {
            TerminalHelper.WriteLine(ConfigKeyRegistry.Get(key) is not null
                ? $"配置项 '{key}' 当前未设置，无需移除"
                : $"{TerminalColors.Warning}配置项 '{key}' 不存在{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine($"{TerminalColors.Success}已移除: {key}{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task ListConfigAsync(ChatCommandContext context, bool expandRequested) {
        var configService = ResolveConfigService(context);
        var config = await configService.GetAllAsync(context.CancellationToken).ConfigureAwait(false);

        var panel = new TabPanel(
            ["当前配置", "已知配置项"],
            tabIndex => tabIndex switch {
                0 => RenderCurrentConfig(config),
                1 => RenderKnownSettings(config, expandRequested),
                _ => string.Empty
            });

        await panel.ShowAsync(context.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>识别 /config list 的展开完整清单令牌（all / expand，大小写不敏感）。</summary>
    /// <param name="argument">命令参数。</param>
    /// <returns>识别为展开令牌时返回 <see langword="true"/>。</returns>
    private static bool IsListExpandToken(string argument) =>
        argument.Equals("all", StringComparison.OrdinalIgnoreCase) ||
        argument.Equals("expand", StringComparison.OrdinalIgnoreCase);

    private static string RenderCurrentConfig(Dictionary<string, string> config) {
        var sb = new StringBuilder();
        // 只隐藏「已登记且标记为高级」的键（高级键即使有值也不刷屏；用 /config get <高级键> 仍可查看）；
        // 未登记的键（远程/扩展来源）保持原样展示，避免把未知键静默吞掉
        var visible = config.Where(kvp => ConfigKeyRegistry.Get(kvp.Key) is not { Advanced: true }).ToList();
        if (visible.Count > 0) {
            foreach (var kvp in visible.OrderBy(x => x.Key)) {
                var described = ConfigKeyRegistry.Get(kvp.Key);
                var desc = described is null ? "" : $"  ({described.Description})";
                sb.AppendLine($"  {kvp.Key} = {kvp.Value}{desc}");
            }
        } else {
            sb.AppendLine("  当前没有配置项");
        }

        sb.AppendLine();
        sb.Append($"  {TerminalColors.Muted}使用 /config set <key> <value> 设置配置{AnsiStyleEnumConstants.Reset}");
        return sb.ToString();
    }

    private static string RenderKnownSettings(Dictionary<string, string> config, bool expandRequested) {
        // 开关关闭时保持旧平铺输出逐字不变；开关开启后默认分组折叠，/config list all（或 expand）显式展开完整清单
        if (!JccFeatureFlags.ConfigListFoldEnabled || expandRequested) {
            return RenderKnownSettingsFlat(config);
        }
        return RenderKnownSettingsGrouped(config);
    }

    /// <summary>旧平铺视图：公开键逐行平铺（开关关闭或请求展开时使用）。</summary>
    private static string RenderKnownSettingsFlat(Dictionary<string, string> config) {
        var sb = new StringBuilder();
        foreach (var (key, setting) in ConfigKeyRegistry.PublicKeys.OrderBy(x => x.Key, StringComparer.Ordinal)) {
            var marker = config.ContainsKey(key) ? $" {TerminalColors.Success}✓{AnsiStyleEnumConstants.Reset}" : "";
            var optionsHint = ConfigKeyRegistry.OptionsOf(key) is { Length: > 0 } options
                ? $"[{string.Join('/', options)}] "
                : "";
            sb.AppendLine($"  {key}{marker} - {optionsHint}{setting.Description}");
        }

        AppendKnownSettingsFooter(sb);
        return sb.ToString();
    }

    /// <summary>分组折叠视图：按键前缀分组，组头汇总项数与已设置数；折叠态只列已设置键，未设置键不刷屏。</summary>
    private static string RenderKnownSettingsGrouped(Dictionary<string, string> config) {
        var sb = new StringBuilder();
        var buckets = ConfigKeyRegistry.PublicKeys
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .GroupBy(kv => GroupNameOf(kv.Key));

        // 通用组排最前，其余按前缀名序
        var common = buckets.Where(b => b.Key == "通用");
        var others = buckets.Where(b => b.Key != "通用").OrderBy(b => b.Key, StringComparer.Ordinal);
        foreach (var bucket in common.Concat(others)) {
            var setKeys = bucket.Where(kv => config.ContainsKey(kv.Key)).ToList();
            sb.AppendLine($"  {TerminalColors.Info}{AnsiStyleEnumConstants.Bold}{GroupDisplayName(bucket.Key)}{AnsiStyleEnumConstants.Reset} {TerminalColors.Muted}({bucket.Count()} 项, {setKeys.Count} 已设置){AnsiStyleEnumConstants.Reset}");
            foreach (var (key, setting) in setKeys) {
                var marker = $" {TerminalColors.Success}✓{AnsiStyleEnumConstants.Reset}";
                var optionsHint = ConfigKeyRegistry.OptionsOf(key) is { Length: > 0 } options
                    ? $"[{string.Join('/', options)}] "
                    : "";
                sb.AppendLine($"    {key}{marker} - {optionsHint}{setting.Description}");
            }
            sb.AppendLine();
        }

        AppendKnownSettingsFooter(sb);
        // 提示行受子开关门控：子开关关时分组折叠视图不输出该行（总开关关时不进入本渲染器）
        if (JccFeatureFlags.ConfigListFoldHintEnabled) {
            sb.AppendLine();
            sb.Append($"  {TerminalColors.Muted}查看完整清单: /config list all{AnsiStyleEnumConstants.Reset}");
        }
        return sb.ToString();
    }

    /// <summary>取键所属分组名：无点前缀归入「通用」，有点前缀取首段。</summary>
    private static string GroupNameOf(string key) {
        var dot = key.IndexOf('.');
        return dot < 0 ? "通用" : key[..dot];
    }

    /// <summary>分组名展示形态：首段补 <c>.*</c> 后缀，「通用」原样展示。</summary>
    private static string GroupDisplayName(string group) =>
        group == "通用" ? group : $"{group}.*";

    /// <summary>已知配置项页脚：设置/移除提示与扩展点短提示，平铺与折叠视图共用。</summary>
    private static void AppendKnownSettingsFooter(StringBuilder sb) {
        sb.AppendLine();
        sb.Append($"  {TerminalColors.Muted}使用 /config set <key> <value> 设置配置{AnsiStyleEnumConstants.Reset}");
        sb.AppendLine();
        sb.Append($"  {TerminalColors.Muted}使用 /config remove <key> 移除配置{AnsiStyleEnumConstants.Reset}");
        sb.AppendLine();
        sb.AppendLine();
        sb.Append($"  {TerminalColors.Muted}{ExtensionPointRegistry.BuildShortHint()}{AnsiStyleEnumConstants.Reset}");
    }

    private static IConfigurationService ResolveConfigService(ChatCommandContext context) {
        var service = context.Services.GetService(typeof(IConfigurationService)) as IConfigurationService;
        return service ?? throw new InvalidOperationException("[APP004] IConfigurationService 未注册，无法操作配置");
    }
}