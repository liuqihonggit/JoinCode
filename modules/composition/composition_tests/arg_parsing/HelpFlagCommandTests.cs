namespace Composition.Tests.Commands;

/// <summary>
/// -h/--help 不能被当成业务参数/正文：会落盘的（/rename、/fork）、会调模型的（/btw、/analyze、/compact）、
/// 会执行代码或安装的（/execute、/install）都必须先回用法，不产生副作用。
/// </summary>
[Collection("command-output")]
public sealed class HelpFlagCommandTests {
    private static IChatCommand CreateCommand(string name) => name switch {
        "rename" => new RenameCommand(),
        "fork" => new ForkCommand(),
        "oauth-refresh" => new OauthRefreshCommand(),
        "btw" => new BtwCommand(),
        "analyze" => new AnalyzeCommand(),
        "execute" => new ExecuteCommand(),
        "install" => new InstallCommand(),
        "compact" => new CompactCommand(),
        "model" => new ModelCommand(),
        "resume" => new ResumeCommand(),
        "vendor" => new VendorCommand(),
        "sampling" => new SamplingCommand(),
        "add-dir" => new AddDirCommand(),
        "generate" => new GenerateCommand(),
        "ask" => new AskClarifyCommand(),
        "switch" => new SwitchCommand(),
        "agents" => new AgentsCommand(),
        "skills" => new SkillsCommand(),
        "tasks" => new TasksCommand(),
        "memory" => new MemoryCommand(),
        "stats" => new StatsCommand(),
        "session" => new SessionCommand(),
        "help" => new HelpCommand(),
        "workflows" => new WorkflowsCommand(),
        "plugin" => new PluginCommand(),
        "plan" => new PlanCommand(),
        "review" => new ReviewCommand(),
        "security-review" => new SecurityReviewCommand(),
        "eval-builder" => new EvalBuilderCommand(),
        "goal" => new GoalCommand(),
        "ultraplan" => new UltraplanCommand(),
        "login" => new LoginCommand(),
        "permissions" => new PermissionsCommand(),
        "exit" => new ExitCommand(),
        "env" => new EnvCommand(),
        "version" => new VersionCommand(),
        "context" => new ContextCommand(),
        "usage" => new UsageCommand(),
        "history" => new HistoryCommand(),
        "files" => new FilesCommand(),
        "summary" => new SummaryCommand(),
        "status" => new StatusCommand(),
        "clear" => new ClearCommand(),
        "trust" => new TrustCommand(),
        "upgrade" => new UpgradeCommand(),
        "reset-config" => new ResetConfigCommand(),
        "init" => new InitCommand(),
        "doctor" => new DoctorCommand(),
        "insights" => new InsightsCommand(),
        "thinkback" => new ThinkbackCommand(),
        "assistant" => new AssistantCommand(),
        "buddy" => new BuddyCommand(),
        "extra-usage" => new ExtraUsageCommand(),
        "rate-limit-options" => new RateLimitCommand(),
        "release-notes" => new ReleaseNotesCommand(),
        "fast" => new FastCommand(),
        "brief" => new BriefCommand(),
        "rewind" => new RewindCommand(),
        "proactive" => new ProactiveCommand(),
        "privacy-settings" => new PrivacySettingsCommand(),
        "config" => new ConfigCommand(),
        "theme" => new ThemeCommand(),
        "vim" => new VimCommand(),
        "code-index" => new CodeIndexCommand(),
        "diff" => new DiffCommand(),
        "worktree" => new WorktreeCommand(),
        "hooks" => new HooksCommand(),
        "install-github-app" => new InstallGitHubAppCommand(),
        "mcp" => new McpCommand(),
        "tools" => new ToolsCommand(),
        "simple" => new SimpleCommand(),
        "room" => new RoomCommand(),
        "chrome" => new ChromeCommand(),
        "desktop" => new DesktopCommand(),
        "ide" => new IdeCommand(),
        "mobile" => new MobileCommand(),
        "share" => new ShareCommand(),
        "stickers" => new StickersCommand(),
        "voice" => new VoiceCommand(),
        "copy" => new CopyCommand(),
        "debuglog" => new DebugLogCommand(),
        "diag" => new DiagCommand(),
        "heapdump" => new HeapdumpCommand(),
        "bridge" => new BridgeCommand(),
        "bridge-kick" => new BridgeKickCommand(),
        "peers" => new PeersCommand(),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [InlineData("rename", "用法: /rename <new-name>")]
    [InlineData("fork", "用法: /fork [name]")]
    [InlineData("oauth-refresh", "用法: /oauth-refresh [provider]")]
    [InlineData("btw", "用法: /btw <question>")]
    [InlineData("analyze", "用法: /analyze <代码>")]
    [InlineData("execute", "用法: /execute <C# 代码>")]
    [InlineData("install", "用法: /install <package-or-command>")]
    [InlineData("compact", "用法: /compact [自定义摘要指令]")]
    [InlineData("model", "用法: /model [list|model-id|default|info]")]
    [InlineData("resume", "用法: /resume [session-id]")]
    [InlineData("vendor", "用法: /vendor [list|provider|set provider]")]
    [InlineData("sampling", "用法: /sampling [温度] [最大Token|unset]")]
    [InlineData("add-dir", "用法: /add-dir <path> [--remember]")]
    [InlineData("generate", "用法: /generate <描述>")]
    [InlineData("ask", "用法: /ask [需求描述]")]
    [InlineData("switch", "用法: /switch [agentName|all]")]
    [InlineData("agents", "用法: /agents [list|info <name>|resume-all]")]
    [InlineData("skills", "用法: /skills [list|info <skill-name>|--tags] [--tag <标签>] [--search <关键字>] [--page <页码>] [--page-size <条数>]")]
    [InlineData("tasks", "用法: /tasks [list|kill|detail|create|update|complete|todo]")]
    [InlineData("stats", "用法: /stats [--today|--total|--7d|--30d|--all|--session]")]
    [InlineData("session", "用法: /session [list|resume|delete] [id]")]
    [InlineData("help", "用法: /help [命令|关键词|all [页码]]")]
    [InlineData("workflows", "用法: /workflows [list|run|resume|status] [name]")]
    [InlineData("plugin", "用法: /plugin [list|install|enable|disable|uninstall|reload|validate] [name]")]
    [InlineData("plan", "用法: /plan [on|off|status|open] [描述]")]
    [InlineData("review", "用法: /review [pr-number] [--fish 3|1] [--stack] [--comment]")]
    [InlineData("security-review", "用法: /security-review [--fish 3|1]")]
    [InlineData("eval-builder", "用法: /eval-builder [--limit 5]")]
    [InlineData("goal", "用法: /goal <目标>")]
    [InlineData("ultraplan", "用法: /ultraplan <goal>")]
    [InlineData("login", "用法: /login [provider] [--oauth] | /login status")]
    [InlineData("permissions", "用法: /permissions [list|add|remove|clear|workspace|pending] [args]")]
    [InlineData("exit", "用法: /exit")]
    [InlineData("env", "用法: /env [filter]")]
    [InlineData("version", "用法: /version")]
    [InlineData("context", "用法: /context")]
    [InlineData("usage", "用法: /usage")]
    [InlineData("history", "用法: /history")]
    [InlineData("files", "用法: /files")]
    [InlineData("summary", "用法: /summary")]
    [InlineData("status", "用法: /status")]
    [InlineData("clear", "用法: /clear")]
    [InlineData("trust", "用法: /trust [list|add|remove|clear]")]
    [InlineData("upgrade", "用法: /upgrade [check|force|download|apply|auto]")]
    [InlineData("reset-config", "用法: /reset-config [all|auth|settings|trust|onboarding] [--yes]")]
    [InlineData("init", "用法: /init [quick]")]
    [InlineData("doctor", "用法: /doctor [params [域] [页码]]")]
    [InlineData("insights", "用法: /insights [stats|deep|report]")]
    [InlineData("thinkback", "用法: /thinkback [count]")]
    [InlineData("assistant", "用法: /assistant [on|off|status]")]
    [InlineData("buddy", "用法: /buddy")]
    [InlineData("extra-usage", "用法: /extra-usage")]
    [InlineData("rate-limit-options", "用法: /rate-limit-options [show]")]
    [InlineData("release-notes", "用法: /release-notes [version]")]
    [InlineData("fast", "用法: /fast [on|off]")]
    [InlineData("brief", "用法: /brief [on|off]")]
    [InlineData("rewind", "用法: /rewind [last|<n>|all]")]
    [InlineData("proactive", "用法: /proactive [on|off|pause|resume|status]")]
    [InlineData("privacy-settings", "用法: /privacy-settings [show|telemetry on|off|analytics on|off|crash-reports on|off]")]
        [InlineData("config", "用法: /config [list|get|set|remove|where|check|guide] [key] [value]")]
    [InlineData("theme", "用法: /theme [dark|light|auto|dark-daltonized|light-daltonized|dark-ansi|light-ansi|catppuccin|tokyo-night|nord|rose-pine|gruvbox]")]
    [InlineData("vim", "用法: /vim [on|off]")]
    [InlineData("code-index", "用法: /code-index")]
    [InlineData("diff", "用法: /diff [files|cached]")]
    [InlineData("worktree", "用法: /worktree [list|create|status|remove|cleanup] [options]")]
    [InlineData("hooks", "用法: /hooks [list|add|remove|test] [args]")]
    [InlineData("install-github-app", "用法: /install-github-app")]
    [InlineData("mcp", "用法: /mcp [list|status|add|enable|disable|reconnect|remove|events] [args]")]
    [InlineData("tools", "用法: /tools [关键词]")]
    [InlineData("simple", "用法: /simple")]
    [InlineData("room", "用法: /room [init|new|ls|in|out|say|log|who|topup|rejoin|model|help]")]
    [InlineData("chrome", "用法: /chrome [connect|disconnect|install|toggle|status]")]
    [InlineData("desktop", "用法: /desktop")]
    [InlineData("ide", "用法: /ide [detect|connect|disconnect|status|open]")]
    [InlineData("mobile", "用法: /mobile [start|stop|url]")]
    [InlineData("share", "用法: /share")]
    [InlineData("stickers", "用法: /stickers")]
    [InlineData("voice", "用法: /voice [on|off|status]")]
    [InlineData("copy", "用法: /copy [N|code]")]
    [InlineData("debuglog", "用法: /debuglog [-a|-e|-w|-i|-p|-l|-c]")]
    [InlineData("diag", "用法: /diag [recent|fence <name>|ack <id>|detail <id>]")]
    [InlineData("heapdump", "用法: /heapdump")]
    [InlineData("bridge", "用法: /bridge [qr|sessions|status|connect|disconnect]")]
    [InlineData("bridge-kick", "用法: /bridge-kick [session-id]")]
    [InlineData("peers", "用法: /peers")]
    public async Task Execute_HelpFlag_ShowsUsageWithoutSideEffect(string commandName, string expectedUsage) {
        var context = CommandTestHarness.CreateContext(CommandTestHarness.CreateServices(), arguments: "--help");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => CreateCommand(commandName).ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain(expectedUsage);
        output.Should().NotContain("失败:", "求帮助不应进入业务执行并报错");
    }

    [Theory]
    [InlineData("tasks", "list --help", "用法: /tasks list")]
    [InlineData("tasks", "kill --help", "用法: /tasks kill <id>")]
    [InlineData("tasks", "detail --help", "用法: /tasks detail <id>")]
    [InlineData("tasks", "complete --help", "用法: /tasks complete <id>")]
    [InlineData("tasks", "todo --help", "用法: /tasks todo")]
    [InlineData("agents", "list --help", "用法: /agents list")]
    [InlineData("agents", "resume-all --help", "用法: /agents resume-all")]
    [InlineData("permissions", "remove --help", "用法: /permissions remove <agent-pattern>")]
    [InlineData("permissions", "clear --help", "用法: /permissions clear")]
    [InlineData("permissions", "workspace --help", "用法: /permissions workspace [list|add|remove|clear] [path]")]
    [InlineData("permissions", "workspace add --help", "用法: /permissions workspace add <path>")]
    [InlineData("permissions", "workspace remove --help", "用法: /permissions workspace remove <path>")]
    [InlineData("permissions", "workspace clear --help", "用法: /permissions workspace clear")]
    [InlineData("trust", "add --help", "用法: /trust [list|add|remove|clear]")]
    [InlineData("session", "list --help", "用法: /session list")]
    [InlineData("skills", "list --help", "用法: /skills list")]
    [InlineData("plugin", "list --help", "用法: /plugin list")]
    [InlineData("workflows", "list --help", "用法: /workflows list")]
    [InlineData("mcp", "list --help", "用法: /mcp list")]
    [InlineData("mcp", "status --help", "用法: /mcp status")]
    [InlineData("memory", "list --help", "用法: /memory list [类型]")]
    [InlineData("memory", "db --help", "用法: /memory db [类型]")]
    [InlineData("memory", "edit --help", "用法: /memory edit <编号>")]
    [InlineData("memory", "open --help", "用法: /memory open")]
    [InlineData("memory", "stats --help", "用法: /memory stats")]
    [InlineData("memory", "health --help", "用法: /memory health")]
    [InlineData("memory", "cleanup --help", "用法: /memory cleanup [--archive-days N] [--delete-days N]")]
    [InlineData("memory", "search --help", "用法: /memory search <关键词> [--type <类型>]")]
    [InlineData("memory", "add --help", "用法: /memory add <内容>")]
    [InlineData("room", "new --help", "用法: /room [init|new|ls|in|out|say|log|who|topup|rejoin|model|help]")]
    public async Task Execute_SubCommandHelpFlag_ShowsUsageWithoutSideEffect(string commandName, string args, string expectedUsage) {
        var context = CommandTestHarness.CreateContext(CommandTestHarness.CreateServices(), arguments: args);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => CreateCommand(commandName).ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain(expectedUsage);
        output.Should().NotContain("失败:", "子命令求帮助不应进入业务执行并报错");
    }

    [Theory]
    [InlineData("rename", "--force", "会话已重命名")]
    [InlineData("fork", "-x", "已创建对话分支")]
    [InlineData("oauth-refresh", "--force", "无已存储的 Token")]
    public async Task Execute_UnknownOption_RejectedWithoutSideEffect(string commandName, string option, string sideEffectText) {
        var context = CommandTestHarness.CreateContext(CommandTestHarness.CreateServices(), arguments: option);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => CreateCommand(commandName).ExecuteAsync(context));

        output.Should().Contain($"未知选项: {option}");
        output.Should().Contain("用法:");
        output.Should().NotContain(sideEffectText, "伪选项不能被当成名称执行");
    }
}
