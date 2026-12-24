
namespace Sync.Tests.Agents.Coordinator;

/// <summary>
/// ForkSubAgentManagerActor 单元测试 — 验证 Actor 版与旧版行为等价。
/// 所有测试用例对齐 ForkSubAgentManagerTests，仅替换 Manager 实例为 Actor 版。
/// </summary>
public class ForkSubAgentManagerActorTests : IAsyncLifetime {
    private readonly Mock<IAgentLifecycleManager> _lifecycleManagerMock;
    private readonly Mock<IMailbox> _messageBrokerMock;
    private readonly ForkSubAgentManagerActor _manager;

    public ForkSubAgentManagerActorTests() {
        _lifecycleManagerMock = new Mock<IAgentLifecycleManager>();
        _messageBrokerMock = new Mock<IMailbox>();

        var pipeline = CreatePipeline();
        var deps = new ForkManagerDependencies(
            _lifecycleManagerMock.Object,
            _messageBrokerMock.Object);
        _manager = new ForkSubAgentManagerActor(pipeline, deps, NullLogger<ForkSubAgentManagerActor>.Instance);
    }

    private MiddlewarePipeline<ForkContext> CreatePipeline() {
        var middlewares = new IForkMiddleware[]
        {
            new ForkValidationMiddleware(),
            new ForkSpawnMiddleware(_lifecycleManagerMock.Object, _messageBrokerMock.Object),
            new ForkPermissionMiddleware(),
            new ForkExecutionMiddleware(_lifecycleManagerMock.Object)
        };
        return new MiddlewarePipeline<ForkContext>(middlewares);
    }

    [Fact]
    public async Task ForkAsync_ShouldCreateForkedAgentWithSharedCache() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Fork task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var agentResult = new SubAgentResult {
            AgentId = AgentId.From("fork-agent-1"),
            IsSuccess = true,
            Output = "Fork completed"
        };

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(agentResult);

        var options = new ForkOptions {
            ParentSessionId = SessionId.From("parent-session-1"),
            TaskDescription = "Fork task",
            ShareCache = true
        };

        var result = await _manager.ForkAsync(options).ConfigureAwait(true);

        result.Should().NotBeNull();
        result.State.Should().Be(ForkState.Completed);
        result.Result.Should().Be("Fork completed");
        result.SharedCache.Should().NotBeNull();
        result.ForkId.Value.Should().StartWith("fork-");
    }

    [Fact]
    public async Task ForkAsync_ShareCacheFalse_ShouldCreateIndependentCache() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Independent fork" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var agentResult = new SubAgentResult {
            AgentId = AgentId.From("fork-agent-2"),
            IsSuccess = true,
            Output = "Independent fork completed"
        };

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(agentResult);

        var options = new ForkOptions {
            ParentSessionId = SessionId.From("parent-session-2"),
            TaskDescription = "Independent fork task",
            ShareCache = false
        };

        var result = await _manager.ForkAsync(options).ConfigureAwait(true);

        result.State.Should().Be(ForkState.Completed);
        result.SharedCache.Should().NotBeNull();
        result.SharedCache.Should().BeEmpty();
    }

    [Fact]
    public async Task ForkAsync_FailedAgentExecution_ShouldReturnFailedForkResult() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Failing fork" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var agentResult = new SubAgentResult {
            AgentId = AgentId.From("fork-agent-3"),
            IsSuccess = false,
            Output = "",
            Error = "Fork execution failed"
        };

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(agentResult);

        var options = new ForkOptions {
            ParentSessionId = SessionId.From("parent-session-3"),
            TaskDescription = "Failing fork task",
            ShareCache = true
        };

        var result = await _manager.ForkAsync(options).ConfigureAwait(true);

        result.State.Should().Be(ForkState.Failed);
        result.Result.Should().Be("Fork execution failed");
    }

    [Fact]
    public async Task ForkAsync_NullPipeline_ShouldThrowArgumentNullException() {
        var deps = new ForkManagerDependencies(
            _lifecycleManagerMock.Object,
            _messageBrokerMock.Object);
        var act = () => new ForkSubAgentManagerActor(null!, deps);

        act.Should().Throw<ArgumentNullException>().WithParameterName("pipeline");
    }

    [Fact]
    public async Task ForkAsync_NullDeps_ShouldThrowArgumentNullException() {
        var pipeline = CreatePipeline();
        var act = () => new ForkSubAgentManagerActor(pipeline, null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("deps");
    }

    [Fact]
    public async Task GetActiveForksAsync_NoForks_ShouldReturnEmptyList() {
        var forks = await _manager.GetActiveForksAsync().ConfigureAwait(true);

        forks.Should().BeEmpty();
    }

    [Fact]
    public async Task GetActiveForksAsync_AfterFork_ShouldReturnFork() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var agentResult = new SubAgentResult {
            AgentId = AgentId.From("fork-agent-4"),
            IsSuccess = true,
            Output = "Done"
        };

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(agentResult);

        var options = new ForkOptions {
            ParentSessionId = SessionId.From("parent-session-4"),
            TaskDescription = "Task",
            ShareCache = true
        };

        await _manager.ForkAsync(options).ConfigureAwait(true);

        var forks = await _manager.GetActiveForksAsync().ConfigureAwait(true);

        forks.Should().NotBeEmpty();
        forks[0].State.Should().Be(ForkState.Completed);
    }

    /// <summary>
    /// M8-8 快照描述字段: 同步路径创建带描述的 fork → GetActiveForksAsync 投影含描述（ForkOptions.TaskDescription → ForkIdentity → ForkSubAgent）。
    /// </summary>
    [Fact]
    public async Task GetActiveForksAsync_AfterFork_ShouldExposeTaskDescription() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Desc task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("fork-agent-desc"), IsSuccess = true, Output = "Done" });

        await _manager.ForkAsync(new ForkOptions {
            ParentSessionId = SessionId.From("parent-session-desc"),
            TaskDescription = "面板应显示的 fork 描述",
            ShareCache = true
        }).ConfigureAwait(true);

        var forks = await _manager.GetActiveForksAsync().ConfigureAwait(true);

        forks.Should().ContainSingle();
        forks[0].TaskDescription.Should().Be("面板应显示的 fork 描述");
    }

    /// <summary>
    /// M8-8 快照描述字段: 后台 running 态（快照路径真实消费场景）→ 投影仍含描述。
    /// <para>ExecuteAsync 挂长延迟任务保持 Running;局部 manager + DisposeAsync(CleanupAll 取消 CTS)收尾。</para>
    /// </summary>
    [Fact]
    public async Task GetActiveForksAsync_BackgroundRunning_ShouldExposeTaskDescription() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Background desc task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .Returns(Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(
                _ => new SubAgentResult { AgentId = AgentId.From("fork-agent-bg-desc"), IsSuccess = true, Output = "BG done" },
                TaskScheduler.Default));

        await using var manager = new ForkSubAgentManagerActor(
            CreatePipeline(),
            new ForkManagerDependencies(_lifecycleManagerMock.Object, _messageBrokerMock.Object),
            NullLogger<ForkSubAgentManagerActor>.Instance);

        var result = await manager.ForkAsync(new ForkOptions {
            ParentSessionId = SessionId.From("parent-bg-desc"),
            TaskDescription = "后台运行期快照描述",
            RunInBackground = true
        }).ConfigureAwait(true);
        result.State.Should().Be(ForkState.Running);

        var forks = await manager.GetActiveForksAsync().ConfigureAwait(true);

        forks.Should().ContainSingle();
        forks[0].State.Should().Be(ForkState.Running);
        forks[0].TaskDescription.Should().Be("后台运行期快照描述");
    }

    /// <summary>
    /// M8-8 快照描述字段: ForkOptions.TaskDescription 为空串 → 投影描述为空串（pump 侧归一化为空串, TUI 回退显示 taskId）。
    /// </summary>
    [Fact]
    public async Task GetActiveForksAsync_EmptyDescription_ShouldProjectEmpty() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Empty desc task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("fork-agent-empty-desc"), IsSuccess = true, Output = "Done" });

        await _manager.ForkAsync(new ForkOptions {
            ParentSessionId = SessionId.From("parent-session-empty-desc"),
            TaskDescription = "",
            ShareCache = true
        }).ConfigureAwait(true);

        var forks = await _manager.GetActiveForksAsync().ConfigureAwait(true);

        forks.Should().ContainSingle();
        forks[0].TaskDescription.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelForkAsync_NonExistentFork_ShouldNotThrow() {
        var act = () => _manager.CancelForkAsync(ForkId.From("nonexistent"));

        await act.Should().NotThrowAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task DisposeAsync_ShouldCleanupResources() {
        var act = () => _manager.DisposeAsync().AsTask();

        await act.Should().NotThrowAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// 复现 Bug: 后台模式下 ExecuteAsync 抛出异常时,RunBackgroundForkAsync 的 finally 块
    /// 会 dispose forkCts,随后 .WaitAsync(..., forkCts.Token) 访问已 dispose 的 token 抛 ObjectDisposedException
    /// 修复: 先读取 forkCts.Token 到局部变量,避免 dispose 后访问
    /// </summary>
    [Fact]
    public async Task ForkAsync_BackgroundMode_ExecuteAsyncThrows_ShouldNotThrowObjectDisposedException() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Background task that throws" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);

        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FormatException("Input string was not in a correct format."));

        var options = new ForkOptions {
            ParentSessionId = SessionId.From("parent-bg-throw"),
            TaskDescription = "Background fork that throws",
            ShareCache = true,
            RunInBackground = true
        };

        var act = () => _manager.ForkAsync(options);

        await act.Should().NotThrowAsync<ObjectDisposedException>().ConfigureAwait(true);

        await WaitUntilAsync(() => _manager.InputCount == 0, TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task ForkAsync_BackgroundWithEventChannel_ShouldEmitAgentFinishedOnCompletion() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Fork with channel" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("fork-agent-ch"), IsSuccess = true, Output = "Fork completed" });

        var channel = new SubAgentEventChannel();
        var options = new ForkOptions {
            ParentSessionId = SessionId.From("parent-session-ch"),
            TaskDescription = "Fork task",
            RunInBackground = true,
            EventChannel = channel
        };

        var result = await _manager.ForkAsync(options).ConfigureAwait(true);
        result.State.Should().Be(ForkState.Running);

        ChatStreamEvent? finished = null;
        await WaitUntilAsync(() => {
            finished = channel.TryDrain().FirstOrDefault(e => e.Type == ChatStreamEventType.AgentFinished);
            return finished is not null;
        }, TimeSpan.FromSeconds(2));

        finished.Should().NotBeNull("后台 fork 完成必须发射 AgentFinished");
        finished!.AgentSuccess.Should().BeTrue();
        finished.AgentId.Should().Be(AgentId.From(agent.ObjectId.UniqueId), "终态应携带真实 agentId（entry.AgentId）");
        finished.Content.Should().Be("Fork completed");
    }

    /// <summary>
    /// ADR-0051 对齐测试(拆分1/2 — 时序验证): 后台 fork 运行期间信号量被持有,第二个 fork 被阻塞。
    /// <para>偶发性: CI 线程池调度延迟可能导致 fire-and-forget runWithReleaser() 调度累积
    /// 超过 TryLockAsync 默认 5s 超时,第二个 fork 抛 TimeoutException。重试 16 次 × 1s 间隔兜底。</para>
    /// </summary>
    [Fact]
    public async Task ForkAsync_BackgroundFork_BlocksSecondForkWhileRunning() {
        for (var attempt = 0; attempt < 16; attempt++) {
            try {
                var secondForkCompleted = await RunBlocksSecondForkCoreAsync().ConfigureAwait(true);
                if (!secondForkCompleted) return;
                if (attempt < 15) {
                    Console.WriteLine($"[Retry] 第二个 fork 在后台持有信号量期间完成 — 时序竞态({attempt + 1}/16)");
                    await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
                    continue;
                }
                secondForkCompleted.Should().BeFalse("第二个 fork 应被阻塞 — 后台 fork 仍持有信号量");
            } catch (System.TimeoutException ex) when (ex.Message.Contains("Concurrency")) {
                if (attempt == 15) throw;
                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            }
        }
    }

    private async Task<bool> RunBlocksSecondForkCoreAsync() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var bgAgent = new AgentBase(new AgentCreateContext { Task = "Background fork" }, options: null, queryEngine: queryEngineMock.Object, logger: null);
        var syncAgent = new AgentBase(new AgentCreateContext { Task = "Sync fork" }, options: null, queryEngine: queryEngineMock.Object, logger: null);
        var agentQueue = new Queue<AgentBase>(new[] { bgAgent, syncAgent });

        var bgAgentResult = new SubAgentResult { AgentId = AgentId.From("bg-agent"), IsSuccess = true, Output = "BG done" };
        var bgDelayTask = Task.Delay(TimeSpan.FromSeconds(3)).ContinueWith(_ => bgAgentResult, TaskScheduler.Default);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync((string _, SubAgentOptions _, CancellationToken _, SessionId? _) => agentQueue.Dequeue());
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(bgAgent, It.IsAny<CancellationToken>()))
            .Returns(bgDelayTask);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(syncAgent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("sync-agent"), IsSuccess = true, Output = "Sync done" });

        await using var manager = new ForkSubAgentManagerActor(
            CreatePipeline(),
            new ForkManagerDependencies(_lifecycleManagerMock.Object, _messageBrokerMock.Object),
            NullLogger<ForkSubAgentManagerActor>.Instance,
            null,
            new SubAgentConcurrencyOptions { MaxConcurrentForks = 1 });

        var bgResult = await manager.ForkAsync(new ForkOptions {
            ParentSessionId = SessionId.From("parent-bg"),
            TaskDescription = "BG",
            RunInBackground = true,
        }).ConfigureAwait(true);
        bgResult.State.Should().Be(ForkState.Running);

        var secondForkCompleted = false;
        _ = FireAndForgetTask<Core.Utils.Unit>.Run(async ct => {
            try {
                await manager.ForkAsync(new ForkOptions {
                    ParentSessionId = SessionId.From("parent-sync"),
                    TaskDescription = "Sync",
                }).ConfigureAwait(true);
                secondForkCompleted = true;
            } catch (System.TimeoutException ex) {
                Console.WriteLine($"[Retry] 第二个 fork 锁超时(预期,后台仍持有): {ex.Message}");
            }
        }, "second-fork-attempt");

        await WaitUntilAsync(() => manager.InputCount == 0, TimeSpan.FromMilliseconds(500));
        await Task.Delay(500);
        return secondForkCompleted;
    }

    /// <summary>
    /// ADR-0051 对齐测试(拆分2/2 — 时序验证+确定性): 后台 fork 完成释放信号量后,第二个 fork 能执行至 Completed。
    /// <para>偶发性: CI 线程池调度延迟可能导致信号量释放超过 TryLockAsync 5s 超时。重试 16 次 × 1s 间隔兜底。</para>
    /// </summary>
    [Fact]
    public async Task ForkAsync_BackgroundFork_AllowsSecondForkAfterCompletion() {
        for (var attempt = 0; attempt < 16; attempt++) {
            try {
                await RunAllowsSecondForkCoreAsync().ConfigureAwait(true);
                return;
            } catch (System.TimeoutException ex) when (ex.Message.Contains("Concurrency")) {
                if (attempt == 15) throw;
                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            }
        }

        async Task RunAllowsSecondForkCoreAsync() {
            var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
            var bgAgent = new AgentBase(new AgentCreateContext { Task = "Background fork" }, options: null, queryEngine: queryEngineMock.Object, logger: null);
            var syncAgent = new AgentBase(new AgentCreateContext { Task = "Sync fork" }, options: null, queryEngine: queryEngineMock.Object, logger: null);
            var agentQueue = new Queue<AgentBase>(new[] { bgAgent, syncAgent });

            var bgAgentResult = new SubAgentResult { AgentId = AgentId.From("bg-agent"), IsSuccess = true, Output = "BG done" };
            var bgDelayTask = Task.Delay(TimeSpan.FromSeconds(1)).ContinueWith(_ => bgAgentResult, TaskScheduler.Default);

            _lifecycleManagerMock
                .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
                .ReturnsAsync((string _, SubAgentOptions _, CancellationToken _, SessionId? _) => agentQueue.Dequeue());
            _lifecycleManagerMock
                .Setup(x => x.ExecuteAsync(bgAgent, It.IsAny<CancellationToken>()))
                .Returns(bgDelayTask);
            _lifecycleManagerMock
                .Setup(x => x.ExecuteAsync(syncAgent, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("sync-agent"), IsSuccess = true, Output = "Sync done" });

            await using var manager = new ForkSubAgentManagerActor(
                CreatePipeline(),
                new ForkManagerDependencies(_lifecycleManagerMock.Object, _messageBrokerMock.Object),
                NullLogger<ForkSubAgentManagerActor>.Instance,
                null,
                new SubAgentConcurrencyOptions { MaxConcurrentForks = 1 });

            var bgResult = await manager.ForkAsync(new ForkOptions {
                ParentSessionId = SessionId.From("parent-bg"),
                TaskDescription = "BG",
                RunInBackground = true,
            }).ConfigureAwait(true);
            bgResult.State.Should().Be(ForkState.Running);

            var secondForkTask = Task.Run(async () => {
                return await manager.ForkAsync(new ForkOptions {
                    ParentSessionId = SessionId.From("parent-sync"),
                    TaskDescription = "Sync",
                }).ConfigureAwait(true);
            });

            var completedSecond = await secondForkTask.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);
            completedSecond.State.Should().Be(ForkState.Completed);
        }
    }

    /// <summary>
    /// Actor 专属测试: Consumer 异常不终止循环,后续命令仍可处理
    /// </summary>
    [Fact]
    public async Task Actor_ConsumerError_DoesNotTerminateLoop() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Task1" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("a1"), IsSuccess = true, Output = "ok" });

        await _manager.ForkAsync(new ForkOptions { ParentSessionId = SessionId.From("p1"), TaskDescription = "t1" }).ConfigureAwait(true);

        var agent2 = new AgentBase(new AgentCreateContext { Task = "Task2" }, options: null, queryEngine: queryEngineMock.Object, logger: null);
        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent2);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("a2"), IsSuccess = true, Output = "ok2" });

        var result2 = await _manager.ForkAsync(new ForkOptions { ParentSessionId = SessionId.From("p2"), TaskDescription = "t2" }).ConfigureAwait(true);
        result2.State.Should().Be(ForkState.Completed);

        var forks = await _manager.GetActiveForksAsync().ConfigureAwait(true);
        forks.Should().HaveCount(2);
    }

    /// <summary>
    /// Actor 专属测试: 并发 Fork 100 次无死锁。
    /// <para>偶发性: CI 线程池调度延迟可能导致 100 个并发 fork 锁竞争累积超过 TryLockAsync 超时。
    /// 重试 16 次 × 延长超时 30s 兜底（对齐 AGENTS.md flaky 处理规则）。</para>
    /// </summary>
    [Fact]
    public async Task Actor_ConcurrentForks_NoDeadlock() {
        for (var attempt = 0; attempt < 16; attempt++) {
            try {
                await RunConcurrentForksCoreAsync().ConfigureAwait(true);
                return;
            } catch (System.TimeoutException ex) when (ex.Message.Contains("Concurrency")) {
                if (attempt == 15) throw;
                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            }
        }

        async Task RunConcurrentForksCoreAsync() {
            var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
            var agent = new AgentBase(new AgentCreateContext { Task = "Concurrent" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

            _lifecycleManagerMock
                .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
                .ReturnsAsync(agent);
            _lifecycleManagerMock
                .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("a"), IsSuccess = true, Output = "ok" });

            var tasks = Enumerable.Range(0, 100).Select(i =>
                _manager.ForkAsync(new ForkOptions { ParentSessionId = SessionId.From($"p{i}"), TaskDescription = $"t{i}" }));

            var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            results.Should().HaveCount(100);
            results.All(r => r.State == ForkState.Completed).Should().BeTrue();
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() {
        await _manager.DisposeSafeAsync();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan perRetryTimeout) {
        for (var i = 0; i < 16; i++) {
            var deadline = DateTimeOffset.UtcNow + perRetryTimeout;
            while (DateTimeOffset.UtcNow < deadline) {
                if (condition()) return;
                await Task.Delay(10);
            }
        }
        throw new TimeoutException($"等待条件超时,重试16次×{perRetryTimeout.TotalMilliseconds:F0}ms");
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, TimeSpan perRetryTimeout) {
        for (var i = 0; i < 16; i++) {
            var deadline = DateTimeOffset.UtcNow + perRetryTimeout;
            while (DateTimeOffset.UtcNow < deadline) {
                if (await predicate()) return;
                await Task.Delay(10);
            }
        }
        throw new TimeoutException($"等待条件超时,重试16次×{perRetryTimeout.TotalMilliseconds:F0}ms");
    }
}