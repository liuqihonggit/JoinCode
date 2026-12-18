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
        "stats" => new StatsCommand(),
        "session" => new SessionCommand(),
        "help" => new HelpCommand(),
        "workflows" => new WorkflowsCommand(),
        "plugin" => new PluginCommand(),
        "plan" => new PlanCommand(),
        "review" => new ReviewCommand(),
        "security-review" => new SecurityReviewCommand(),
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
    [InlineData("skills", "用法: /skills [list|info <skill-name>]")]
    [InlineData("tasks", "用法: /tasks [list|kill|detail|create|update|complete|todo]")]
    [InlineData("stats", "用法: /stats [--today|--total|--7d|--30d|--all|--session]")]
    [InlineData("session", "用法: /session [list|resume|delete] [id]")]
    [InlineData("help", "用法: /help [命令|关键词|all [页码]]")]
    [InlineData("workflows", "用法: /workflows [list|run|status] [name]")]
    [InlineData("plugin", "用法: /plugin [list|install|enable|disable|uninstall] [name]")]
    [InlineData("plan", "用法: /plan [on|off|status|open] [描述]")]
    [InlineData("review", "用法: /review [pr-number]")]
    [InlineData("security-review", "用法: /security-review")]
    [InlineData("goal", "用法: /goal [初始提示]")]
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
    public async Task Execute_HelpFlag_ShowsUsageWithoutSideEffect(string commandName, string expectedUsage) {
        var context = CommandTestHarness.CreateContext(CommandTestHarness.CreateServices(), arguments: "--help");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => CreateCommand(commandName).ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain(expectedUsage);
        output.Should().NotContain("失败:", "求帮助不应进入业务执行并报错");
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
