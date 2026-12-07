namespace JoinCode.App.Modules;

/// <summary>
/// CLI 模块 — 注册 CLI 专属服务（预览模式等条件注册）
/// </summary>
[AppModule]
public sealed class CliModule : IAppModule {
    /// <summary>注册 CLI 专属服务（交互服务、斜杠命令注册表、命令门面、命令服务聚合）</summary>
    /// <param name="services">服务集合</param>
    /// <param name="context">模块上下文（含命令行选项和配置）</param>
    public void ConfigureServices(IServiceCollection services, AppModuleContext context) {
        // IInteractiveService → TerminalInteractiveService 由 services/cli.yaml 清单注册
        // ChatCommandRegistry / ICmdMap / CommandServices — 由 services/cli.yaml 的 CliParts 工厂零件声明（ADR 0183）
        // ISlashCommandRegistry 别名 → ChatCommandRegistry 由 services/di.yaml 的 slash-commands 场景声明（ADR 0182）
        services.AddJoinCodeCompositionScenarioServices("slash-commands");
    }

    /// <summary>模块异步初始化 — 将 ExposeToMcp=true 的斜杠命令注册为 MCP 工具（通过 SlashToMcpAdapter 包装）</summary>
    /// <param name="services">已构建的服务提供者</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步初始化操作的任务</returns>
    public async Task ConfigureAsync(IServiceProvider services, CancellationToken ct) {
        // SkipChatServices 时跳过斜杠命令注册 — jcc gh/mcp_call 等元命令不需要斜杠命令
        var options = services.GetService<CommandLineOptions>();
        if (options?.Skip.ChatServices ?? false)
            return;

        // 将 ExposeToMcp=true 的斜杠命令注册为 MCP 工具（通过 SlashToMcpAdapter 包装）
        // 这样 LLM 能通过现有 MCP 管线发现和调用斜杠命令
        var commandRegistry = services.GetService<ISlashCommandRegistry>();
        var toolRegistry = services.GetService<IToolRegistry>();
        if (commandRegistry is not null && toolRegistry is not null) {
            foreach (var kvp in commandRegistry.GetAllCommands()) {
                if (kvp.Value is ChatCommandBase { ExposeToMcp: true } cmd) {
                    var adapter = new SlashToMcpAdapter(cmd, services, cmd.Kind);
                    await toolRegistry.RegisterToolAsync(adapter, ct).ConfigureAwait(false);
                }
            }
        }
    }
}