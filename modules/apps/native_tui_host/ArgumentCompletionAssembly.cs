namespace NativeTui.Host;

/// <summary>斜杠命令动态参数补全值域快照（TASK407 — 宿主从引擎服务投影，Core 保持零依赖）。</summary>
/// <param name="AdvisorArguments">/advisor 候选（off + 模型 ID）。</param>
/// <param name="McpServers">/mcp 服务器名候选（配置存储中的全部作用域）。</param>
/// <param name="PluginNames">/plugin 已加载插件名候选。</param>
/// <param name="ConfigKeys">/config 已知配置键候选。</param>
internal sealed record ArgumentCompletionValues(
    string[] AdvisorArguments,
    string[] McpServers,
    string[] PluginNames,
    string[] ConfigKeys);

/// <summary>
/// 斜杠命令参数补全装配（TASK407 — 对齐 Claude Code 2.1.335 / Codex 0.172 参数 Tab 补全）：
/// 静态值域来自 SlashCommandSource；本类补充动态值域（模型/顾问/服务器/插件/配置键）
/// 与二级/多 token 映射（NestedArguments），总开关关闭时完全不注入（旧行为零变化）。
/// </summary>
internal static class ArgumentCompletionAssembly
{
    /// <summary>/model 第一参数固定动词（不进入第二参数模型 ID 值域）。</summary>
    private static readonly string[] ModelVerbs = ["default", "info", "list", "set"];

    /// <summary>加载动态参数值域快照（MCP 配置读取失败降级为空列表，不阻断宿主启动）。</summary>
    internal static async Task<ArgumentCompletionValues> LoadAsync(IServiceProvider services)
    {
        var modelArguments = ModelPickerAssembly.LoadModelArgumentValues(services);
        var modelIds = ModelIdsFrom(modelArguments);
        return new ArgumentCompletionValues(
            LoadAdvisorArguments(services, modelIds),
            await LoadMcpServersAsync(services).ConfigureAwait(false),
            LoadPluginNames(services),
            LoadConfigKeys());
    }

    /// <summary>应用参数补全提示 — /model 提示改写与原 ApplyPickerHints 语义一致；completion 非空时补充动态值域。</summary>
    internal static IReadOnlyList<CommandSuggestion> ApplyCommands(
        IReadOnlyList<CommandSuggestion> commands,
        string[]? modelArguments,
        ArgumentCompletionValues? completion) =>
        commands.Select(command => ApplyCommand(command, modelArguments, completion)).ToList();

    private static CommandSuggestion ApplyCommand(
        CommandSuggestion command,
        string[]? modelArguments,
        ArgumentCompletionValues? completion)
    {
        if (command.Name.Equals("model", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyModel(command, modelArguments, completion);
        }

        if (completion is null)
        {
            return command;
        }

        return command.Name.ToLowerInvariant() switch
        {
            "advisor" => command with { Arguments = completion.AdvisorArguments },
            "mcp" => command with
            {
                NestedArguments = BuildMcpNested(completion.McpServers),
                FlagArguments = BuildMcpFlagArguments(),
                FlagValueArguments = BuildMcpFlagValueArguments(),
            },
            "plugin" => command with { NestedArguments = BuildPluginNested(completion.PluginNames) },
            "config" => command with { NestedArguments = BuildConfigNested(completion.ConfigKeys) },
            "effort" => command with { Arguments = MergeEffortValues(command.ArgumentValues) },
            _ => command,
        };
    }

    private static CommandSuggestion ApplyModel(
        CommandSuggestion command,
        string[]? modelArguments,
        ArgumentCompletionValues? completion)
    {
        var baseArguments = modelArguments is { Length: > 0 } ? modelArguments : command.ArgumentValues;
        if (completion is null)
        {
            return command with
            {
                ArgumentHint = "（无参打开选择器）",
                Arguments = modelArguments is { Length: > 0 } ? modelArguments : command.Arguments,
            };
        }

        var modelIds = ModelIdsFrom(baseArguments);
        var values = MergeModelValues(modelIds);
        IReadOnlyDictionary<string, string[]>? nested = modelIds.Length > 0
            ? new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) { ["set"] = modelIds }
            : null;
        return command with
        {
            ArgumentHint = "（无参打开选择器）",
            Arguments = values,
            NestedArguments = nested,
        };
    }

    /// <summary>/model 值域补齐固定动词并保留实时模型 ID（default/info/list/set + 模型 ID）。</summary>
    private static string[] MergeModelValues(string[] modelIds)
    {
        var merged = new List<string> { "default", "info", "list", "set" };
        foreach (var id in modelIds)
        {
            if (!merged.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                merged.Add(id);
            }
        }

        return [.. merged];
    }

    private static string[] ModelIdsFrom(string[] arguments) =>
        arguments
            .Where(arg => !ModelVerbs.Contains(arg, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>/advisor 值域 = off + 全部供应商模型 ID（目录缺失回退当前供应商模型清单）。</summary>
    private static string[] LoadAdvisorArguments(IServiceProvider services, string[] currentModelIds)
    {
        var catalog = services.GetService<IModelCatalog>();
        var all = catalog?.GetProviders()
            .SelectMany(provider => provider.Models.Select(model => model.Id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];
        if (all.Count == 0)
        {
            all.AddRange(currentModelIds);
        }

        var values = new List<string> { "off" };
        values.AddRange(all.Where(id => !id.Equals("off", StringComparison.OrdinalIgnoreCase)));
        return [.. values];
    }

    /// <summary>MCP 服务器名 — 配置存储跨作用域名称；存储缺失或读取失败降级为空。</summary>
    private static async Task<string[]> LoadMcpServersAsync(IServiceProvider services)
    {
        var store = services.GetService<IMcpServerConfigStore>();
        if (store is null)
        {
            return [];
        }

        try
        {
            var servers = await store.GetAllServersAsync().ConfigureAwait(false);
            return servers.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        } catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string[] LoadPluginNames(IServiceProvider services) =>
        services.GetService<global::Core.Plugins.IPluginManager>()?.LoadedPluginNames
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];

    private static string[] LoadConfigKeys()
    {
        var keys = new SortedSet<string>(
            global::JoinCode.Abstractions.Configuration.Settings.ConfigKeyRegistry.All.Keys,
            StringComparer.Ordinal);
        var protocol = global::JoinCode.Abstractions.Protocol.JccProtocolJson.Parse(
            global::JoinCode.Abstractions.Protocol.JccProtocolDocument.ProtocolText);
        foreach (var entry in protocol.CodingMap.Entries ?? [])
        {
            keys.Add(entry.Key);
        }

        return [.. keys];
    }

    /// <summary>/mcp 二级值域 — 服务器操作后补服务器名；events 后补 list/subscribe，其后补服务器名。</summary>
    private static IReadOnlyDictionary<string, string[]> BuildMcpNested(string[] servers)
    {
        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["events"] = ["list", "subscribe"],
        };
        if (servers.Length > 0)
        {
            map["enable"] = servers;
            map["disable"] = servers;
            map["reconnect"] = servers;
            map["remove"] = servers;
            map["events list"] = servers;
            map["events subscribe"] = servers;
        }

        return map;
    }

    /// <summary>/mcp add 传输类型候选（与 McpCommand 校验接受值一致：stdio/sse/http/websocket）。</summary>
    private static readonly string[] McpTransports =
    [
        McpTransportType.Stdio.ToValue(),
        McpTransportType.Sse.ToValue(),
        McpTransportType.Http.ToValue(),
        McpTransportType.WebSocket.ToValue(),
    ];

    /// <summary>/mcp add 作用域候选 — 仅 user/project；local 被 McpCommand.IsSupportedScope 排除。</summary>
    private static readonly string[] McpScopes = ["user", "project"];

    /// <summary>/mcp add 选项名候选（短/长形式；-e 取值为 KEY=VALUE 无固定值域；--web 受 McpAddWeb 总开关门控）。</summary>
    private static string[] BuildMcpFlagArguments()
    {
        var flags = new List<string> { "-t", "--transport", "-s", "--scope", "-e", "--env" };
        if (JccFeatureFlags.McpAddWebEnabled)
        {
            flags.Add("--web");
        }

        return [.. flags];
    }

    /// <summary>/mcp add 选项值域 — 传输类型与作用域；短/长形式同值域。</summary>
    private static IReadOnlyDictionary<string, string[]> BuildMcpFlagValueArguments() =>
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["-t"] = McpTransports,
            ["--transport"] = McpTransports,
            ["-s"] = McpScopes,
            ["--scope"] = McpScopes,
        };

    /// <summary>/plugin 二级值域 — 启停/卸载/校验后补已加载插件名。</summary>
    private static IReadOnlyDictionary<string, string[]>? BuildPluginNested(string[] pluginNames)
    {
        if (pluginNames.Length == 0)
        {
            return null;
        }

        return new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["enable"] = pluginNames,
            ["disable"] = pluginNames,
            ["uninstall"] = pluginNames,
            ["validate"] = pluginNames,
        };
    }

    /// <summary>/config 二级值域 — 键操作后补已知配置键；set &lt;key&gt; 后补该键的第三 token 值域（布尔/枚举）。</summary>
    private static IReadOnlyDictionary<string, string[]>? BuildConfigNested(string[] configKeys)
    {
        if (configKeys.Length == 0)
        {
            return null;
        }

        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["get"] = configKeys,
            ["set"] = configKeys,
            ["remove"] = configKeys,
            ["where"] = configKeys,
        };

        foreach (var (key, setting) in global::JoinCode.Abstractions.Configuration.Settings.ConfigKeyRegistry.All)
        {
            var domain = ConfigValueDomain(setting);
            if (domain is { Length: > 0 })
            {
                map[$"set {key}"] = domain;
            }
        }

        // 协议同源枚举值域：jcc.yaml codingMap 中声明的枚举键第三 token 候选并入（并集，不覆盖注册表既有候选）。
        foreach (var (key, domain) in ProtocolConfigEnumDomains())
        {
            var previous = map.TryGetValue($"set {key}", out var existing) ? existing : null;
            map[$"set {key}"] = MergeValues(previous ?? [], domain);
        }

        return map;
    }

    /// <summary>协议 codingMap 中枚举键的第三 token 值域（key → enumValues）；与注册表候选求并集。</summary>
    private static IReadOnlyDictionary<string, string[]> ProtocolConfigEnumDomains()
    {
        var domains = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var protocol = global::JoinCode.Abstractions.Protocol.JccProtocolJson.Parse(
            global::JoinCode.Abstractions.Protocol.JccProtocolDocument.ProtocolText);
        foreach (var entry in global::JoinCode.Abstractions.Protocol.ProtocolConfigProjector.Flatten(protocol))
        {
            if (entry.Type == global::JoinCode.Abstractions.Protocol.ProtocolValueType.EnumType
                && entry.EnumValues is { Length: > 0 })
            {
                domains[entry.Key] = entry.EnumValues;
            }
        }
        return domains;
    }

    /// <summary>多组候选求并集（大小写不敏感去重，保留先出现顺序）。</summary>
    private static string[] MergeValues(params string[][] groups)
    {
        var merged = new List<string>();
        foreach (var group in groups)
        {
            foreach (var value in group)
            {
                if (!merged.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    merged.Add(value);
                }
            }
        }
        return [.. merged];
    }

    /// <summary>/config set 第三 token 值域：布尔键 true/false；枚举键取静态选项；无静态选项的自由文本键不补候选。
    /// 动态 GetOptions 委托不在补全快照期调用 —— 它可能触达模型目录/服务或网络，且装配时点 DI 服务未必就绪；
    /// 当前注册表所有键均只声明静态 Options，跳过动态委托行为无损。</summary>
    private static string[]? ConfigValueDomain(global::JoinCode.Abstractions.Configuration.Settings.ConfigSetting setting) =>
        setting.Type == "boolean"
            ? ["true", "false"]
            : setting.Options is { Length: > 0 } ? setting.Options : null;

    /// <summary>/effort 值域补齐命令实际接受的 xhigh 别名（持久化规范为 max）。</summary>
    private static string[] MergeEffortValues(string[] values)
    {
        if (values.Contains("xhigh", StringComparer.OrdinalIgnoreCase))
        {
            return values;
        }

        var merged = new List<string>();
        var inserted = false;
        foreach (var value in values)
        {
            merged.Add(value);
            if (!inserted && value.Equals("max", StringComparison.OrdinalIgnoreCase))
            {
                merged.Add("xhigh");
                inserted = true;
            }
        }

        if (!inserted)
        {
            merged.Add("xhigh");
        }

        return [.. merged];
    }
}
