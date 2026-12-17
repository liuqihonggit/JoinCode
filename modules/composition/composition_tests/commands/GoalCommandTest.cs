namespace Composition.Tests.Commands;

/// <summary>
/// /goal 命令单元测试 — 覆盖引擎缺失降级/空参(无目标启动 GoalSpec 收集/有目标显示状态)/
/// pause/resume/clear 生命周期(含别名族)/带初始提示与约束预算启动/StartAsync 异常收敛/
/// --cron 定时模式(注册任务/存储缺失/表达式缺失)/registry 优先路径(列表/收集/生命周期)/
/// ParseGoalArgs 参数解析纯函数/元数据一致性
/// <para>GoalEngine/GoalRegistry/CronTaskStore 用 Moq 桩经 CommandServices 可选字段注入</para>
/// </summary>
[Collection("command-output")]
public sealed class GoalCommandTest {
    /// <summary>剥离 ANSI 转义序列 — 目标状态渲染带颜色码,断言基于纯文本</summary>
    private static string StripAnsi(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"\x1B\[[0-9;]*m", string.Empty);

    private static GoalState Goal(
        string id = "goal-1",
        string objective = "优化启动性能",
        GoalStatus status = GoalStatus.Pursuing) => new() {
        GoalId = id,
        Objective = objective,
        Status = status,
        TokensUsed = 500,
        TurnsCompleted = 3,
        TokenBudget = 1000,
        Constraints = ["不许改公共 API"],
        CreatedAt = DateTime.UtcNow.AddMinutes(-10),
    };

    /// <summary>构造 GoalEngine 桩 — StartAsync 返回运行中目标,生命周期方法空实现</summary>
    private static Mock<IGoalEngine> CreateEngine(GoalState? currentState = null) {
        var engine = new Mock<IGoalEngine>();
        engine.Setup(e => e.CurrentState).Returns(currentState);
        engine.Setup(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Goal());
        engine.Setup(e => e.PauseAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        engine.Setup(e => e.ResumeAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        engine.Setup(e => e.ClearAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        engine.Setup(e => e.ResetAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        engine.Setup(e => e.RehydrateAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>())).Returns(Task.CompletedTask);
        return engine;
    }

    private static (GoalCommand Command, ChatCommandContext Context) Arrange(
        string arguments = "",
        Mock<IGoalEngine>? engine = null,
        Mock<IGoalRegistry>? registry = null,
        Mock<ICronTaskStore>? cronStore = null,
        bool interactive = true) {
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
            GoalEngine = engine?.Object,
            GoalRegistry = registry?.Object,
            CronTaskStore = cronStore?.Object,
        };
        var context = new ChatCommandContext {
            Arguments = arguments,
            SessionId = "test-session",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(commandServices),
            Prompt = interactive ? _ => "" : null,
            ReadPassword = interactive ? _ => "" : null,
        };
        return (new GoalCommand(), context);
    }

    [Fact]
    public async Task Execute_WithoutEngineOrRegistry_ShowsError() {
        var (cmd, context) = Arrange(arguments: "--status");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("错误: 目标引擎未注册", "引擎与注册表均缺失应明确报错");
    }

    [Fact]
    public async Task Execute_EmptyArgs_NoCurrentGoal_StartsGoalSpecCollection() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.RehydrateAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()), Times.Once,
            "空参应先尝试从持久化恢复目标");
        engine.Verify(e => e.StartAsync(
            It.Is<string>(p => p.Contains("GoalSpec") && p.Contains("6 个字段") && p.Contains("复述")),
            It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once,
            "无当前目标应启动 GoalSpec 收集流程");
        output.Should().Contain("◎ /goal active — GoalSpec 收集模式");
        output.Should().Contain("  LLM 将逐个询问目标规格字段，收集完成后开始自主工作。");
        output.Should().Contain("◎ /goal 已启动");
        output.Should().Contain("  ID: goal-1", "收集模式启动只渲染紧凑状态，不把内部收集提示词当目标展示");
    }

    [Fact]
    public async Task Execute_EmptyArgs_NoInteractiveChannel_DoesNotStartGoalAndGuides() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "", engine: engine, interactive: false);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "一次性非交互进程无法持续驱动目标，不能报已启动后随进程退出");
        output.Should().Contain("当前没有交互式会话");
        output.Should().Contain("请在交互式终端运行 /goal");
        output.Should().NotContain("/goal 已启动");
    }

    [Fact]
    public async Task Execute_GoalViaRegistry_NoInteractiveChannel_DoesNotStart() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        registry.Setup(r => r.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Goal());
        var (cmd, context) = Arrange(arguments: "", registry: registry, interactive: false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        registry.Verify(r => r.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
        output.Should().Contain("当前没有交互式会话");
        output.Should().NotContain("/goal 已启动");
    }

    [Fact]
    public void ParseGoalArgs_UnknownDoubleDashOption_ReportsError() {
        var parsed = GoalCommand.ParseGoalArgs("--bad 优化性能");

        parsed.Error.Should().Contain("未知选项: --bad");
        parsed.Objective.Should().Be("优化性能", "拼错的选项不能被吞进目标文本后偷偷启动自主循环");
    }

    [Fact]
    public async Task Execute_UnknownOption_DoesNotStartGoal() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "--bad 优化性能", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        output.Should().Contain("未知选项: --bad");
        output.Should().NotContain("/goal 已启动");
    }

    [Fact]
    public async Task Execute_EmptyArgs_WithCurrentGoal_ShowsStatusOnly() {
        var engine = CreateEngine(currentState: Goal());
        var (cmd, context) = Arrange(arguments: "", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
        var clean = StripAnsi(output);

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "已有目标时不应重复启动收集");
        clean.Should().Contain("◎ /goal 运行中");
        output.Should().Contain("  目标: 优化启动性能");
        output.Should().Contain("  ID: goal-1");
        clean.Should().Contain("  状态: 运行中");
        output.Should().Contain("  轮数: 3");
        output.Should().Contain("  Token: 500 / 1000", "状态应渲染目标全貌");
        output.Should().Contain("  约束: 不许改公共 API");
    }

    [Fact]
    public async Task Execute_StatusDisplay_TruncatesMultilineObjectiveToFirstLine() {
        var longObjective = "你需要向用户收集目标规格（GoalSpec），逐个询问以下 6 个字段。\n## 字段说明\n1. **目标 (Outcome)**";
        var engine = CreateEngine(currentState: Goal(objective: longObjective));
        var (cmd, context) = Arrange(arguments: "", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("  目标: 你需要向用户收集目标规格（GoalSpec），逐个询问以下 6 个字段。");
        output.Should().NotContain("## 字段说明", "多行内部收集提示词只展示首行，不得整段灌屏");
    }

    [Fact]
    public async Task Execute_Pause_PausesGoal() {
        var engine = CreateEngine(currentState: Goal(status: GoalStatus.Pursuing));
        var (cmd, context) = Arrange(arguments: "pause", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.PauseAsync(It.IsAny<CancellationToken>()), Times.Once, "pause 应暂停目标");
        output.Should().Contain("◎ /goal 已暂停");
    }

    [Fact]
    public async Task Execute_Pause_WithoutGoal_ShowsNoGoalMessage() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "pause", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有进行中的目标，无法暂停", "无目标不能报「已暂停」假回执");
        engine.Verify(e => e.PauseAsync(It.IsAny<CancellationToken>()), Times.Never, "无目标不应调用暂停");
    }

    [Fact]
    public async Task Execute_Resume_RehydratesThenResumes() {
        // rehydrate 把持久化状态装回运行态 —— mock 用可变状态模拟
        GoalState? state = null;
        var engine = new Mock<IGoalEngine>();
        engine.Setup(e => e.CurrentState).Returns(() => state);
        engine.Setup(e => e.RehydrateAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .Callback(() => state = Goal(status: GoalStatus.Paused))
            .Returns(Task.CompletedTask);
        engine.Setup(e => e.ResumeAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var (cmd, context) = Arrange(arguments: "resume", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.RehydrateAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()), Times.Once,
            "无当前目标时 resume 应先恢复持久化状态");
        engine.Verify(e => e.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once, "resume 应恢复目标");
        output.Should().Contain("◎ /goal 已恢复");
    }

    [Fact]
    public async Task Execute_Resume_WithoutGoal_ShowsNoGoalMessage() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "resume", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有进行中的目标，无法恢复");
        engine.Verify(e => e.ResumeAsync(It.IsAny<CancellationToken>()), Times.Never, "无目标不应调用恢复");
    }

    [Fact]
    public async Task Execute_Resume_WhenRunning_DoesNotClaimResumed() {
        var engine = CreateEngine(currentState: Goal(status: GoalStatus.Pursuing));
        var (cmd, context) = Arrange(arguments: "resume", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无需恢复", "未暂停的目标不报「已恢复」");
        engine.Verify(e => e.ResumeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("stop")]
    [InlineData("off")]
    [InlineData("cancel")]
    public async Task Execute_ClearFamily_ClearsGoal(string arguments) {
        var engine = CreateEngine(currentState: Goal());
        var (cmd, context) = Arrange(arguments: arguments, engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.ClearAsync(It.IsAny<CancellationToken>()), Times.Once,
            $"{arguments} 应清除目标(语义等价别名族)");
        output.Should().Contain("目标已清除");
    }

    [Fact]
    public async Task Execute_Clear_WithoutGoal_DoesNotClaimCleared() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "clear", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有进行中的目标，无法清除", "无目标不能报「目标已清除」假回执");
        output.Should().NotContain("目标已清除");
        engine.Verify(e => e.ClearAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_Reset_ResetsSameGoalInsteadOfClearing() {
        var engine = CreateEngine(currentState: Goal(status: GoalStatus.Paused));
        var (cmd, context) = Arrange(arguments: "reset", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.ResetAsync(It.IsAny<CancellationToken>()), Times.Once,
            "reset 是同一目标回到第一步，不是 clear 别名");
        engine.Verify(e => e.ClearAsync(It.IsAny<CancellationToken>()), Times.Never,
            "reset 不能清掉目标");
        output.Should().Contain("◎ /goal 已重置（同一目标从第一步重新开始）");
        output.Should().NotContain("目标已清除");
    }

    [Fact]
    public async Task Execute_Reset_WithoutGoal_ShowsNoGoalMessage() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "reset", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有进行中的目标，无法重置");
        engine.Verify(e => e.ResetAsync(It.IsAny<CancellationToken>()), Times.Never, "无目标不应调用重置");
    }

    [Fact]
    public async Task Execute_RegistryReset_ResetsViaRegistry() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Goal(status: GoalStatus.Paused)]);
        registry.Setup(r => r.ResetAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var (cmd, context) = Arrange(arguments: "reset", registry: registry);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        registry.Verify(r => r.SetSessionId("test-session"), Times.Once,
            "registry 模式必须把当前会话绑定给注册表，否则持久化目标读不到");
        registry.Verify(r => r.RehydrateAllAsync(It.IsAny<CancellationToken>()), Times.Once,
            "reset 前必须先恢复持久化目标");
        registry.Verify(r => r.ResetAsync(It.IsAny<CancellationToken>()), Times.Once,
            "registry 模式 reset 应委托注册表");
        registry.Verify(r => r.ClearAsync(It.IsAny<CancellationToken>()), Times.Never);
        output.Should().Contain("◎ /goal 已重置（同一目标从第一步重新开始）");
    }

    [Fact]
    public async Task Execute_Reset_ShowsTargetSummaryAndNextStep() {
        var engine = CreateEngine(currentState: Goal(status: GoalStatus.Unmet));
        var (cmd, context) = Arrange(arguments: "reset", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("  目标: 优化启动性能", "回执要让用户确认重置的是哪个目标");
        output.Should().Contain("  ID: goal-1", "回执带目标 ID，避免多目标时张冠李戴");
        output.Should().Contain("继续发消息即从第一步推进", "回执告诉用户重置后怎么继续");
    }

    [Fact]
    public async Task Execute_Status_ShowsNextStepHintForCurrentStatus() {
        var engine = CreateEngine(currentState: Goal(status: GoalStatus.Paused));
        var (cmd, context) = Arrange(arguments: "status", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("  下一步:", "状态展示应给出与当前状态匹配的下一步操作");
        output.Should().Contain("/goal resume 恢复执行");
        output.Should().Contain("/goal reset 从第一步重来");
    }

    [Fact]
    public async Task Execute_Clear_HintsResetForRestart() {
        var engine = CreateEngine(currentState: Goal());
        var (cmd, context) = Arrange(arguments: "clear", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("目标已清除");
        output.Should().Contain("/goal reset", "清除不可恢复，回执要提示只想重来时该用 reset");
        output.Should().Contain("不可恢复");
    }

    [Fact]
    public async Task Execute_TypoLifecycleSubcommand_SuggestsAndDoesNotStartNewGoal() {
        var engine = CreateEngine();
        var (cmd, context) = Arrange(arguments: "rest", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知子命令: rest");
        output.Should().Contain("/goal reset");
        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "拼错子命令不得被当成目标描述启动新目标");
    }

    [Fact]
    public async Task Execute_WithObjective_ConstraintAndBudget_ParsedIntoStart() {
        var engine = CreateEngine();
        var (cmd, context) = Arrange(
            arguments: "--constraint '不许改配置' --budget 5000 优化性能",
            engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.StartAsync(
            It.Is<string>(p => p.Contains("优化性能")),
            It.IsAny<List<string>?>(),
            It.Is<int?>(b => b == 5000),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once, "--budget 应解析传入启动参数");
        output.Should().Contain("  初始提示: 优化性能");
        output.Should().Contain("  预填约束: 不许改配置", "引号约束应被剥离引号解析");
        output.Should().Contain("  预算: 5000 Token");
    }

    /// <summary>生产 bug 修复(TASK065 第五波): usage 文档形态 "/goal [初始提示] [--constraint ...] [--budget N]"
    /// 目标在前 — 选项解析应为位置无关剥离,objective 纯净不含选项原文,约束与预算正常提取传 StartAsync。</summary>
    [Fact]
    public async Task Execute_ObjectiveFirstDocForm_PassesCleanObjectiveToStart() {
        var engine = CreateEngine();
        var (cmd, context) = Arrange(
            arguments: "优化性能 --constraint '不许改配置' --budget 5000",
            engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.StartAsync(
            It.Is<string>(p => p.Contains("优化性能") && !p.Contains("--constraint") && !p.Contains("--budget")),
            It.IsAny<List<string>?>(),
            It.Is<int?>(b => b == 5000),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once,
            "目标在前的文档形态应剥离选项后传纯净 objective");
        output.Should().Contain("  初始提示: 优化性能", "初始提示不应混入选项原文");
        output.Should().Contain("  预填约束: 不许改配置");
        output.Should().Contain("  预算: 5000 Token");
    }

    [Fact]
    public async Task Execute_StartFailure_ConvergesToErrorHint() {
        var engine = CreateEngine();
        engine.Setup(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("goal already running"));
        var (cmd, context) = Arrange(arguments: "新目标", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("StartAsync 异常应收敛为错误提示而非向上抛出");
        output.Should().Contain("目标执行失败: goal already running");
    }

    [Fact]
    public async Task Execute_CronGoal_RegistersCronTask() {
        var engine = CreateEngine();
        var cronStore = new Mock<ICronTaskStore>();
        cronStore.Setup(s => s.AddTaskAsync(It.IsAny<CreateCronTaskRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CronTask {
                Id = "cron-1",
                CronExpression = "*/5 * * * *",
                Prompt = "每五分钟检查构建",
                CreatedAt = 1000,
                IsRecurring = true,
                IsDurable = true,
            });
        var (cmd, context) = Arrange(
            arguments: "--cron '*/5 * * * *' 每五分钟检查构建",
            engine: engine,
            cronStore: cronStore);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        cronStore.Verify(s => s.AddTaskAsync(
            It.Is<CreateCronTaskRequest>(r =>
                r.CronExpression == "*/5 * * * *"
                && r.Prompt == "每五分钟检查构建"
                && r.IsRecurring
                && r.IsDurable),
            It.IsAny<CancellationToken>()), Times.Once, "cron 模式应注册重复且持久的定时任务");
        output.Should().Contain("定时目标已注册");
        output.Should().Contain("  Cron: */5 * * * *");
        output.Should().Contain("  目标: 每五分钟检查构建");
        output.Should().Contain("  任务ID: cron-1");
    }

    [Fact]
    public async Task Execute_CronGoal_WithoutStore_ShowsError() {
        var engine = CreateEngine();
        var (cmd, context) = Arrange(
            arguments: "--cron */5 * * * * 描述",
            engine: engine,
            cronStore: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("错误: Cron 任务存储未注册", "存储缺失应明确报错");
    }

    [Fact]
    public async Task Execute_CronGoal_IncompleteExpression_ShowsError() {
        var engine = CreateEngine();
        var cronStore = new Mock<ICronTaskStore>();
        var (cmd, context) = Arrange(
            arguments: "--cron */5 * *",
            engine: engine,
            cronStore: cronStore);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("错误: 定时模式需要指定 Cron 表达式",
            "不足 5 字段的 cron 表达式应提示错误");
        cronStore.Verify(s => s.AddTaskAsync(It.IsAny<CreateCronTaskRequest>(), It.IsAny<CancellationToken>()), Times.Never,
            "表达式不完整时不应注册任务");
    }

    [Fact]
    public async Task Execute_CronGoal_InvalidExpression_ShowsFriendlyError() {
        var cronStore = new Mock<ICronTaskStore>();
        cronStore.Setup(s => s.AddTaskAsync(It.IsAny<CreateCronTaskRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("Invalid cron expression", "request"));
        var (cmd, context) = Arrange(
            arguments: "--cron abc def ghi jkl mno 测试目标",
            engine: CreateEngine(),
            cronStore: cronStore);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("无效的 Cron 表达式: abc def ghi jkl mno");
        output.Should().Contain("格式: 分 时 日 月 周");
        output.Should().NotContain("Invalid cron expression", "存储层的英文异常不能直接漏给用户");
        output.Should().NotContain("定时目标已注册", "非法表达式不能报注册成功");
    }

    [Fact]
    public async Task Execute_RegistryPreferred_EmptyGoals_StartsCollectionViaRegistry() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GoalState>());
        registry.Setup(r => r.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Goal());
        var engine = CreateEngine();
        var (cmd, context) = Arrange(arguments: "", engine: engine, registry: registry);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        registry.Verify(r => r.RehydrateAllAsync(It.IsAny<CancellationToken>()), Times.Once,
            "registry 模式应先恢复全部持久化目标");
        registry.Verify(r => r.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Once,
            "无活跃目标应经 registry 启动 GoalSpec 收集");
        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "registry 存在时应优先走 registry 路径");
        output.Should().Contain("◎ /goal active — GoalSpec 收集模式");
    }

    [Fact]
    public async Task Execute_RegistryPreferred_ActiveGoals_ShowsGoalsList() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GoalState> {
                Goal(id: "goal-1", objective: "重构模块A"),
                Goal(id: "goal-2", objective: "修复内存泄漏", status: GoalStatus.Paused),
            });
        var (cmd, context) = Arrange(arguments: "", registry: registry);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
        var clean = StripAnsi(output);

        result.ShouldContinue.Should().BeTrue();
        clean.Should().Contain("◎ 活跃目标列表 (2)");
        clean.Should().Contain("  [goal-1] 重构模块A — 运行中");
        clean.Should().Contain("  [goal-2] 修复内存泄漏 — 已暂停", "列表应渲染每个目标的运行状态");
    }

    [Fact]
    public async Task Execute_RegistryPause_PausesViaRegistry() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Goal()]);
        registry.Setup(r => r.PauseAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var (cmd, context) = Arrange(arguments: "pause", registry: registry);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        registry.Verify(r => r.PauseAsync(It.IsAny<CancellationToken>()), Times.Once,
            "registry 模式 pause 应委托注册表");
        output.Should().Contain("◎ /goal 已暂停");
    }

    [Fact]
    public async Task Execute_RegistryPause_WithoutGoals_ShowsNoGoalMessage() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        registry.Setup(r => r.PauseAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var (cmd, context) = Arrange(arguments: "pause", registry: registry);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有进行中的目标，无法暂停");
        registry.Verify(r => r.PauseAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_StatusArg_ShowsStatusWithoutStartingGoal() {
        var engine = CreateEngine(currentState: Goal());
        var (cmd, context) = Arrange(arguments: "status", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "/goal status 是只读查询，不能启动新的 GoalSpec 收集");
        output.Should().Contain("  目标: 优化启动性能", "status 应显示当前目标而不是把 status 当初始提示");
        output.Should().Contain("  ID: goal-1");
    }

    [Fact]
    public async Task Execute_StatusArg_NoGoal_DoesNotStartCollection() {
        var engine = CreateEngine(currentState: null);
        var (cmd, context) = Arrange(arguments: "status", engine: engine);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有活跃目标");
        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "无目标时 /goal status 只能报告空状态");
    }

    [Fact]
    public async Task Execute_RegistryStatus_NoGoals_DoesNotStartCollection() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var (cmd, context) = Arrange(arguments: "list", registry: registry);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有活跃目标");
        registry.Verify(r => r.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never,
            "/goal list 是只读查询，不能把 list 当初始提示启动目标");
    }

    [Fact]
    public async Task Execute_RegistryStatus_SingleGoal_ShowsDetailAndNextStepHint() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Goal()]);
        var (cmd, context) = Arrange(arguments: "status", registry: registry);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
        var clean = StripAnsi(output);

        clean.Should().Contain("  目标: 优化启动性能");
        clean.Should().Contain("  下一步:", "单个目标时 /goal status 应给出完整状态与下一步操作提示");
        clean.Should().Contain("/goal reset");
    }

    [Fact]
    public async Task Execute_RegistryPause_WhenAlreadyPaused_DoesNotClaimPausedAgain() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Goal(status: GoalStatus.Paused)]);
        registry.Setup(r => r.PauseAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var (cmd, context) = Arrange(arguments: "pause", registry: registry);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("目标已处于暂停状态，无需重复暂停");
        output.Should().NotContain("◎ /goal 已暂停");
        registry.Verify(r => r.PauseAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_RegistryResume_WhenRunning_DoesNotClaimResumed() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Goal()]);
        registry.Setup(r => r.ResumeAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var (cmd, context) = Arrange(arguments: "resume", registry: registry);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
        var clean = StripAnsi(output);

        clean.Should().Contain("没有暂停中的目标，无需恢复");
        clean.Should().NotContain("◎ /goal 已恢复");
        registry.Verify(r => r.ResumeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>生产 bug 登记(TASK065 brain 域,第五波已修复): usage 提示 "/goal [初始提示] [--constraint '约束'] [--budget N]"
    /// 的文档形态(目标在前、选项在后)曾不被 ParseGoalArgs 支持 — 选项剥离仅匹配 remaining 开头,
    /// 目标在前时整个字符串(含 --constraint/--budget 原文)作为 objective 传入 GoalSpecPromptBuilder。
    /// 修复后选项解析为位置无关全串扫描;"选项在前"既有形态与目标在前的文档形态均正确剥离。</summary>
    [Theory]
    [InlineData("--cron */5 * * * * 每五分钟检查", true, "*/5 * * * *", "每五分钟检查")]
    [InlineData("--cron '*/5 * * * *' 每五分钟检查", true, "*/5 * * * *", "每五分钟检查")]
    [InlineData("--cron \"0 9 * * 1\" 每周一早九点", true, "0 9 * * 1", "每周一早九点")]
    [InlineData("-c 0 9 * * 1 每周一早九点", true, "0 9 * * 1", "每周一早九点")]
    [InlineData("--cron", true, null, "")]
    [InlineData("-c", true, null, "")]
    [InlineData("--cron */5 * *", true, null, "")]
    [InlineData("--constraint '不许改配置' --constraint 必须有测试 优化性能", false, null, "优化性能")]
    [InlineData("--budget 5000 优化性能", false, null, "优化性能")]
    [InlineData("--budget abc 优化性能", false, null, "优化性能")]
    [InlineData("纯目标文本", false, null, "纯目标文本")]
    public void ParseGoalArgs_ParsesCronConstraintsAndBudget(
        string args, bool expectCron, string? expectCronExpr, string expectObjective) {
        var parsed = GoalCommand.ParseGoalArgs(args);

        parsed.IsCron.Should().Be(expectCron, $"'{args}' 的 cron 判定应为 {expectCron}");
        if (expectCron) {
            parsed.CronExpression.Should().Be(expectCronExpr);
        } else {
            parsed.Objective.Should().Be(expectObjective);
        }
    }

    [Fact]
    public void ParseGoalArgs_ExtractsQuotedConstraintsAndBudget() {
        var parsed = GoalCommand.ParseGoalArgs("--constraint '引号约束' --constraint 单词约束 --budget 100 目标描述");

        parsed.Objective.Should().Be("目标描述");
        parsed.Constraints.Should().Equal("引号约束", "单词约束");
        parsed.TokenBudget.Should().Be(100);
        parsed.IsCron.Should().BeFalse();
    }

    [Theory]
    [InlineData("--budget abc 目标", "abc")]
    [InlineData("--budget 0 目标", "0")]
    [InlineData("--budget -5 目标", "-5")]
    public void ParseGoalArgs_InvalidBudget_ReportsError(string args, string badValue) {
        var parsed = GoalCommand.ParseGoalArgs(args);

        parsed.TokenBudget.Should().BeNull("非法预算不能当作有效上限");
        parsed.Error.Should().Contain($"无效的 --budget 值: {badValue}", "显式预算解析失败必须报错，不能静默变成无限制");
    }

    [Fact]
    public void ParseGoalArgs_ConstraintWithoutValue_ReportsError() {
        var parsed = GoalCommand.ParseGoalArgs("目标 --constraint");

        parsed.Error.Should().Contain("--constraint 需要一个值");
    }

    [Fact]
    public async Task Execute_InvalidBudget_DoesNotStartGoal() {
        var engine = CreateEngine();
        var (cmd, context) = Arrange(arguments: "--budget abc 优化性能", engine: engine);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("无效的 --budget 值: abc");
        output.Should().Contain("用法: /goal");
        engine.Verify(e => e.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "预算解析失败时不能带着「无限制」启动目标");
    }

    /// <summary>生产 bug 修复(TASK065 第五波): 目标在前的文档形态 — 选项剥离应位置无关,
    /// 扫描全串提取 --constraint/--budget,objective 纯净不含选项原文。</summary>
    [Theory]
    [InlineData("优化性能 --constraint '不许改配置' --budget 5000", "优化性能", 5000, "不许改配置")]
    [InlineData("优化性能 --budget 5000", "优化性能", 5000, "")]
    [InlineData("优化性能 --constraint '不许改配置'", "优化性能", null, "不许改配置")]
    [InlineData("优化性能 --Constraint '大写选项' --Budget 99", "优化性能", 99, "大写选项")]
    [InlineData("优化性能 --constraint '步骤A' --constraint 步骤B --budget 100", "优化性能", 100, "步骤A|步骤B")]
    public void ParseGoalArgs_ObjectiveFirstDocForm_StripsOptionsAnywhere(
        string args, string expectObjective, int? expectBudget, string expectConstraints) {
        var parsed = GoalCommand.ParseGoalArgs(args);

        parsed.IsCron.Should().BeFalse($"'{args}' 不应误判为 cron 形态");
        parsed.Objective.Should().Be(expectObjective, "目标在前时 objective 应纯净不含选项原文");
        parsed.TokenBudget.Should().Be(expectBudget);
        List<string> expectList = expectConstraints.Length == 0 ? [] : [.. expectConstraints.Split('|')];
        parsed.Constraints.Should().Equal(expectList);
    }

    /// <summary>生产 bug 修复(TASK065 第五波): 选项夹在目标中间 — 剥离选项 token 后拼接剩余文本为 objective。</summary>
    [Fact]
    public void ParseGoalArgs_InlineOptions_JoinsRemainingObjectiveText() {
        var parsed = GoalCommand.ParseGoalArgs("重构模块A --constraint '不改API' 完成后通知 --budget 2000");

        parsed.Objective.Should().Be("重构模块A 完成后通知", "选项夹在目标中间应剥离并拼接剩余文本");
        parsed.Constraints.Should().Equal("不改API");
        parsed.TokenBudget.Should().Be(2000);
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new GoalCommand();
        cmd.Name.Should().Be("goal");
        cmd.Description.Should().Contain("目标自主循环");
        cmd.Usage.Should().StartWith("/goal [初始提示]");
        cmd.Usage.Should().Contain("pause").And.Contain("resume").And.Contain("clear").And.Contain("reset").And.Contain("--cron");
    }
}
