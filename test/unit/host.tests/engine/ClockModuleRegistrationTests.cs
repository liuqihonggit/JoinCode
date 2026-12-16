namespace Host.Tests.Engine;

/// <summary>
/// ClockModule 注册契约（FIX005）— goal 场景必须注册全部 6 个 Goal 生命周期中间件。
/// 背景：服务装配迁入 YAML 时这 6 条 [Register] 注册丢失，GoalEngine 拿到空管道，
/// ShouldStartEngineLoop 永远为 false — /goal 显示"运行中"但引擎循环不启动（轮数/Token 恒 0）。
/// </summary>
public sealed class ClockModuleRegistrationTests {
    [Fact]
    public void ConfigureServices_RegistersAllGoalLifecycleMiddlewares() {
        var services = new ServiceCollection();
        var context = new AppModuleContext {
            Options = new CommandLineOptions(),
            Config = new WorkflowConfig(),
        };

        new ClockModule().ConfigureServices(services, context);

        var middlewares = services
            .Where(d => d.ServiceType == typeof(Core.Goal.IGoalLifecycleMiddleware))
            .ToList();

        middlewares.Should().HaveCount(6, "engine.yaml goal 场景必须注册全部 6 个中间件（FIX005）");
        middlewares.Select(d => d.ImplementationType).Should().BeEquivalentTo(new[] {
            typeof(Core.Goal.GoalStateValidationMiddleware),
            typeof(Core.Goal.GoalEngineControlMiddleware),
            typeof(Core.Goal.GoalHeartbeatControlMiddleware),
            typeof(Core.Goal.GoalPermissionModeMiddleware),
            typeof(Core.Goal.GoalStateTransitionMiddleware),
            typeof(Core.Goal.GoalCompletionSignalMiddleware),
        });
    }

    [Fact]
    public void ConfigureServices_RegistersGoalPersistenceAndRegistry() {
        var services = new ServiceCollection();
        var context = new AppModuleContext {
            Options = new CommandLineOptions(),
            Config = new WorkflowConfig(),
        };

        new ClockModule().ConfigureServices(services, context);

        services.Should().Contain(d => d.ServiceType == typeof(JoinCode.Abstractions.Interfaces.Scheduling.IGoalStateStore)
            && d.ImplementationType == typeof(Core.Goal.GoalStateStore),
            "goal 场景必须注册 IGoalStateStore，否则 /goal 进度无法跨进程持久化与恢复");
        services.Should().Contain(d => d.ServiceType == typeof(JoinCode.Abstractions.Interfaces.Scheduling.IGoalRegistry)
            && d.ImplementationType == typeof(Core.Goal.PersistentGoalRegistry),
            "goal 场景必须注册 IGoalRegistry，否则 /goal 只能操作内存单目标，重启后报当前没有目标");
    }
}
