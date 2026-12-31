namespace JoinCode.ChatCommands;

/// <summary>
/// /mcp 命令 — 管理 MCP 服务器，支持 list/status/add/remove/reconnect/enable/disable 操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Mcp, Description = "管理 MCP 服务器", Usage = "/mcp [list|status|add|enable|disable|reconnect|remove|events] [args]", Category = ChatCommandCategory.Tools, ArgumentHint = "[list|status|add|enable|disable|reconnect|remove|events]", Examples = ["/mcp list", "/mcp status"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: list=列出已配置服务器(默认), status=查看连接状态, add=添加服务器, enable=启用服务器, disable=禁用服务器, reconnect=重连, remove=移除服务器, events=查看/订阅服务器事件", Enum = new[] { "list", "status", "add", "enable", "disable", "reconnect", "remove", "events" })]
[ChatCommandArg("args", Type = "string", Description = "操作参数: add <名称> <命令|url> [参数...] [-t stdio|sse|http|websocket] [-s user|project] [-e KEY=VALUE] [--web 远端连接器]；remove <名称> [-s user|project]；其余操作接服务器名")]
public sealed class McpCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /mcp 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            WriteHelp();
            return ChatCommandResult.Continue();
        }
        var actionStr = args.Length > 0 ? ChatCommandBase.Unquote(args[0]).ToLowerInvariant() : "list";
        if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])
            && actionStr is CrudActionEnumConstants.List or CrudActionEnumConstants.Ls or McpActionEnumConstants.Status) {
            TerminalHelper.WriteLine(actionStr == McpActionEnumConstants.Status ? "用法: /mcp status" : "用法: /mcp list");
            return ChatCommandResult.Continue();
        }

        switch (actionStr) {
            case CrudActionEnumConstants.List:
            case CrudActionEnumConstants.Ls:
            if (args.Length > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}。用法: /mcp list{AnsiStyleEnumConstants.Reset}");
                break;
            }
            await ListServersAsync(context).ConfigureAwait(false);
            break;
            case McpActionEnumConstants.Status:
            // status 是全局视图，不接受服务器名：静默忽略会让用户以为看到的是该服务器状态
            if (args.Length > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}。用法: /mcp status{AnsiStyleEnumConstants.Reset}");
                break;
            }
            await ShowStatusAsync(context).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Create:
            case CrudActionEnumConstants.New:
            case CrudActionEnumConstants.Add:
            await AddServerAsync(context, args).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Delete:
            case CrudActionEnumConstants.Rm:
            case CrudActionEnumConstants.Remove:
            await RemoveServerAsync(context, args).ConfigureAwait(false);
            break;
            case McpActionEnumConstants.Reconnect:
            await ReconnectServerAsync(context, args).ConfigureAwait(false);
            break;
            case McpActionEnumConstants.Enable:
            await ToggleServerAsync(context, args, ToggleAction.On).ConfigureAwait(false);
            break;
            case McpActionEnumConstants.Disable:
            await ToggleServerAsync(context, args, ToggleAction.Off).ConfigureAwait(false);
            break;
            case McpActionEnumConstants.Events:
            await HandleEventsAsync(context, args).ConfigureAwait(false);
            break;
            default:
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {actionStr}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("可用操作: list, status, add, enable, disable, reconnect, remove, events");
            break;
        }

        return ChatCommandResult.Continue();
    }

    private static async Task ListServersAsync(ChatCommandContext context) {
        var allServers = await ResolveConfigStore(context).GetAllServersAsync(context.CancellationToken).ConfigureAwait(false);

        // 预收集已配置服务器内容
        var configuredContent = new StringBuilder();
        if (allServers.Count > 0) {
            configuredContent.AppendLine("已配置的服务器:");
            foreach (var (name, (scope, entry)) in allServers) {
                var transportInfo = entry.Type.Equals(McpTransportType.Stdio.ToValue(), StringComparison.OrdinalIgnoreCase)
                    ? $"stdio: {entry.Command}{(entry.Args is { Count: > 0 } ? " " + string.Join(" ", entry.Args) : "")}"
                    : $"{entry.Type}: {entry.Url}";
                var scopeLabel = scope == AgentMemoryScope.User.ToValue() ? "用户级" : "项目级";
                configuredContent.AppendLine($"  {name} ({scopeLabel})");
                configuredContent.AppendLine($"    {transportInfo}");
            }
        } else {
            configuredContent.AppendLine("  当前无已配置的 MCP 服务器");
        }

        configuredContent.AppendLine();
        configuredContent.Append($"  {TerminalColors.Muted}使用 /mcp add <name> <command|url> 添加服务器{AnsiStyleEnumConstants.Reset}");

        // 预收集已连接服务器内容（TASK065 断层9 — DI 单例借用不拥有生命周期，is-pattern 变量只读传递；
        // 禁 await using 释放共享注册表）
        var connectedContent = new StringBuilder();
        if (ResolveMcpRegistry(context) is { } mcpRegistry) {
            await AppendConnectedServersAsync(connectedContent, mcpRegistry, allServers.Count > 0, context.CancellationToken).ConfigureAwait(false);
        } else {
            connectedContent.AppendLine($"{TerminalColors.Warning}MCP 工具注册表不可用{AnsiStyleEnumConstants.Reset}");
        }

        var panel = new TabPanel(
            ["已配置", "已连接"],
            tabIndex => tabIndex switch {
                0 => configuredContent.ToString(),
                1 => connectedContent.ToString(),
                _ => string.Empty
            });

        await panel.ShowAsync(context.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 追加单个已连接客户端的信息到 StringBuilder。
    /// </summary>
    private static async Task AppendConnectedClientAsync(StringBuilder connectedContent, ClientId clientId, IMcpClient client, CancellationToken ct) {
        var status = client.IsConnected ? "已连接" : "未连接";
        var statusColor = client.IsConnected ? TerminalColors.Success : TerminalColors.Error;
        var serverName = client.ServerInfo?.Name ?? clientId.Value;

        connectedContent.AppendLine($"  {serverName}");
        connectedContent.AppendLine($"{statusColor}    状态: {status}{AnsiStyleEnumConstants.Reset}");

        if (client.ServerInfo is not null) {
            connectedContent.AppendLine($"    版本: {client.ServerInfo.Version ?? "unknown"}");
        }

        try {
            var tools = await client.ListToolsAsync(ct).ConfigureAwait(false);
            if (tools.Success && tools.GetData().Count > 0) {
                connectedContent.AppendLine($"    工具数: {tools.GetData().Count}");
            }
        } catch {
            connectedContent.AppendLine("    工具数: (无法获取)");
        }

        connectedContent.AppendLine();
    }

    private static async Task ShowStatusAsync(ChatCommandContext context) {
        TerminalHelper.WriteLine("=== MCP 状态 ===\n");

        var services = context.GetCommandServices();
        if (services.ToolRegistry is not null) {
            // 工具全量清单归 /tools —— /mcp status 只报数量，避免 300+ 行刷屏
            var tools = await services.ToolRegistry.GetAllToolsAsync(context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"已注册工具: {tools.Count} 个（输入 /tools 查看完整列表）");
        } else {
            TerminalHelper.WriteLine("工具注册表不可用。");
        }

        if (ResolveMcpRegistry(context) is { } mcpRegistry) {
            await WriteServerStatsAsync(mcpRegistry, context.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>服务器统计输出（TASK065 断层9 — registry 借用段提取，传参所有权转移）。</summary>
    private static async Task WriteServerStatsAsync(IMcpToolRegistry mcpRegistry, CancellationToken ct) {
        var localCount = await mcpRegistry.GetLocalToolCountAsync(ct).ConfigureAwait(false);
        var remoteCount = await mcpRegistry.GetRemoteClientCountAsync(ct).ConfigureAwait(false);
        TerminalHelper.WriteLine($"\n服务器统计:");
        TerminalHelper.WriteLine($"  本地工具数: {localCount}");
        TerminalHelper.WriteLine($"  远程服务器数: {remoteCount}");
    }

    private static async Task AddServerAsync(ChatCommandContext context, string[] args) {
        if (args.Length >= 2 && ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /mcp [list|status|add|enable|disable|reconnect|remove] [args]");
            TerminalHelper.WriteLine("示例: /mcp add myserver npx my-mcp-server -t stdio -s user");
            return;
        }
        if (args.Length < 3) {
            WriteAddServerUsage();
            return;
        }

        if (!TryNormalizeWebAddArgs(args, out var addArgs, out var webAdd)) return;
        var name = addArgs[1];
        var commandOrUrl = addArgs[2];
        if (!TryParseAddServerOptions(addArgs, out var transport, out var scope, out var envVars, out var remainingArgs)) return;
        if (!ValidateAddServerScopeAndTransport(transport, scope)) return;

        var entry = BuildServerConfigEntry(transport, commandOrUrl, envVars, remainingArgs);
        var webSuffix = webAdd ? "（web 远端连接器）" : string.Empty;
        try {
            var configStore = ResolveConfigStore(context);
            await configStore.AddServerAsync(name, entry, scope, context.CancellationToken).ConfigureAwait(false);
            var configPath = configStore.GetConfigPath(scope);
            TerminalHelper.WriteLine($"{TerminalColors.Success}已添加 {transport.ToUpperInvariant()} MCP 服务器 '{name}'{webSuffix} 到 {scope} 配置{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"配置文件: {configPath}");
            TerminalHelper.WriteLine("使用 /mcp reconnect " + name + " 连接服务器");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("添加MCP服务器", ex);
        }
    }

    /// <summary>
    /// --web（对齐 Claude Code 2.1.335 <c>mcp add --web</c>）：把 <c>/mcp add &lt;name&gt; &lt;url&gt; --web</c> 归一成远端连接器条目 ——
    /// 校验地址为 http/https、与 stdio 传输互斥；未显式给 -t 时补 -t http。返回 false 表示已报错。
    /// </summary>
    private static bool TryNormalizeWebAddArgs(string[] args, out string[] normalized, out bool webAdd) {
        normalized = args;
        webAdd = false;
        if (Array.IndexOf(args, "--web") < 0 || !JccFeatureFlags.McpAddWebEnabled)
            return true;

        var kept = new List<string>(args.Length);
        var hasTransport = false;
        var transportValue = string.Empty;
        for (var i = 0; i < args.Length; i++) {
            if (args[i] == "--web")
                continue;
            if ((args[i] is "-t" or "--transport") && i + 1 < args.Length) {
                hasTransport = true;
                transportValue = args[i + 1].ToLowerInvariant();
            }
            kept.Add(args[i]);
        }

        var url = kept.Count > 2 ? kept[2] : string.Empty;
        if (JccFeatureFlags.McpAddWebCheckEnabled) {
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}--web 需要 http:// 或 https:// 的远端地址: {url}{AnsiStyleEnumConstants.Reset}");
                return false;
            }
            if (hasTransport && transportValue == McpTransportType.Stdio.ToValue()) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}--web 是远端连接器，不能与 stdio 传输同用{AnsiStyleEnumConstants.Reset}");
                return false;
            }
        }
        if (!hasTransport && JccFeatureFlags.McpAddWebAutoEnabled) {
            kept.Add("-t");
            kept.Add(McpTransportType.Http.ToValue());
        }
        normalized = kept.ToArray();
        webAdd = true;
        return true;
    }

    private static void WriteAddServerUsage() {
        TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /mcp add <name> <command|url> [args...] [-t stdio|sse|http|websocket] [-s user|project] [-e KEY=VALUE]{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("示例:");
        TerminalHelper.WriteLine("  /mcp add myserver npx my-mcp-server");
        TerminalHelper.WriteLine("  /mcp add myserver npx my-mcp-server -t stdio -s user");
        TerminalHelper.WriteLine("  /mcp add sentry https://mcp.sentry.dev/mcp -t http -s project");
        TerminalHelper.WriteLine("  /mcp add sentry https://mcp.sentry.dev/mcp --web   （web 远端连接器：未给 -t 时自动按 http 添加）");
        TerminalHelper.WriteLine("  /mcp add myserver npx my-server -e API_KEY=xxx");
    }

    private static bool TryParseAddServerOptions(
        string[] args, out string transport, out string scope,
        out Dictionary<string, string> envVars, out List<string> remainingArgs) {
        remainingArgs = new List<string>();
        transport = McpTransportType.Stdio.ToValue();
        scope = AgentMemoryScope.Project.ToValue();
        envVars = new Dictionary<string, string>();

        for (var i = 3; i < args.Length; i++) {
            if (args[i] is "-t" or "--transport") {
                if (i + 1 >= args.Length) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}选项 {args[i]} 缺少取值（可选: stdio, sse, http, websocket）{AnsiStyleEnumConstants.Reset}");
                    return false;
                }
                transport = args[++i].ToLowerInvariant();
            } else if (args[i] is "-s" or "--scope") {
                if (i + 1 >= args.Length) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}选项 {args[i]} 缺少取值（可选: user, project）{AnsiStyleEnumConstants.Reset}");
                    return false;
                }
                scope = args[++i].ToLowerInvariant();
            } else if (args[i] is "-e" or "--env") {
                if (i + 1 >= args.Length) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}选项 {args[i]} 缺少取值（格式: KEY=VALUE）{AnsiStyleEnumConstants.Reset}");
                    return false;
                }
                var envPair = args[++i];
                var eqIdx = envPair.IndexOf('=');
                // 没有 '=' 的环境变量写进去也没人读，用户会以为服务端拿到了配置
                if (eqIdx <= 0) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}环境变量需 KEY=VALUE 形式: {envPair}{AnsiStyleEnumConstants.Reset}");
                    return false;
                }
                envVars[envPair[..eqIdx]] = envPair[(eqIdx + 1)..];
            } else {
                remainingArgs.Add(args[i]);
            }
        }
        return true;
    }

    private static bool ValidateAddServerScopeAndTransport(string transport, string scope) {
        if (McpTransportTypeExtensions.FromValue(transport) is null) {
            string[] validTransports = [McpTransportTypeEnumConstants.Stdio, McpTransportTypeEnumConstants.Sse, McpTransportTypeEnumConstants.Http, McpTransportTypeEnumConstants.WebSocket];
            TerminalHelper.WriteLine($"{TerminalColors.Error}不支持的传输类型: {transport}，支持: {string.Join(", ", validTransports)}{AnsiStyleEnumConstants.Reset}");
            return false;
        }
        if (!IsSupportedScope(scope)) {
            string[] validScopes = [AgentMemoryScopeEnumConstants.User, AgentMemoryScopeEnumConstants.Project];
            TerminalHelper.WriteLine($"{TerminalColors.Error}不支持的作用域: {scope}，支持: {string.Join(", ", validScopes)}{AnsiStyleEnumConstants.Reset}");
            return false;
        }
        return true;
    }

    private static McpServerConfigEntry BuildServerConfigEntry(
        string transport, string commandOrUrl, Dictionary<string, string> envVars, List<string> remainingArgs) {
        var isStdio = transport == McpTransportType.Stdio.ToValue();
        return new McpServerConfigEntry {
            Type = transport,
            Env = envVars.Count > 0 ? envVars : [],
            Command = isStdio ? commandOrUrl : null,
            Args = isStdio && remainingArgs.Count > 0 ? remainingArgs : [],
            Url = isStdio ? null : commandOrUrl,
        };
    }

    private static async Task RemoveServerAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /mcp remove <name> [-s user|project]{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /mcp [list|status|add|enable|disable|reconnect|remove] [args]");
            TerminalHelper.WriteLine("示例: /mcp remove myserver -s project");
            return;
        }

        var name = args[1];
        var scope = AgentMemoryScope.Project.ToValue();

        for (var i = 2; i < args.Length; i++) {
            if (args[i] is "-s" or "--scope") {
                if (i + 1 >= args.Length) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}选项 {args[i]} 缺少取值（可选: user, project）{AnsiStyleEnumConstants.Reset}");
                    return;
                }
                scope = args[++i].ToLowerInvariant();
            }
        }

        // 作用域拼错时会去读一个不存在的配置分区，回执「未找到服务器」把人引向错误方向
        if (!IsSupportedScope(scope)) {
            string[] validScopes = [AgentMemoryScopeEnumConstants.User, AgentMemoryScopeEnumConstants.Project];
            TerminalHelper.WriteLine($"{TerminalColors.Error}不支持的作用域: {scope}，支持: {string.Join(", ", validScopes)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        try {
            var store = ResolveConfigStore(context);
            var removed = await store.RemoveServerAsync(name, scope, context.CancellationToken).ConfigureAwait(false);
            if (removed) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已从 {scope} 配置中移除 MCP 服务器 '{name}'{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}在 {scope} 配置中未找到 MCP 服务器 '{name}'{AnsiStyleEnumConstants.Reset}");
                // 服务器可能添加在别的作用域（默认只查 project）：直接给出补上 -s 的完整命令，别让「列表里有、删不掉」劝退用户
                var allServers = await store.GetAllServersAsync(context.CancellationToken).ConfigureAwait(false);
                if (allServers.TryGetValue(name, out var located)
                    && !string.Equals(located.Scope, scope, StringComparison.OrdinalIgnoreCase)) {
                    TerminalHelper.WriteLine($"{TerminalColors.Muted}该服务器登记在 {located.Scope} 配置中 — 请改用 /mcp remove {name} -s {located.Scope}{AnsiStyleEnumConstants.Reset}");
                } else {
                    TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /mcp list 查看已配置的 MCP 服务器{AnsiStyleEnumConstants.Reset}");
                }
            }
        } catch (Exception ex) {
            ChatCommandBase.HandleError("移除MCP服务器", ex);
        }
    }

    private static async Task ReconnectServerAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /mcp reconnect <server-name>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /mcp [list|status|add|enable|disable|reconnect|remove] [args]");
            TerminalHelper.WriteLine("示例: /mcp reconnect myserver");
            return;
        }
        if (args.Length > 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[2..])}。用法: /mcp reconnect <server-name>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var serverName = args[1];
        if (ResolveMcpRegistry(context) is not { } mcpRegistry) {
            TerminalHelper.WriteLine("MCP 工具注册表不可用");
            return;
        }

        await ReconnectServerAsync(mcpRegistry, serverName, context.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>重连单个 MCP 服务器（TASK065 断层9 — registry 借用段提取，传参所有权转移）。</summary>
    private static async Task ReconnectServerAsync(IMcpToolRegistry mcpRegistry, string serverName, CancellationToken ct) {
        var client = await mcpRegistry.GetRemoteClientAsync(ClientId.From(serverName), ct).ConfigureAwait(false);
        if (client is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未找到 MCP 服务器: {serverName}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /mcp list 查看已配置的 MCP 服务器{AnsiStyleEnumConstants.Reset}");
            return;
        }

        try {
            if (client.IsConnected) {
                await client.DisconnectAsync(ct).ConfigureAwait(false);
            }

            await client.ConnectAsync(ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Success}已重连 MCP 服务器: {serverName}{AnsiStyleEnumConstants.Reset}");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("重连MCP服务器", ex);
        }
    }

    private static async Task ToggleServerAsync(ChatCommandContext context, string[] args, ToggleAction action) {
        var actionName = action == ToggleAction.On ? "enable" : "disable";
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /mcp {actionName} <server-name|all>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /mcp [list|status|add|enable|disable|reconnect|remove] [args]");
            TerminalHelper.WriteLine($"示例: /mcp {actionName} myserver 或 /mcp {actionName} all");
            return;
        }
        if (args.Length > 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[2..])}。用法: /mcp {actionName} <server-name|all>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var target = args[1];
        if (ResolveMcpRegistry(context) is not { } mcpRegistry) {
            TerminalHelper.WriteLine("MCP 工具注册表不可用");
            return;
        }

        var enable = action == ToggleAction.On;

        if (target.Equals("all", StringComparison.OrdinalIgnoreCase)) {
            await ToggleAllServersAsync(mcpRegistry, enable, context.CancellationToken).ConfigureAwait(false);
            return;
        }

        var targetClient = await mcpRegistry.GetRemoteClientAsync(ClientId.From(target), context.CancellationToken).ConfigureAwait(false);
        if (targetClient is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未找到 MCP 服务器: {target}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /mcp list 查看已配置的 MCP 服务器{AnsiStyleEnumConstants.Reset}");
            return;
        }

        try {
            if (enable && !targetClient.IsConnected) {
                await targetClient.ConnectAsync(context.CancellationToken).ConfigureAwait(false);
                TerminalHelper.WriteLine($"{TerminalColors.Success}已启用 MCP 服务器: {target}{AnsiStyleEnumConstants.Reset}");
            } else if (!enable && targetClient.IsConnected) {
                await targetClient.DisconnectAsync(context.CancellationToken).ConfigureAwait(false);
                TerminalHelper.WriteLine($"{TerminalColors.Success}已禁用 MCP 服务器: {target}{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine($"MCP 服务器 {target} 已{(enable ? "启用" : "禁用")}");
            }
        } catch (Exception ex) {
            ChatCommandBase.HandleError("MCP服务器操作", ex);
        }
    }

    private static IMcpServerConfigStore ResolveConfigStore(ChatCommandContext context) {
        return ChatCommandBase.GetService<IMcpServerConfigStore>(context, typeof(IMcpServerConfigStore))
            ?? throw new InvalidOperationException("[MCP008] MCP 配置存储服务未初始化");
    }

    /// <summary>启用/禁用全部 MCP 服务器（TASK065 断层9 — registry 借用段提取，传参所有权转移）。</summary>
    private static async Task ToggleAllServersAsync(IMcpToolRegistry mcpRegistry, bool enable, CancellationToken ct) {
        var remoteClients = await mcpRegistry.GetAllRemoteClientsAsync(ct).ConfigureAwait(false);
        foreach (var (clientId, client) in remoteClients) {
            try {
                if (enable && !client.IsConnected) {
                    await client.ConnectAsync(ct).ConfigureAwait(false);
                } else if (!enable && client.IsConnected) {
                    await client.DisconnectAsync(ct).ConfigureAwait(false);
                }
            } catch (Exception ex) {
                ChatCommandBase.HandleError($"{clientId}操作", ex);
            }
        }

        TerminalHelper.WriteLine($"{TerminalColors.Success}已{(enable ? "启用" : "禁用")}所有 MCP 服务器{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>已连接服务器内容收集（TASK065 断层9 — registry 借用段提取，传参所有权转移）。</summary>
    private static async Task AppendConnectedServersAsync(
        StringBuilder connectedContent, IMcpToolRegistry mcpRegistry, bool hasConfiguredServers, CancellationToken ct) {
        var remoteClients = await mcpRegistry.GetAllRemoteClientsAsync(ct).ConfigureAwait(false);

        if (remoteClients.Count > 0) {
            connectedContent.AppendLine("已连接的服务器:");
            foreach (var (clientId, client) in remoteClients) {
                await AppendConnectedClientAsync(connectedContent, clientId, client, ct).ConfigureAwait(false);
            }
        } else if (!hasConfiguredServers) {
            connectedContent.AppendLine("  当前无已连接的 MCP 服务器");
        }

        var localCount = await mcpRegistry.GetLocalToolCountAsync(ct).ConfigureAwait(false);
        var remoteCount = await mcpRegistry.GetRemoteClientCountAsync(ct).ConfigureAwait(false);
        connectedContent.AppendLine($"本地工具: {localCount} | 远程服务器: {remoteCount}");
    }

    /// <summary>MCP 配置文件只有用户级与项目级两处；local 虽属通用记忆作用域枚举，但没有独立 MCP 存储区，接受它会把项目级文件误报成 local。</summary>
    private static bool IsSupportedScope(string scope) =>
        AgentMemoryScopeExtensions.FromValue(scope) is AgentMemoryScope.User or AgentMemoryScope.Project;

    private static IMcpToolRegistry? ResolveMcpRegistry(ChatCommandContext context) {
        if (context.GetCommandServices().ToolRegistry is IMcpToolRegistry mcpRegistry) {
            return mcpRegistry;
        }

        return ChatCommandBase.GetService<IMcpToolRegistry>(context, typeof(IMcpToolRegistry));
    }

    private static void WriteHelp() {
        TerminalHelper.WriteLine("用法: /mcp [list|status|add|enable|disable|reconnect|remove|events] [args]");
        TerminalHelper.WriteLine("可用操作: list, status, add, enable, disable, reconnect, remove, events");
        TerminalHelper.WriteLine("示例: /mcp add myserver npx my-mcp-server -t stdio -s user");
        TerminalHelper.WriteLine("事件: /mcp events list [服务器] | /mcp events subscribe <服务器> <事件> <回调地址>");
    }

    private static async Task HandleEventsAsync(ChatCommandContext context, string[] args) {
        if (!JccFeatureFlags.McpEventsEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}MCP 事件订阅未开启（设置 JCC_MCP_EVENTS=1 启用）{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (ResolveMcpRegistry(context) is not { } registry) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}MCP 工具注册表不可用{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var clients = await registry.GetAllRemoteClientsAsync(context.CancellationToken).ConfigureAwait(false);
        var sub = args.Length > 1 ? ChatCommandBase.Unquote(args[1]).ToLowerInvariant() : "list";
        if (sub is CrudActionEnumConstants.List or CrudActionEnumConstants.Ls) {
            await ListEventsAsync(clients, args, context).ConfigureAwait(false);
            return;
        }
        if (sub.Equals("subscribe", StringComparison.Ordinal)) {
            await CreateEventSubscriptionAsync(clients, args, context).ConfigureAwait(false);
            return;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {sub}。用法: /mcp events [list [服务器]|subscribe <服务器> <事件> <回调地址>]{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task ListEventsAsync(IReadOnlyDictionary<ClientId, IMcpClient> clients, string[] args, ChatCommandContext context) {
        var only = args.Length > 2 ? ChatCommandBase.Unquote(args[2]) : null;
        var found = 0;
        foreach (var (clientId, client) in clients) {
            if (only is not null && !clientId.Value.Equals(only, StringComparison.OrdinalIgnoreCase)) continue;
            if (client is not IMcpEventClient eventClient) continue;
            var listed = await eventClient.ListEventsAsync(context.CancellationToken).ConfigureAwait(false);
            if (!listed.Success || listed.GetData().Count == 0) continue;
            found += listed.GetData().Count;
            TerminalHelper.WriteLine($"{clientId.Value} ({listed.GetData().Count}):");
            foreach (var info in listed.GetData())
                TerminalHelper.WriteLine($"  {info.Name} — {info.Description}");
        }
        if (found == 0)
            TerminalHelper.WriteLine($"{TerminalColors.Muted}没有可用事件（服务器需实现 MCP Events 扩展 events/list）{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task CreateEventSubscriptionAsync(IReadOnlyDictionary<ClientId, IMcpClient> clients, string[] args, ChatCommandContext context) {
        if (!JccFeatureFlags.McpEventsSubscribeEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}事件订阅子开关已关闭（JCC_MCP_EVENTS_SUBSCRIBE）{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (args.Length < 5) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /mcp events subscribe <服务器> <事件> <回调地址>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var serverName = ChatCommandBase.Unquote(args[2]);
        var eventName = ChatCommandBase.Unquote(args[3]);
        var callbackTarget = ChatCommandBase.Unquote(args[4]);
        var match = clients.FirstOrDefault(pair => pair.Key.Value.Equals(serverName, StringComparison.OrdinalIgnoreCase));
        if (match.Value is not IMcpEventClient eventClient) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未找到支持事件订阅的 MCP 服务器: {serverName}{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var result = await eventClient.CreateEventSubscriptionAsync(eventName, callbackTarget, context.CancellationToken).ConfigureAwait(false);
        if (!result.Success || result.GetData() is not { } subscription) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}订阅失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
            return;
        }
        TerminalHelper.WriteLine($"已订阅 {serverName} 事件 {subscription.EventName}（订阅 ID: {subscription.SubscriptionId}，回调: {subscription.Callback}）");
    }
}
