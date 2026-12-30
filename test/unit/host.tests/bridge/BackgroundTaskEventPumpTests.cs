namespace Host.Tests.Bridge;

/// <summary>
/// 后台任务事件泵测试（M8-8）— ForkCompleted/TeammateCompleted 事件 → OnBackgroundTask 四参 upsert、
/// 快照全量补发、Bind 前事件丢弃、Start/Stop 幂等。
/// fake 形态：Moq 模拟两查询面（Raise 触发完成事件 + 快照返回值），fake consumer 记录四参调用序列。
/// </summary>
public sealed class BackgroundTaskEventPumpTests {
    /// <summary>记录 OnBackgroundTask 四参调用序列的 fake consumer（其余回调空实现）。
    /// <para>补齐五参签名是必须的：<c>IEventConsumer.OnBackgroundTask</c> 有默认实现，
    /// 只写四参方法不会报错，只会让泵的调用静默落进接口空实现 —— 测试随之变成"永远没有事件"。</para></summary>
    private sealed class RecordingConsumer : IEventConsumer {
        public List<(string Kind, string TaskId, string Description, string State)> Calls { get; } = [];

        /// <summary>与 <see cref="Calls"/> 一一对应的耗时详情（null = 事件没带）</summary>
        public List<string?> Details { get; } = [];

        /// <summary>OnSwarmUpdated 调用（swarmId, formation, 节点数, 最近活动）</summary>
        public List<(string SwarmId, string Formation, int Nodes, string? LastActivity)> SwarmCalls { get; } = [];

        public void OnSwarmUpdated(SwarmId swarmId, string formation, IReadOnlyList<SwarmNodeSummary> nodes, int elapsedMs = 0) {
            SwarmCalls.Add((swarmId.Value, formation, nodes.Count, nodes.Count > 0 ? nodes[0].LastActivity : null));
        }

        public void OnText(string content) { }
        public void OnThinking(string thinking) { }
        public void OnToolStart(string toolName, ToolCallId? toolCallId, string? arguments) { }
        public void OnToolEnd(string toolName, string? resultText, ToolCallId? toolCallId, bool isError, StructuredPatchHunk[]? patch, string? errorCode = null) { }
        public void OnToolProgress(string toolName, string progressType, string? progressMessage, long? elapsedTimeMs = null) { }
        public void OnLoopDetected(int triggerCount, int loopStartIndex, string? repeatedPattern) { }
        public void OnTimingSummary(string summary) { }
        public void OnDone(TokenUsage? usage, string? modelId, string? stopReason = null) { }

        public void OnBackgroundTask(string kind, TaskId taskId, string description, string state, string? detail = null) {
            Calls.Add((kind, taskId.Value, description, state));
            Details.Add(detail);
        }
    }

    private static ForkCompletedEventArgs ForkCompleted(ForkState state, string taskDescription = "检查README") =>
        new() {
            ForkId = ForkId.From("fork-123"),
            State = state,
            TaskDescription = taskDescription,
            Result = "ok",
            Error = state == ForkState.Failed ? "boom" : null,
        };

    private static Mock<IForkSubAgentManager> CreateForkManager(params ForkSubAgent[] activeForks) {
        var mock = new Mock<IForkSubAgentManager>();
        mock.Setup(m => m.GetActiveForksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(activeForks);
        return mock;
    }

    private static Mock<IInProcessTeammateTaskExecutor> CreateTeammateExecutor(params TeammateStateSnapshot[] snapshots) {
        var mock = new Mock<IInProcessTeammateTaskExecutor>();
        mock.Setup(m => m.GetActiveTeammateSnapshotsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshots);
        return mock;
    }

    private static TeammateStateSnapshot TeammateSnapshot(string teammateId, string task = "调研渲染链") =>
        new(TeammateId: TeammateId.From(teammateId), ParentSessionId: SessionId.From("sess-1"), Task: task, IsIdle: false, TurnCount: 3, LastResult: null);

    /// <summary>ForkCompleted → ("fork", forkId, taskDescription, state) 四参直推 — completed 终态。</summary>
    [Fact]
    public async Task ForkCompleted_PushesFourPartUpsert() {
        var forkManager = CreateForkManager();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);
        await pump.StartAsync();

        forkManager.Raise(m => m.ForkCompleted += null, ForkCompleted(ForkState.Completed));

        var call = Assert.Single(consumer.Calls);
        Assert.Equal(("fork", "fork-123", "检查README", "completed"), call);
    }

    /// <summary>ForkState 终态全映射 — failed/cancelled 透传 [EnumValue] 值，merged 折叠 completed。</summary>
    [Theory]
    [InlineData(ForkState.Failed, "failed")]
    [InlineData(ForkState.Cancelled, "cancelled")]
    [InlineData(ForkState.Merged, "completed")]
    public async Task ForkCompleted_MapsForkStateToProtocolStates(ForkState state, string expected) {
        var forkManager = CreateForkManager();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);
        await pump.StartAsync();

        forkManager.Raise(m => m.ForkCompleted += null, ForkCompleted(state));

        Assert.Equal(expected, Assert.Single(consumer.Calls).State);
    }

    /// <summary>TeammateCompleted → ("teammate", teammateId, task, 终态) — IsSuccess 二态映射 completed/failed。</summary>
    [Fact]
    public async Task TeammateCompleted_PushesTeammateUpsert() {
        var teammateExecutor = CreateTeammateExecutor();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager: null, teammateExecutor: teammateExecutor.Object);
        pump.Bind(consumer);
        await pump.StartAsync();

        teammateExecutor.Raise(m => m.TeammateCompleted += null,
            new TeammateCompletedEventArgs { TeammateId = TeammateId.From("teammate-9"), Task = "调研渲染链", IsSuccess = true });
        teammateExecutor.Raise(m => m.TeammateCompleted += null,
            new TeammateCompletedEventArgs { TeammateId = TeammateId.From("teammate-8"), Task = "修复构建", IsSuccess = false });

        Assert.Equal(
            [("teammate", "teammate-9", "调研渲染链", "completed"), ("teammate", "teammate-8", "修复构建", "failed")],
            consumer.Calls);
    }

    /// <summary>PublishSnapshotAsync — fork 快照按实际 State upsert（running 补发 + 终态幂等重发不倒退）、
    /// teammate 快照全发 running（活跃集合含 idle 等待者）。</summary>
    [Fact]
    public async Task PublishSnapshot_UpsertsForksByState_AndTeammatesAsRunning() {
        var forkManager = CreateForkManager(
            new ForkSubAgent { ForkId = ForkId.From("fork-1"), ParentSessionId = SessionId.From("sess-1"), State = ForkState.Running, CreatedAt = DateTime.UtcNow },
            new ForkSubAgent { ForkId = ForkId.From("fork-2"), ParentSessionId = SessionId.From("sess-1"), State = ForkState.Completed, CreatedAt = DateTime.UtcNow, Result = "ok" });
        var teammateExecutor = CreateTeammateExecutor(TeammateSnapshot("teammate-1"), TeammateSnapshot("teammate-2", "写单测"));
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor.Object);
        pump.Bind(consumer);

        await pump.PublishSnapshotAsync();

        Assert.Equal(
            [
                ("fork", "fork-1", "", "running"),
                ("fork", "fork-2", "", "completed"),
                ("teammate", "teammate-1", "调研渲染链", "running"),
                ("teammate", "teammate-2", "写单测", "running"),
            ],
            consumer.Calls);
    }

    /// <summary>M8-8 快照描述透传 — ForkSubAgent.TaskDescription 非空时快照路径原样推送（与终态事件路径同源）。</summary>
    [Fact]
    public async Task PublishSnapshot_ForkDescription_PassedThrough() {
        var forkManager = CreateForkManager(
            new ForkSubAgent { ForkId = ForkId.From("fork-1"), ParentSessionId = SessionId.From("sess-1"), State = ForkState.Running, CreatedAt = DateTime.UtcNow, TaskDescription = "后台调研渲染链" },
            new ForkSubAgent { ForkId = ForkId.From("fork-2"), ParentSessionId = SessionId.From("sess-1"), State = ForkState.Completed, CreatedAt = DateTime.UtcNow, Result = "ok", TaskDescription = "已完成的分叉任务" });
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);

        await pump.PublishSnapshotAsync();

        Assert.Equal(
            [
                ("fork", "fork-1", "后台调研渲染链", "running"),
                ("fork", "fork-2", "已完成的分叉任务", "completed"),
            ],
            consumer.Calls);
        // fork/teammate 没有活跃口径来源：只写空详情，不拿墙钟差值伪装成"已运行 3 小时"（ADR 0177）
        Assert.All(consumer.Details, detail => Assert.Null(detail));
    }

    /// <summary>M8-8 快照描述回退 — null/空白描述归一化空串（TUI 侧空 description 显示 taskId, 对齐既有 fallback 形态）。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PublishSnapshot_ForkBlankDescription_FallsBackToEmpty(string? description) {
        var forkManager = CreateForkManager(
            new ForkSubAgent { ForkId = ForkId.From("fork-1"), ParentSessionId = SessionId.From("sess-1"), State = ForkState.Running, CreatedAt = DateTime.UtcNow, TaskDescription = description });
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);

        await pump.PublishSnapshotAsync();

        Assert.Equal([("fork", "fork-1", "", "running")], consumer.Calls);
    }

    /// <summary>Bind 前到达的完成事件丢弃（consumer 未就绪零推送）— 组装顺序保证先 Bind 后 Start。</summary>
    [Fact]
    public async Task ForkCompletedBeforeBind_IsDropped() {
        var forkManager = CreateForkManager();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        await pump.StartAsync();

        forkManager.Raise(m => m.ForkCompleted += null, ForkCompleted(ForkState.Completed));
        pump.Bind(consumer);
        forkManager.Raise(m => m.ForkCompleted += null, ForkCompleted(ForkState.Failed, taskDescription: "late"));

        Assert.Equal([("fork", "fork-123", "late", "failed")], consumer.Calls);
    }

    /// <summary>StopAsync 退订后事件不再推送；DisposeAsync 等价 StopAsync（重复退订幂等）。</summary>
    [Fact]
    public async Task StopAsync_Unsubscribes_AndIsIdempotent() {
        var forkManager = CreateForkManager();
        var consumer = new RecordingConsumer();
        var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);
        await pump.StartAsync();

        await pump.StopAsync();
        await pump.DisposeAsync();
        forkManager.Raise(m => m.ForkCompleted += null, ForkCompleted(ForkState.Completed));

        Assert.Empty(consumer.Calls);
    }

    /// <summary>StartAsync 幂等 — 重复调用不产生双订阅（单事件单推送）。</summary>
    [Fact]
    public async Task StartAsync_Twice_SubscribesOnce() {
        var forkManager = CreateForkManager();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);
        await pump.StartAsync();
        await pump.StartAsync();

        forkManager.Raise(m => m.ForkCompleted += null, ForkCompleted(ForkState.Completed));

        Assert.Single(consumer.Calls);
    }

    /// <summary>PublishSnapshotAsync 在 Bind 前调用零推送（快照出口未就绪静默跳过）。</summary>
    [Fact]
    public async Task PublishSnapshot_WithoutBind_IsNoOp() {
        var forkManager = CreateForkManager(
            new ForkSubAgent { ForkId = ForkId.From("fork-1"), ParentSessionId = SessionId.From("sess-1"), State = ForkState.Running, CreatedAt = DateTime.UtcNow });
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);

        await pump.PublishSnapshotAsync();
    }

    /// <summary>查询面抛异常降级不中断快照（另一面仍正常推送 — Actor 释放等场景防御）。</summary>
    [Fact]
    public async Task PublishSnapshot_ForkQueryThrows_TeammatesStillPublished() {
        var forkManager = new Mock<IForkSubAgentManager>();
        forkManager.Setup(m => m.GetActiveForksAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("actor disposed"));
        var teammateExecutor = CreateTeammateExecutor(TeammateSnapshot("teammate-1"));
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor.Object);
        pump.Bind(consumer);

        await pump.PublishSnapshotAsync();

        Assert.Equal([("teammate", "teammate-1", "调研渲染链", "running")], consumer.Calls);
    }

    /// <summary>两查询面均 null（引擎未注册）— 泵全程零行为，Bind/PublishSnapshot/Stop 均安全。</summary>
    [Fact]
    public async Task NullManagers_PumpIsInert() {
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager: null, teammateExecutor: null);
        pump.Bind(consumer);
        await pump.StartAsync();

        await pump.PublishSnapshotAsync();

        Assert.Empty(consumer.Calls);
    }

    /// <summary>StopTask fork 分派 — CancelForkAsync 被调 + cancelled 终态 upsert
    /// （description 空串 — TUI 面板空描述保留旧值语义）。</summary>
    [Fact]
    public async Task StopTask_Fork_CancelsAndPushesCancelledUpsert() {
        var forkManager = new Mock<IForkSubAgentManager>();
        forkManager.Setup(m => m.CancelForkAsync(ForkId.From("fork-123"), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);

        await pump.StopTaskAsync("fork", TaskId.From("fork-123"));

        forkManager.VerifyAll();
        Assert.Equal([("fork", "fork-123", "", "cancelled")], consumer.Calls);
    }

    /// <summary>StopTask teammate 分派 — StopTeammateAsync 被调（Stop 档：取消生命周期）+ cancelled 终态 upsert。</summary>
    [Fact]
    public async Task StopTask_Teammate_StopsAndPushesCancelledUpsert() {
        var teammateExecutor = new Mock<IInProcessTeammateTaskExecutor>();
        teammateExecutor.Setup(m => m.StopTeammateAsync(TeammateId.From("teammate-9"), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager: null, teammateExecutor: teammateExecutor.Object);
        pump.Bind(consumer);

        await pump.StopTaskAsync("teammate", TaskId.From("teammate-9"));

        teammateExecutor.VerifyAll();
        Assert.Equal([("teammate", "teammate-9", "", "cancelled")], consumer.Calls);
    }

    /// <summary>引擎停止调用抛异常 — 不发 cancelled 终态（ADR 0175：停止失败也必须如实反馈，
    /// 面板保留 running，不能让用户以为已经掐死）+ 未交叉分派另一面（fork 失败不触发 teammate 停止）。</summary>
    [Fact]
    public async Task StopTask_EngineCallThrows_DoesNotPushCancelledUpsert() {
        var forkManager = new Mock<IForkSubAgentManager>();
        forkManager.Setup(m => m.CancelForkAsync(It.IsAny<ForkId>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("actor disposed"));
        var teammateExecutor = new Mock<IInProcessTeammateTaskExecutor>();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor.Object);
        pump.Bind(consumer);

        await pump.StopTaskAsync("fork", TaskId.From("fork-404"));

        Assert.Empty(consumer.Calls);
        teammateExecutor.Verify(m => m.StopTeammateAsync(It.IsAny<TeammateId>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>未知 kind / 对应查询面未注册 — 零分派零推送（面板不可能存在对应条目，防脏数据直插）。</summary>
    [Fact]
    public async Task StopTask_UnknownKindOrMissingManager_NoDispatchNoUpsert() {
        var forkManager = new Mock<IForkSubAgentManager>();
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        pump.Bind(consumer);

        // 未知 kind
        await pump.StopTaskAsync("warp", TaskId.From("task-1"));
        // kind 对应查询面未注册（teammate 面缺失）
        await pump.StopTaskAsync("teammate", TaskId.From("teammate-1"));

        Assert.Empty(consumer.Calls);
        forkManager.Verify(m => m.CancelForkAsync(It.IsAny<ForkId>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Bind 前停止调用 — consumer 未就绪零推送（引擎分派仍执行 — 停止语义不依赖消费面就绪）。</summary>
    [Fact]
    public async Task StopTask_BeforeBind_EngineStillCancelled_NoPush() {
        var forkManager = new Mock<IForkSubAgentManager>();
        forkManager.Setup(m => m.CancelForkAsync(ForkId.From("fork-7"), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);

        await pump.StopTaskAsync("fork", TaskId.From("fork-7"));

        forkManager.VerifyAll();
    }

    /// <summary>Shell 后台任务 — 面板停止直接落 <see cref="ISystemActuatorRegistry.CancelTaskAsync"/>，
    /// 命中后推 cancelled 终态（ADR 0175 需求⑥：不经过主代理也能掐死）。</summary>
    [Fact]
    public async Task StopTask_ShellKind_CancelsRegistryAndPushesCancelled() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.CancelTaskAsync(TaskId.From("local_bash_1"), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(null, null, shellRegistry: registry.Object);
        pump.Bind(consumer);

        await pump.StopTaskAsync(BackgroundTaskKinds.Shell, TaskId.From("local_bash_1"));

        Assert.Equal([("shell", "local_bash_1", "", "cancelled")], consumer.Calls);
    }

    /// <summary>Shell 快照 — 运行中的后台 shell 任务进入同一面板（否则用户看不见也停不了）。
    /// 带上活跃耗时详情；没有活跃口径（未登记生命周期表）时宁可不写，也不拿墙钟差值糊弄。</summary>
    [Fact]
    public async Task PublishSnapshot_ShellRunningTasksPublished() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new SystemActuatorBackgroundTaskInfo {
                    TaskId = TaskId.From("local_bash_1"), Command = "dotnet build", Status = JoinCode.Abstractions.State.TaskExecutionStatus.Running,
                    ActiveElapsed = TimeSpan.FromMinutes(3), Suspended = TimeSpan.FromHours(2),
                },
                new SystemActuatorBackgroundTaskInfo {
                    TaskId = TaskId.From("local_bash_3"), Command = "npm run dev", Status = JoinCode.Abstractions.State.TaskExecutionStatus.Running,
                },
                new SystemActuatorBackgroundTaskInfo { TaskId = TaskId.From("local_bash_2"), Command = "dotnet test", Status = JoinCode.Abstractions.State.TaskExecutionStatus.Completed },
            ]);
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(null, null, shellRegistry: registry.Object);
        pump.Bind(consumer);

        await pump.PublishSnapshotAsync();

        Assert.Equal(
            [("shell", "local_bash_1", "dotnet build", "running"), ("shell", "local_bash_3", "npm run dev", "running")],
            consumer.Calls);
        Assert.Equal("已运行 3m0s（其中睡眠/挂起 2h0m 未计入）", consumer.Details[0]);
        Assert.Null(consumer.Details[1]);
    }

    /// <summary>
    /// ADR 0172 §2：用户点关闭 → 回灌主代理（空闲直接开会话轮，文本带 background-cancelled 与 task_id）。
    /// </summary>
    [Fact]
    public async Task StopTask_NotifiesMainAgent_When_SessionIdle() {
        var forkManager = new Mock<IForkSubAgentManager>();
        forkManager.Setup(m => m.CancelForkAsync(ForkId.From("fork-123"), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var waker = new Mock<IAgentWaker>();
        waker.Setup(w => w.WakeAsync(SessionId.From("sess-1"), WakeReason.BackgroundTaskCancelled, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WakeOutcome.StartedTurn);
        var mailbox = new SteerInputMailbox();
        await using var pump = new BackgroundTaskEventPump(
            forkManager.Object, teammateExecutor: null,
            waker: waker.Object, mailbox: mailbox, sessionId: SessionId.From("sess-1"));

        await pump.StopTaskAsync("fork", TaskId.From("fork-123"));

        waker.Verify(w => w.WakeAsync(SessionId.From("sess-1"), WakeReason.BackgroundTaskCancelled,
            It.Is<string>(t => t.Contains("background-cancelled") && t.Contains("fork-123")),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(mailbox.HasPending(SessionId.From("sess-1")), "已开轮承载文本，同一句不得再进邮箱");
    }

    /// <summary>
    /// 轮次在跑（waker 按设计返回 RunningNoop，不重复投递）→ 回退注入邮箱，保证主代理下一步能看到。
    /// </summary>
    [Fact]
    public async Task StopTask_FallsBackToMailbox_When_TurnRunning() {
        var teammateExecutor = new Mock<IInProcessTeammateTaskExecutor>();
        teammateExecutor.Setup(m => m.StopTeammateAsync(TeammateId.From("teammate-9"), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var waker = new Mock<IAgentWaker>();
        waker.Setup(w => w.WakeAsync(It.IsAny<SessionId>(), It.IsAny<WakeReason>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WakeOutcome.RunningNoop);
        var mailbox = new SteerInputMailbox();
        await using var pump = new BackgroundTaskEventPump(
            forkManager: null, teammateExecutor.Object,
            waker: waker.Object, mailbox: mailbox, sessionId: SessionId.From("sess-1"));

        await pump.StopTaskAsync("teammate", TaskId.From("teammate-9"));

        Assert.True(mailbox.HasPending(SessionId.From("sess-1")), "轮内必须走注入邮箱，否则主代理永远不知道任务被关");
    }

    /// <summary>无会话归因时静默跳过回灌（不为无法寻址的事件猜会话）。</summary>
    [Fact]
    public async Task StopTask_Without_SessionId_SkipsNotify() {
        var forkManager = new Mock<IForkSubAgentManager>();
        forkManager.Setup(m => m.CancelForkAsync(It.IsAny<ForkId>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var waker = new Mock<IAgentWaker>();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null, waker: waker.Object);

        await pump.StopTaskAsync("fork", TaskId.From("fork-9"));

        waker.Verify(w => w.WakeAsync(It.IsAny<SessionId>(), It.IsAny<WakeReason>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 托管工具任务进同一张面板（ADR 0173/0177）—— 这类任务在旧面板里完全不存在：
    /// 模型把工具转后台后，用户在 TUI 里既看不到也停不掉，只能等模型自己想起来了去取。
    /// </summary>
    [Fact]
    public async Task PublishSnapshot_IncludesRunningManagedToolTasks() {
        var toolHost = new Mock<IToolTaskHost>();
        toolHost.Setup(h => h.List(It.IsAny<SessionId?>()))
            .Returns([ToolSnapshot(TaskId.From("tooltask-1"), ToolTaskStatus.Running), ToolSnapshot(TaskId.From("tooltask-2"), ToolTaskStatus.Completed)]);
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(
            forkManager: null, teammateExecutor: null, sessionId: SessionId.From("sess-1"), toolTaskHost: toolHost.Object);
        pump.Bind(consumer);

        await pump.PublishSnapshotAsync();

        var call = Assert.Single(consumer.Calls, c => c.Kind == "tool");
        Assert.Equal(("tool", "tooltask-1", "code_build（托管）", "running"), call);
        Assert.Equal("已运行 30s", Assert.Single(consumer.Details));
    }

    /// <summary>停止托管任务：仍在跑才受理并推 cancelled 终态；已结束不能被说成"已停止"</summary>
    [Fact]
    public async Task StopTask_ManagedTool_CancelsOnlyRunningTask() {
        var toolHost = new Mock<IToolTaskHost>();
        toolHost.Setup(h => h.TryGet(TaskId.From("tooltask-1"))).Returns(ToolSnapshot(TaskId.From("tooltask-1"), ToolTaskStatus.Running));
        toolHost.Setup(h => h.TryCancel(TaskId.From("tooltask-1"))).Returns(true);
        toolHost.Setup(h => h.TryGet(TaskId.From("tooltask-2"))).Returns(ToolSnapshot(TaskId.From("tooltask-2"), ToolTaskStatus.Completed));
        var consumer = new RecordingConsumer();
        await using var pump = new BackgroundTaskEventPump(
            forkManager: null, teammateExecutor: null, toolTaskHost: toolHost.Object);
        pump.Bind(consumer);

        await pump.StopTaskAsync("tool", TaskId.From("tooltask-1"));
        await pump.StopTaskAsync("tool", TaskId.From("tooltask-2"));

        toolHost.Verify(h => h.TryCancel(TaskId.From("tooltask-1")), Times.Once);
        toolHost.Verify(h => h.TryCancel(TaskId.From("tooltask-2")), Times.Never, "已终态的任务没有可取消的东西");
        var call = Assert.Single(consumer.Calls);
        Assert.Equal(("tool", "tooltask-1", "", "cancelled"), call);
    }

    /// <summary>构造一条含两个节点、一条最近事件的蜂群记录</summary>
    private static SwarmRecord SwarmRecordOf(string swarmId, SessionId sessionId) =>
        new() {
            SwarmId = SwarmId.From(swarmId),
            SessionId = sessionId,
            CreatedAt = DateTime.UtcNow.AddMinutes(-1),
            Nodes = [
                new SwarmBeeRecord { NodeId = BeeNodeId.From("bee-1"), Objective = "调研渲染链", Status = SwarmBeeState.Running },
                new SwarmBeeRecord { NodeId = BeeNodeId.From("bee-2"), Objective = "修复滚动", Status = SwarmBeeState.Pending, DependsOn = ["bee-1"] },
            ],
            Events = [new SwarmEvent { SwarmId = SwarmId.From(swarmId), Sequence = 1, NodeId = BeeNodeId.From("bee-1"), Summary = "读取 FooterBar" }],
        };

    private static Mock<ISwarmService> CreateSwarmService(params SwarmRecord[] records) {
        var mock = new Mock<ISwarmService>();
        mock.Setup(s => s.ListAsync(It.IsAny<SessionId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SessionId? _, CancellationToken _) => (IReadOnlyList<SwarmRecord>)records);
        return mock;
    }

    /// <summary>蜂群快照开关二值：关闭时回合结束边界零推送，开启后同一输入推送蜂群树（节点数、最近活动、DAG 深度）。</summary>
    [Fact]
    public async Task SwarmSnapshot_FlagOffPushesNothing_FlagOnPushesTree() {
        var previousFormation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        var previousSnapshot = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION_TUI_SNAPSHOT");
        try {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");

            var offConsumer = new RecordingConsumer();
            var offService = CreateSwarmService(SwarmRecordOf("swarm-1", SessionId.From("sess-1")));
            await using (var offPump = new BackgroundTaskEventPump(forkManager: null, teammateExecutor: null, swarmService: offService.Object)) {
                offPump.Bind(offConsumer);
                Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_TUI_SNAPSHOT", "0");
                await offPump.PublishSnapshotAsync();
            }

            var onConsumer = new RecordingConsumer();
            var onService = CreateSwarmService(SwarmRecordOf("swarm-1", SessionId.From("sess-1")));
            await using (var onPump = new BackgroundTaskEventPump(forkManager: null, teammateExecutor: null, swarmService: onService.Object)) {
                onPump.Bind(onConsumer);
                Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_TUI_SNAPSHOT", "1");
                await onPump.PublishSnapshotAsync();
            }

            Assert.Empty(offConsumer.SwarmCalls);
            Assert.Single(onService.Invocations, i => i.Method.Name == nameof(ISwarmService.ListAsync));
            offService.Verify(s => s.ListAsync(It.IsAny<SessionId?>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Equal(("swarm-1", "dag", 2, "读取 FooterBar"), Assert.Single(onConsumer.SwarmCalls));
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previousFormation);
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_TUI_SNAPSHOT", previousSnapshot);
        }
    }

    /// <summary>会话换代（/clear）后按提供者的新会话寻址，不按构造时的旧会话</summary>
    [Fact]
    public async Task SwarmSnapshot_UsesLiveSessionFromProvider() {
        var previousFormation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        var previousSnapshot = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION_TUI_SNAPSHOT");
        try {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_TUI_SNAPSHOT", "1");
            var swarmService = CreateSwarmService();
            var current = SessionId.From("sess-old");
            await using var pump = new BackgroundTaskEventPump(
                forkManager: null, teammateExecutor: null, sessionId: SessionId.From("sess-boot"),
                swarmService: swarmService.Object, sessionProvider: () => current);
            pump.Bind(new RecordingConsumer());

            current = SessionId.From("sess-new");
            await pump.PublishSnapshotAsync();

            var session = (SessionId?)Assert.Single(swarmService.Invocations, i => i.Method.Name == nameof(ISwarmService.ListAsync)).Arguments[0];
            Assert.Equal("sess-new", session?.Value);
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previousFormation);
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_TUI_SNAPSHOT", previousSnapshot);
        }
    }

    /// <summary>构造托管任务快照</summary>
    private static ToolTaskSnapshot ToolSnapshot(TaskId taskId, ToolTaskStatus status) =>
        new(taskId, "code_build", "code", SessionId.From("sess-1"), DateTimeOffset.UtcNow.AddMinutes(-1),
            status, TimeSpan.FromSeconds(30), Result: null, Error: null);

}
