namespace JoinCode.Agents.Tests.Swarm;

/// <summary>蜂群服务核心行为测试 — 守 DAG 调度、批次准入、影子模式、打断/替换、删除与恢复收口。</summary>
/// <remarks>构造 SwarmService 时实时读 JCC_SWARM_FORMATION 系开关（影子模式默认开、挂总开关下），
/// 与写入 JCC_SWARM_FORMATION 的用例同集合串行，避免并行窗口内被切到影子模式。</remarks>
[Collection("SwarmFormationFlags")]
public sealed class SwarmServiceTests {
    private static readonly SessionId TestSession = SessionId.From("session-swarm-test");

    private sealed class Harness : IAsyncDisposable {
        public IO.FileSystem.InMemoryFileSystem Fs { get; } = new();
        public Mock<IAgentService> Agents { get; } = new();
        public Mock<IAgentWaker> Waker { get; } = new();
        public List<AgentSpawnOptions> Spawned { get; } = [];
        public List<string> Stopped { get; } = [];
        public List<string> SentMessages { get; } = [];
        public Dictionary<string, List<AgentActivityEntry>> Activity { get; } = [];
        public System.Collections.Concurrent.ConcurrentQueue<string> WakeTexts { get; } = new();
        public System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<AgentResult>> Pending { get; } = new();
        private int _seq;
        private int _disposed;

        public Harness(
            SwarmFormationOptions? options = null,
            IAgentWorktreeManager? worktreeManager = null,
            IWorktreeMergeService? mergeService = null,
            IProcessService? processService = null,
            ISubAgentStallMonitor? stallMonitor = null,
            Func<AgentId, CancellationToken, Task<bool>>? stopAgent = null) {
            Agents.Setup(a => a.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
                .Returns((AgentSpawnOptions o, CancellationToken _) => {
                    Spawned.Add(o);
                    var id = $"agent-{Interlocked.Increment(ref _seq)}";
                    Pending[id] = TcsFactory.Create<AgentResult>();
                    return Task.FromResult(new JoinCode.Abstractions.Interfaces.AgentInfo { Id = id, Description = o.Description, Role = o.Role, Variant = o.Variant, Status = AgentStatus.Running });
                });
            Agents.Setup(a => a.WaitForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
                .Returns((AgentId id, CancellationToken _) => Pending.TryGetValue(id.Value, out var tcs)
                    ? tcs.Task
                    : Task.FromResult(new AgentResult { AgentId = id, Success = false, Output = string.Empty, Error = "unknown agent" }));
            Agents.Setup(a => a.StopAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
                .Returns((AgentId id, CancellationToken ct) => {
                    Stopped.Add(id.Value);
                    if (stopAgent is not null) return stopAgent(id, ct);
                    if (Pending.TryGetValue(id.Value, out var tcs))
                        tcs.TrySetResult(new AgentResult { AgentId = id, Success = false, Output = string.Empty, Error = "stopped" });
                    return Task.FromResult(true);
                });
            Agents.Setup(a => a.SendMessageToAgentAsync(It.IsAny<AgentId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((AgentId id, string message, CancellationToken _) => {
                    SentMessages.Add($"{id.Value}:{message}");
                    return Task.FromResult(true);
                });
            Agents.Setup(a => a.GetAgentActivityHistoryAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
                .Returns((AgentId id, CancellationToken _) => Task.FromResult<IReadOnlyList<AgentActivityEntry>?>(
                    Activity.TryGetValue(id.Value, out var entries) ? entries : null));
            Waker.Setup(w => w.WakeAsync(It.IsAny<SessionId>(), It.IsAny<WakeReason>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((SessionId _, WakeReason _, string text, CancellationToken _) => {
                    WakeTexts.Enqueue(text);
                    return Task.FromResult(WakeOutcome.StartedTurn);
                });
            Service = new SwarmService(Agents.Object, Fs, Waker.Object, worktreeManager, mergeService, processService, options: options, stallMonitor: stallMonitor);
        }

        public SwarmService Service { get; }

        public string[] AgentIds => Spawned.Select((_, i) => $"agent-{i + 1}").ToArray();

        public async Task CompleteAsync(string agentId, string output = "ok", bool success = true, string? error = null, int tokensUsed = 0) {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!Pending.ContainsKey(agentId) && DateTime.UtcNow < deadline) {
                await Task.Delay(10);
            }
            Assert.True(Pending.TryGetValue(agentId, out var tcs), $"agent {agentId} 未启动");
            tcs.TrySetResult(new AgentResult {
                AgentId = AgentId.From(agentId),
                Success = success,
                Output = output,
                Error = success ? null : error ?? "boom",
                TokensUsed = tokensUsed
            });
        }

        public async ValueTask DisposeAsync() {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
            await Service.DisposeAsync();
            await Fs.DisposeAsync();
        }
    }

    private static AtomicTaskSpec Spec(params BeeNodeSpec[] nodes) => new() {
        Batch = 1,
        ScopeItems = ["实现蜂群能力"],
        Boundaries = new SwarmBoundaries {
            AllowedPaths = ["modules/llm/agents_swarm/**"],
            ForbiddenPaths = ["docs/**"]
        },
        AcceptanceItems = ["编译 0 错误", "核心测试通过"],
        Nodes = [.. nodes]
    };

    private static BeeNodeSpec Node(string id, string variant = "code", params string[] dependsOn) => new() {
        Id = id,
        Objective = $"objective-{id}",
        Verification = $"verify-{id}",
        Variant = variant,
        DependsOn = [.. dependsOn],
        AllowedPaths = variant == "code" ? [$"modules/llm/agents_swarm/{id}/**"] : []
    };

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 10000) {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!predicate()) {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("等待条件超时");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Submit_ChainDag_SpawnsReadyNodeThenDependentAndCompletes() {
        await using var h = new Harness();
        var result = await h.Service.SubmitAsync(Spec(Node("research", "search"), Node("impl", "code", "research")), TestSession);

        Assert.True(result.Accepted, result.Message);
        Assert.Equal(SwarmLifecycleState.Running, result.State);
        Assert.Single(h.Spawned);
        Assert.Equal(ExecutorVariant.Search, h.Spawned[0].Variant);
        Assert.Equal(AgentIsolationMode.None, h.Spawned[0].IsolationMode);
        Assert.NotNull(h.Spawned[0].SwarmContext);
        Assert.Contains("swarm_spawn", h.Spawned[0].DeniedTools ?? []);
        Assert.Contains("<swarm-node-context>", h.Spawned[0].Prompt);
        Assert.Contains("没有派发权限", h.Spawned[0].Prompt);
        Assert.Contains("modules/llm/agents_swarm/**", h.Spawned[0].Prompt);
        Assert.Contains("docs/**", h.Spawned[0].Prompt);

        await h.CompleteAsync("agent-1", "调研完成");
        await WaitUntilAsync(() => h.Spawned.Count == 2);
        Assert.Equal(ExecutorVariant.Code, h.Spawned[1].Variant);

        await h.CompleteAsync("agent-2", "实现完成");
        await WaitUntilAsync(() => h.Service.GetAsync(result.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
        var record = await h.Service.GetAsync(result.SwarmId);
        Assert.NotNull(record);
        Assert.All(record.Nodes, n => Assert.Equal(SwarmBeeState.Completed, n.Status));
        Assert.Contains(record.Events, e => e.Kind == SwarmEventKinds.SwarmCompleted);
        Assert.Contains(h.WakeTexts, t => t.Contains("swarm_completed"));
    }

    [Fact]
    public async Task Submit_InvalidDag_RejectedFailClosed() {
        await using var h = new Harness();
        var spec = Spec(Node("a", "code", "b"), Node("b", "code", "a"));

        var result = await h.Service.SubmitAsync(spec, TestSession);

        Assert.False(result.Accepted);
        Assert.Contains("dag_invalid", result.Message);
        Assert.Empty(h.Spawned);
    }

    [Fact]
    public async Task SubmitBatch_OverlappingAllowedPaths_RejectsBoth() {
        await using var h = new Harness();
        var a = Spec(Node("a", "code"));
        var b = new AtomicTaskSpec {
            Batch = 1,
            ScopeItems = ["实现蜂群能力"],
            Boundaries = new SwarmBoundaries { AllowedPaths = ["modules/llm/agents_swarm/**"], ForbiddenPaths = ["docs/**"] },
            AcceptanceItems = ["编译 0 错误", "核心测试通过"],
            Nodes = [Node("b", "code")]
        };

        var results = await h.Service.SubmitBatchAsync([a, b], TestSession);

        Assert.Equal(2, results.Count);
        Assert.All(results, r => {
            Assert.False(r.Accepted);
            Assert.Contains("same_batch_path_overlap", r.Message);
        });
        Assert.Empty(h.Spawned);
    }

    [Fact]
    public async Task Witness_ParallelIndependentWriteBees_RequireDisjointPaths() {
        await using var h = new Harness();
        var overlapping = new AtomicTaskSpec {
            Batch = 1,
            ScopeItems = ["并行写蜂路径不得相交"],
            Boundaries = new SwarmBoundaries { AllowedPaths = ["modules/**"], ForbiddenPaths = ["docs/**"] },
            AcceptanceItems = ["编译 0 错误"],
            Nodes = [
                new BeeNodeSpec { Id = "a", Objective = "oa", Verification = "va", Variant = "code", AllowedPaths = ["modules/a/**"] },
                new BeeNodeSpec { Id = "b", Objective = "ob", Verification = "vb", Variant = "code", AllowedPaths = ["modules/a/x.cs"] }
            ]
        };

        var result = await h.Service.SubmitAsync(overlapping, TestSession);

        Assert.False(result.Accepted);
        Assert.Contains("dag_invalid", result.Message);
    }

    [Fact]
    public async Task Shadow_ValidatesAndPersistsWithoutSpawnOrEvents() {
        await using var h = new Harness(new SwarmFormationOptions { Shadow = true });

        var result = await h.Service.SubmitAsync(Spec(Node("only", "search")), TestSession);

        Assert.True(result.Accepted);
        Assert.True(result.Shadow);
        Assert.Empty(h.Spawned);
        Assert.Empty(h.WakeTexts);
        var record = await h.Service.GetAsync(result.SwarmId);
        Assert.NotNull(record);
        Assert.True(record.Shadow);
        Assert.Empty(record.Events);
    }

    [Fact]
    public async Task Control_InterruptThenReplace_RoutesReplacementAndCompletes() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);

        var interrupted = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest { Action = "interrupt", All = true, Reason = "方向调整" });
        Assert.True(interrupted.Success, interrupted.Message);
        Assert.Contains("agent-1", h.Stopped);

        var replaced = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest { Action = "replace", NodeIds = ["impl"] });
        Assert.True(replaced.Success, replaced.Message);
        await WaitUntilAsync(() => h.Spawned.Count == 2);
        await h.CompleteAsync("agent-2", "替换后完成");

        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Equal(2, record.Nodes.Count);
        Assert.Equal(SwarmBeeState.Replaced, record.Nodes[0].Status);
        Assert.Equal("impl-r2", record.Nodes[1].NodeId.Value);
        Assert.Equal("impl", record.Nodes[1].ReplacedFrom);
        Assert.Equal(2, record.Nodes[1].Attempt);
        Assert.Contains("方向调整", h.Spawned[1].Prompt);
        Assert.Contains("替换自节点 impl", h.Spawned[1].Prompt);
        Assert.Equal(SwarmBeeState.Completed, record.Nodes[1].Status);
    }

    [Fact]
    public async Task Interrupt_CapturesPartialOutput_AndPublishesInEventAndStatus() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        await WaitUntilAsync(() => h.Spawned.Count == 1);
        h.Activity["agent-1"] = [
            new AgentActivityEntry { Timestamp = DateTime.UtcNow, Type = AgentActivityType.Content, Text = "已完成接口草案" },
            new AgentActivityEntry { Timestamp = DateTime.UtcNow.AddSeconds(1), Type = AgentActivityType.Content, Text = "发现边界冲突，需回抛" }
        ];

        var interrupted = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest { Action = "interrupt", All = true, Reason = "方向调整" });
        Assert.True(interrupted.Success, interrupted.Message);
        Assert.Contains("发现边界冲突，需回抛", interrupted.Message);

        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Equal(SwarmBeeState.Interrupted, record.Nodes[0].Status);
        Assert.Contains("已完成接口草案", record.Nodes[0].Output);
        Assert.Contains("回灌部分输出", record.Events.First(e => e.Kind == SwarmEventKinds.BeeInterrupted).Summary);
        var status = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest { Action = "status" });
        Assert.Contains("发现边界冲突", status.Message);
    }

    [Fact]
    public async Task DeliverVerification_FeedsRunningVerificationBee_AndInjectsIntoLaterPrompt() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code"), Node("verify", "verification", "impl")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        await WaitUntilAsync(() => h.Spawned.Count == 1);
        await h.CompleteAsync("agent-1", "impl done");
        await WaitUntilAsync(() => h.Spawned.Count == 2);

        var delivered = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest {
            Action = "deliver_verification",
            Output = "dotnet build: 0 error(s)",
            Success = true,
            Commands = "dotnet build"
        });
        Assert.True(delivered.Success, delivered.Message);
        Assert.Contains("（verify）", delivered.Message);
        Assert.Contains("agent-2:<verification_delivery>", string.Join("\n", h.SentMessages));
        Assert.Contains("dotnet build: 0 error(s)", string.Join("\n", h.SentMessages));
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Single(record.VerificationDeliveries);
        Assert.Contains(record.Events, e => e.Kind == SwarmEventKinds.VerificationDelivered);

        var replaced = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest { Action = "replace", NodeIds = ["verify"] });
        Assert.True(replaced.Success, replaced.Message);
        await WaitUntilAsync(() => h.Spawned.Count == 3);
        Assert.Contains("dotnet build: 0 error(s)", h.Spawned[2].Prompt);
        await h.CompleteAsync("agent-3", "verify done");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
    }

    [Fact]
    public async Task FailedBee_EmitsBeeFailedThenSwarmUnmetWithDeferredReport() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);

        await h.CompleteAsync("agent-1", "partial", success: false);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);

        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Contains(record.Events, e => e.Kind == SwarmEventKinds.BeeFailed);
        Assert.Contains(record.Events, e => e.Kind == SwarmEventKinds.SwarmUnmet && e.Report is not null);
        Assert.NotNull(record.Report);
        Assert.Equal(record.Spec.AcceptanceItems.Count, record.Report.DeferredItems.Count);
    }

    [Fact]
    public async Task FailedBee_WithExplicitAcceptanceItems_DeferredReportMapsRealUnmetItems() {
        await using var h = new Harness();
        var spec = Spec(
            new BeeNodeSpec { Id = "a", Objective = "实现 A", Verification = "验证 A", Variant = "search", AcceptanceItems = ["编译 0 错误"] },
            new BeeNodeSpec { Id = "b", Objective = "实现 B", Verification = "验证 B", Variant = "search", AcceptanceItems = ["核心测试通过"] });
        var submitted = await h.Service.SubmitAsync(spec, TestSession);
        Assert.True(submitted.Accepted, submitted.Message);

        await h.CompleteAsync("agent-1", "A done");
        await h.CompleteAsync("agent-2", "B failed", success: false);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record?.Report);
        Assert.Equal(["核心测试通过"], record.Report.DeferredItems);
        Assert.Equal(["编译 0 错误"], record.Report.CompletedItems);
        Assert.Contains("归因=node_mapping", record.Report.Reason);
    }

    [Fact]
    public async Task Submit_AfterDependencyUnmet_Rejected() {
        await using var h = new Harness();
        var first = await h.Service.SubmitAsync(Spec(Node("first", "search")), TestSession);
        await h.CompleteAsync("agent-1", "fail", success: false);
        await WaitUntilAsync(() => h.Service.GetAsync(first.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);

        var dependent = new AtomicTaskSpec {
            Batch = 1,
            ScopeItems = ["后续依赖蜂群"],
            Boundaries = new SwarmBoundaries { AllowedPaths = ["modules/llm/agents_swarm/**"], ForbiddenPaths = ["docs/**"] },
            AcceptanceItems = ["编译 0 错误"],
            DependsOn = [first.SwarmId.Value],
            Nodes = [Node("next", "search")]
        };
        var second = await h.Service.SubmitAsync(dependent, TestSession);

        Assert.False(second.Accepted);
        Assert.Contains("dependency_unmet", second.Message);
    }

    [Fact]
    public async Task Delete_StopsRunningBeeAndMarksDeleted() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);

        var deleted = await h.Service.DeleteAsync(submitted.SwarmId);

        Assert.True(deleted);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Deleted);
        Assert.Contains("agent-1", h.Stopped);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Equal(SwarmLifecycleState.Deleted, record.State);
        Assert.Contains(record.Events, e => e.Kind == SwarmEventKinds.SwarmDeleted);
    }

    [Fact]
    public async Task Delete_SlowStop_ReturnsWhileDeletingThenArchivesAfterGrace() {
        await using var h = new Harness(
            new SwarmFormationOptions { DeleteGraceMs = 1000 },
            stopAgent: async (_, ct) => {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return true;
            });
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);

        var deleted = await h.Service.DeleteAsync(submitted.SwarmId).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(deleted);
        var during = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(during);
        Assert.Equal(SwarmLifecycleState.Deleting, during.State);
        Assert.Contains("agent-1", h.Stopped);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Deleted, timeoutMs: 15000);
        var after = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(after);
        Assert.Equal(SwarmLifecycleState.Deleted, after.State);
        Assert.Contains(after.Events, e => e.Kind == SwarmEventKinds.SwarmDeleted);
    }

    [Fact]
    public async Task NodeCompletion_CarriesTokensUsedIntoRecord() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "search")), TestSession);

        await h.CompleteAsync("agent-1", "done", tokensUsed: 321);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Equal(321, record.Nodes[0].TokensUsed);
    }

    [Fact]
    public async Task PartialFailure_BelowDeferredThreshold_CompletesWithReport() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("a", "search"), Node("b", "search")), TestSession);

        await h.CompleteAsync("agent-1", "done-a");
        await h.CompleteAsync("agent-2", "fail-b", success: false, error: "boom");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.NotNull(record.Report);
        Assert.Single(record.Report.DeferredItems);
        Assert.Single(record.Report.CompletedItems);
        Assert.Contains(record.Events, e => e.Kind == SwarmEventKinds.SwarmCompleted && e.Report is not null);
    }

    [Fact]
    public async Task PartialFailure_AboveDeferredThreshold_FinishesUnmet() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("a", "search"), Node("b", "search"), Node("c", "search")), TestSession);

        await h.CompleteAsync("agent-1", "done-a");
        await h.CompleteAsync("agent-2", "fail-b", success: false, error: "boom");
        await h.CompleteAsync("agent-3", "fail-c", success: false, error: "boom");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.NotNull(record.Report);
        Assert.Equal(2, record.Report.DeferredItems.Count);
        Assert.Empty(record.Report.CompletedItems);
    }

    [Fact]
    public async Task Rehydrate_RunningOrphans_ClosedAsUnmet() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var agents = new Mock<IAgentService>();
        agents.Setup(a => a.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JoinCode.Abstractions.Interfaces.AgentInfo { Id = "orphan-agent", Description = "orphan" });
        agents.Setup(a => a.WaitForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .Returns(() => TcsFactory.Create<AgentResult>().Task);

        var first = new SwarmService(agents.Object, fs, options: new SwarmFormationOptions());
        var submitted = await first.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        await first.DisposeAsync();

        var second = new SwarmService(agents.Object, fs, options: new SwarmFormationOptions());
        var count = await second.RehydrateAsync(TestSession);
        var record = await second.GetAsync(submitted.SwarmId);

        Assert.Equal(1, count);
        Assert.NotNull(record);
        Assert.Equal(SwarmLifecycleState.Unmet, record.State);
        Assert.Equal(SwarmBeeState.Failed, record.Nodes[0].Status);
        Assert.Contains("orphan_after_restart", record.Nodes[0].Error);
        Assert.NotNull(record.Report);
        await second.DisposeAsync();
    }

    [Fact]
    public async Task Wait_ReturnsEachEventOnceAndReportsPending() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);

        var initial = await h.Service.WaitAsync(TestSession, [submitted.SwarmId], 0);
        Assert.True(initial.Pending);
        Assert.Empty(initial.Events);

        await h.CompleteAsync("agent-1", "done");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);

        var after = await h.Service.WaitAsync(TestSession, [submitted.SwarmId], 0);
        Assert.False(after.Pending);
        Assert.Contains(after.Events, e => e.Kind == SwarmEventKinds.SwarmCompleted);

        var second = await h.Service.WaitAsync(TestSession, [submitted.SwarmId], 0);
        Assert.Empty(second.Events);
    }

    [Fact]
    public async Task Wait_BeeFilter_ReturnsOnlyMatchingEventsAndKeepsOthers() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("a"), Node("b")), TestSession);

        await h.CompleteAsync("agent-1", "done-a");
        await h.CompleteAsync("agent-2", "done-b");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);

        var onlyA = await h.Service.WaitAsync(TestSession, [submitted.SwarmId], 0, default, BeeNodeId.From("a"));
        Assert.Single(onlyA.Events);
        Assert.Equal("a", onlyA.Events[0].NodeId?.Value);
        Assert.Equal(SwarmEventKinds.BeeCompleted, onlyA.Events[0].Kind);

        var onlyB = await h.Service.WaitAsync(TestSession, [submitted.SwarmId], 0, default, BeeNodeId.From("b"));
        Assert.Single(onlyB.Events);
        Assert.Equal("b", onlyB.Events[0].NodeId?.Value);

        var rest = await h.Service.WaitAsync(TestSession, [submitted.SwarmId], 0);
        Assert.DoesNotContain(rest.Events, e => e.NodeId?.Value == "a" || e.NodeId?.Value == "b");
        Assert.Contains(rest.Events, e => e.Kind == SwarmEventKinds.SwarmCompleted);
    }

    [Fact]
    public async Task Worktree_OutOfBoundaryDiff_FailsNodeAndSkipsMerge() {
        var repoRoot = Path.Combine(Path.GetTempPath(), "swarm-repo");
        var worktree = new Mock<IAgentWorktreeManager>();
        worktree.SetupGet(w => w.IsWorktreeIsolationEnabled).Returns(true);
        worktree.Setup(w => w.GetWorktreeSessionAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AgentId id, CancellationToken _) => new AgentWorktreeSession {
                AgentId = id,
                OriginalCwd = DirectoryPath.From(repoRoot),
                GitRootPath = DirectoryPath.From(repoRoot),
                WorktreePath = DirectoryPath.From(Path.Combine(repoRoot, "wt", id.Value)),
                BranchName = GitBranchName.Parse($"worktree-{id.Value}"),
                CreatedAt = DateTime.UtcNow
            });
        var merge = new Mock<IWorktreeMergeService>();
        var process = new Mock<IProcessService>();
        process.Setup(p => p.ExecuteAsync(It.IsAny<ProcessOptions>(), It.IsAny<CancellationToken>()))
            .Returns((ProcessOptions o, CancellationToken _) => Task.FromResult(new ProcessResult {
                ExitCode = 0,
                StandardOutput = o.ArgumentList.Contains("ls-files")
                    ? "docs/leak.md\n"
                    : "modules/llm/agents_swarm/impl/ok.cs\n",
                StandardError = string.Empty,
                ExecutionTime = TimeSpan.Zero
            }));
        await using var h = new Harness(worktreeManager: worktree.Object, mergeService: merge.Object, processService: process.Object);

        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        await h.CompleteAsync("agent-1", "done");

        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Equal(SwarmBeeState.Failed, record.Nodes[0].Status);
        Assert.Contains("boundary_violation", record.Nodes[0].Error);
        Assert.Contains("docs/leak.md", record.Nodes[0].Error);
        merge.Verify(m => m.MergeToTargetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<WorktreeMergeStrategy>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Worktree_MergeConflict_FailsNodeAsMergeConflict() {
        var repoRoot = Path.Combine(Path.GetTempPath(), "swarm-repo");
        var worktree = new Mock<IAgentWorktreeManager>();
        worktree.SetupGet(w => w.IsWorktreeIsolationEnabled).Returns(true);
        worktree.Setup(w => w.GetWorktreeSessionAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AgentId id, CancellationToken _) => new AgentWorktreeSession {
                AgentId = id,
                OriginalCwd = DirectoryPath.From(repoRoot),
                GitRootPath = DirectoryPath.From(repoRoot),
                WorktreePath = DirectoryPath.From(Path.Combine(repoRoot, "wt", id.Value)),
                BranchName = GitBranchName.Parse($"worktree-{id.Value}"),
                CreatedAt = DateTime.UtcNow
            });
        var merge = new Mock<IWorktreeMergeService>();
        merge.Setup(m => m.MergeToTargetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<WorktreeMergeStrategy>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorktreeMergeResult {
                SourceWorktreePath = "s",
                TargetWorktreePath = "t",
                IsSuccess = false,
                HadConflicts = true,
                Error = "conflict",
                ConflictFiles = ["modules/llm/agents_swarm/impl/ok.cs"]
            });
        var process = new Mock<IProcessService>();
        process.Setup(p => p.ExecuteAsync(It.IsAny<ProcessOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessResult { ExitCode = 0, StandardOutput = string.Empty, StandardError = string.Empty, ExecutionTime = TimeSpan.Zero });
        await using var h = new Harness(worktreeManager: worktree.Object, mergeService: merge.Object, processService: process.Object);

        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        await h.CompleteAsync("agent-1", "done");

        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.Equal(SwarmBeeState.Failed, record.Nodes[0].Status);
        Assert.Contains("merge_conflict", record.Nodes[0].Error);
    }

    [Fact]
    public async Task StallSignal_EmitsBeeStalledWithoutStopping_ThenCompletionStillAccepted() {
        var monitor = new FakeStallMonitor();
        await using var h = new Harness(stallMonitor: monitor);
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        Assert.Single(h.Spawned);

        monitor.Raise(AgentId.From("agent-1"), "NoOutput", DateTimeOffset.UtcNow);

        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.Nodes[0].Status == SwarmBeeState.Stalled);
        var stalled = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(stalled);
        Assert.Equal(SwarmLifecycleState.Running, stalled.State);
        Assert.Contains(stalled.Events, e => e.Kind == SwarmEventKinds.BeeStalled && e.NodeId?.Value == "impl");
        Assert.Empty(h.Stopped);
        Assert.Contains(h.WakeTexts, t => t.Contains("bee_stalled"));

        await h.CompleteAsync("agent-1", "恢复完成");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
        var done = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(done);
        Assert.Equal(SwarmBeeState.Completed, done.Nodes[0].Status);
        Assert.Null(done.Nodes[0].Error);
    }

    [Fact]
    public async Task SnapshotKeepRounds_TrimsHistoryAcrossReplacements() {
        await using var h = new Harness(new SwarmFormationOptions { SnapshotKeepRounds = 2 });
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);

        await h.CompleteAsync("agent-1", "第一次失败", success: false);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);
        var replace1 = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest { Action = "replace", NodeIds = ["impl"] });
        Assert.True(replace1.Success, replace1.Message);
        await WaitUntilAsync(() => h.Spawned.Count == 2);
        await h.CompleteAsync("agent-2", "第二次失败", success: false);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);

        var replace2 = await h.Service.ControlAsync(submitted.SwarmId, new SwarmControlRequest { Action = "replace", NodeIds = ["impl-r2"] });
        Assert.True(replace2.Success, replace2.Message);
        await WaitUntilAsync(() => h.Spawned.Count == 3);
        await h.CompleteAsync("agent-3", "第三次失败", success: false);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);

        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        var latest = record.Nodes.Single(n => n.NodeId.Value == "impl-r2-r3");
        Assert.Equal(2, latest.Snapshots.Count);
        Assert.All(latest.Snapshots, snapshot => Assert.True(snapshot.Attempt >= 2));
        Assert.Equal([2, 3], latest.Snapshots.Select(snapshot => snapshot.Attempt).ToArray());
    }

    [Fact]
    public async Task FaultCascade_CancelsAllInFlightBeesAndPersistsFault() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("a", "code"), Node("b", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        Assert.Equal(2, h.Spawned.Count);

        await h.Service.CancelInFlightOnFaultAsync(submitted.SwarmId, new InvalidOperationException("mailbox-fault"));

        Assert.Contains("agent-1", h.Stopped);
        Assert.Contains("agent-2", h.Stopped);
        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.All(record.Nodes, node => {
            Assert.Equal(SwarmBeeState.Failed, node.Status);
            Assert.Contains("swarm_fault", node.Error);
        });
        Assert.Equal(SwarmLifecycleState.Unmet, record.State);
    }

    [Fact]
    public async Task QuotaFailure_MapsLlmInfraError_AndNoSchedulerTokenGate() {
        await using var h = new Harness();
        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        Assert.Null(h.Spawned[0].TokenBudget);

        await h.CompleteAsync("agent-1", "partial", success: false, error: "insufficient_quota: balance exhausted");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);

        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        Assert.StartsWith("llm_infra_error:", record.Nodes[0].Error);
        Assert.Contains(record.Events, e => e.Kind == SwarmEventKinds.BeeFailed && e.Summary.Contains("llm_infra_error"));
    }

    [Fact]
    public async Task Submit_SlowSpawnAgentAsync_ReturnsAcceptedImmediatelyAndRegistersAgentLater() {
        await using var h = new Harness();
        var gate = TcsFactory.Create<JoinCode.Abstractions.Interfaces.AgentInfo>();
        h.Agents.Setup(a => a.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .Returns((AgentSpawnOptions o, CancellationToken _) => {
                h.Spawned.Add(o);
                return gate.Task;
            });
        h.Pending["agent-late"] = TcsFactory.Create<AgentResult>();

        var submitted = await h.Service.SubmitAsync(Spec(Node("impl", "code")), TestSession)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(submitted.Accepted, submitted.Message);
        Assert.Single(h.Spawned);
        var before = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(before);
        Assert.Equal(SwarmBeeState.Running, before.Nodes[0].Status);
        Assert.Null(before.Nodes[0].AgentId);

        gate.TrySetResult(new JoinCode.Abstractions.Interfaces.AgentInfo {
            Id = "agent-late", Description = "late", Role = AgentRole.Executor, Variant = ExecutorVariant.Code, Status = AgentStatus.Running
        });
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.Nodes[0].AgentId?.Value == "agent-late");

        await h.CompleteAsync("agent-late", "done");
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Completed);
    }

    [Fact]
    public async Task SpawnFailure_WithDependentNode_MarksDependentBlockedAndFinalizesUnmet() {
        await using var h = new Harness();
        h.Agents.Setup(a => a.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("spawn boom"));

        var submitted = await h.Service.SubmitAsync(Spec(Node("a", "search"), Node("b", "code", "a")), TestSession);
        Assert.True(submitted.Accepted, submitted.Message);
        await WaitUntilAsync(() => h.Service.GetAsync(submitted.SwarmId).GetAwaiter().GetResult()?.State == SwarmLifecycleState.Unmet);

        var record = await h.Service.GetAsync(submitted.SwarmId);
        Assert.NotNull(record);
        var first = record.Nodes.Single(n => n.NodeId.Value == "a");
        var dependent = record.Nodes.Single(n => n.NodeId.Value == "b");
        Assert.Equal(SwarmBeeState.Failed, first.Status);
        Assert.Contains("spawn_failed", first.Error);
        Assert.Equal(SwarmBeeState.Blocked, dependent.Status);
        Assert.Contains("dependency_failed", dependent.Error);
        Assert.NotNull(record.Report);
        Assert.Equal(2, record.Report.DeferredItems.Count);
    }

    [Fact]
public async Task Submit_WhenActiveSwarmsAtLimit_RejectsCapacityExceeded() {
        await using var h = new Harness(new SwarmFormationOptions { MaxActiveSwarms = 1 });
        var first = await h.Service.SubmitAsync(Spec(Node("a", "search")), TestSession);
        var second = await h.Service.SubmitAsync(Spec(Node("b", "search")), TestSession);

        Assert.True(first.Accepted, first.Message);
        Assert.False(second.Accepted);
        Assert.Contains("capacity_exceeded", second.Message);
    }

    [Fact]
    public async Task Submit_NodeModelOverride_PassesThroughOnlyWhenModelSwitchEnabled() {
        var node = new BeeNodeSpec {
            Id = "impl", Objective = "o", Verification = "v", Variant = "search", Model = "model-node"
        };
        var baseSpec = Spec(node);
        var spec = new AtomicTaskSpec {
            Batch = baseSpec.Batch, ScopeItems = baseSpec.ScopeItems, Boundaries = baseSpec.Boundaries,
            AcceptanceItems = baseSpec.AcceptanceItems, Nodes = baseSpec.Nodes, Model = "model-default"
        };

        await using var enabled = new Harness(new SwarmFormationOptions { AllowModelPassthrough = true });
        var first = await enabled.Service.SubmitAsync(spec, TestSession);
        Assert.True(first.Accepted, first.Message);
        Assert.Equal("model-node", enabled.Spawned[0].Model);

        await using var disabled = new Harness(new SwarmFormationOptions { AllowModelPassthrough = false });
        var second = await disabled.Service.SubmitAsync(spec, TestSession);
        Assert.True(second.Accepted, second.Message);
        Assert.Null(disabled.Spawned[0].Model);
    }

    private sealed class FakeStallMonitor : ISubAgentStallMonitor {
        private Action<SubAgentStallSignal>? _handler;
        public IDisposable SubscribeStalled(Action<SubAgentStallSignal> handler) {
            _handler = handler;
            return new Unsubscriber(() => _handler = null);
        }
        public void Raise(AgentId agentId, string kind, DateTimeOffset at) =>
            _handler?.Invoke(new SubAgentStallSignal(agentId, kind, at));
        private sealed class Unsubscriber(Action dispose) : IDisposable {
            private int _disposed;
            public void Dispose() {
                if (Interlocked.Exchange(ref _disposed, 1) == 0) dispose();
            }
        }
    }
}
