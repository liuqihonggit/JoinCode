namespace Core.Tests.Query;

/// <summary>
/// 执行位分流（ADR 0173 P5b-B4）—— QueryEngine 只凭工具名查注册表，决定"前台等不等"。
/// <para>锁四件事：sync 照旧等；backend 立即返回 Pending 且不取消执行体；bounded 到预算转托管而不是杀；
/// 无托管容器时退回旧语义（不能因为登记面存在就把调用吞掉）。</para>
/// </summary>
public sealed class QueryEngineExecutionClassTests {
    private const string PolicyYaml = """
        schema_version: 1
        defaults:
          execution: sync
        groups:
          - id: shell
            execution: bounded
            sync_budget_seconds: 1
            tools:
              - id: slow_bounded
                execution: bounded
                sync_budget_seconds: 1
              - id: quick_sync
                execution: sync
          - id: system
            execution: control
            tools:
              - id: long_backend
                execution: backend
                sync_budget_seconds: 1
              - id: control_slow
                execution: control
          - id: ledger
            execution: sync
            tools:
              - id: ledger_sync
                execution: sync
              - id: ledger_backend
                execution: backend
                sync_budget_seconds: 1
        """;

    private const string IndexYaml = """
        version: 1
        groups:
          - id: shell
            tool_ids: ["slow_bounded", "quick_sync"]
          - id: system
            tool_ids: ["long_backend", "control_slow"]
          - id: ledger
            tool_ids: ["ledger_sync", "ledger_backend"]
        """;

    /// <summary>只提供执行语义与托管容器的服务提供者 —— 不解析任何真实中间件。</summary>
    private sealed class PolicyProvider(
        ToolExecutionPolicy policy, IToolTaskHost? host, IAgentWaker? waker = null,
        IAgentNotificationQueue? notifications = null, IToolRetryLedger? ledger = null) : IServiceProvider {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(ToolExecutionPolicy) ? policy
            : serviceType == typeof(IToolTaskHost) ? host
            : serviceType == typeof(IAgentWaker) ? waker
            : serviceType == typeof(IAgentNotificationQueue) ? notifications
            : serviceType == typeof(IToolRetryLedger) ? ledger
            : null;
    }

    /// <summary>记录入队目标与文本的通知队列替身</summary>
    private sealed class RecordingNotificationQueue : IAgentNotificationQueue {
        private readonly ConcurrentQueue<(AgentId? AgentId, string Xml)> _items = new();

        public IReadOnlyCollection<(AgentId? AgentId, string Xml)> Items => _items;

        public bool HasPendingNotifications => !_items.IsEmpty;

        public int PendingCount => _items.Count;

        public void Enqueue(AgentId? parentAgentId, string notificationXml) => _items.Enqueue((parentAgentId, notificationXml));

        public void EnqueueNotice(
            AgentId? parentAgentId, string notificationXml, string? key, NoticeKind kind, string? handle = null) =>
            _items.Enqueue((parentAgentId, notificationXml));

        public IReadOnlyList<QueuedNotification> DequeueAll(AgentId? currentAgentId = null) => [];
    }

    private sealed class RecordingWaker(WakeOutcome outcome = WakeOutcome.StartedTurn) : IAgentWaker {
        private readonly ConcurrentQueue<(SessionId SessionId, WakeReason Reason, string Text)> _calls = new();
        private int _count;

        public IReadOnlyCollection<(SessionId SessionId, WakeReason Reason, string Text)> Calls => _calls;

        public Task<WakeOutcome> WakeAsync(SessionId sessionId, WakeReason reason, string text, CancellationToken ct = default) {
            _calls.Enqueue((sessionId, reason, text));
            Interlocked.Increment(ref _count);
            return Task.FromResult(outcome);
        }

        public int Count => Volatile.Read(ref _count);

        public AgentWakeStats GetStats() => new(Count, 0, 0, 0, 0);
    }

    private static ToolExecutionPolicy CustomPolicy() =>
        ToolExecutionPolicy.Parse(PolicyYaml, "test-policy.yaml")
            .WithToolGroupIndex(ToolExecutionPolicy.ParseToolGroupIndex(IndexYaml, "test-groups.yaml"));

    private static StreamEvent SingleToolCall(string name) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteString("Id", "call-1");
            writer.WriteString("Name", name);
            writer.WriteString("Arguments", "{}");
            writer.WriteEndObject();
            writer.WriteEndArray();
        }

        using var document = JsonDocument.Parse(stream.ToArray());
        return new StreamEvent {
            Content = "执行工具",
            Metadata = new Dictionary<string, JsonElement> { ["AllToolCalls"] = document.RootElement.Clone() }
        };
    }

    /// <summary>首轮发工具调用，之后只回文本 — 避免引擎反复执行。</summary>
    private sealed class ToolThenDoneQueryService(StreamEvent toolResponse) : IQueryService {
        private int _calls;

        public Task<IReadOnlyList<ApiMessage>> GetApiMessageContentsAsync(
            MessageList chatHistory, ChatOptions? executionSettings = null, IChatClient? kernel = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("测试不走非流式接口");

        public async IAsyncEnumerable<StreamEvent> GetStreamEventContentsAsync(
            MessageList chatHistory, ChatOptions? executionSettings = null, IChatClient? kernel = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default) {
            _calls++;
            await Task.Yield();
            yield return _calls == 1 ? toolResponse : new StreamEvent { Content = "完成" };
        }
    }

    private static QueryEngine CreateEngine(
        IQueryService queryService, Mock<IToolRegistry> registry, IServiceProvider provider, bool allBackground = false,
        IToolPermissionManager? permissionManager = null, QueryEngineConfig? config = null,
        IToolExecutionGateway? toolExecutionGateway = null, bool allForeground = false, bool allForegroundTools = true) {
        var kernel = new Mock<IChatClient>();
        kernel.Setup(k => k.GetChatCompletionService()).Returns(queryService);
        var flags = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default.Flags;
        var flagEnv = flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.AllBackground)].Env;
        using var env = EnvVarScope.Set(flagEnv, allBackground ? "1" : "0");
        if (allForeground) {
            env.Add(flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.AllForeground)].Env, "1")
               .Add(flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.AllForegroundTools)].Env, allForegroundTools ? "1" : "0");
        }
        return new QueryEngine(
            kernel.Object,
            registry.Object,
            Microsoft.Extensions.Options.Options.Create(config ?? new QueryEngineConfig()),
            serviceProvider: provider,
            logger: NullLogger<QueryEngine>.Instance,
            toolExecutionGateway: toolExecutionGateway,
            permissionManager: permissionManager);
    }

    private static async Task<ToolResult> RunSingleToolAsync(QueryEngine engine, string toolName, QueryOptions? options = null) {
        ToolResult? captured = null;
        await foreach (var chunk in engine.QueryAsync("执行工具", new MessageList(), options ?? new QueryOptions()).ConfigureAwait(true)) {
            if (chunk.Type == AgentStreamChunkType.ToolCallEnd && chunk.ToolName == toolName && chunk.ToolResult is { } result)
                captured = result;
        }
        Assert.NotNull(captured);
        return captured;
    }

    /// <summary>取某组的用量快照；该组没有进过预算等待时返回默认值（组名 null、两项为 0）</summary>
    private static ToolGroupUsage UsageOf(string groupId) =>
        BackgroundEventMetrics.GroupsSnapshot().FirstOrDefault(g => g.GroupId == groupId);

    [Fact]
    public async Task BackendTool_ReturnsPendingImmediatelyWithoutCancellingExecution() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                FakeToolTaskHost.BlockingExecution(ct));

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost));
        var result = await RunSingleToolAsync(engine, "long_backend");

        Assert.Equal(ToolResultState.Pending, result.State);
        Assert.False(result.IsError);
        Assert.NotNull(result.BackgroundTaskId);
        var taskId = Assert.IsType<TaskId>(fakeHost.LastTaskId);
        Assert.Contains(taskId.Value, result.GetFirstText(), StringComparison.Ordinal);
        Assert.False(fakeHost.LastCancelled, "backend 分流不能顺手取消执行体");
        Assert.NotNull(fakeHost.LastOptions);
        Assert.Equal(AgentId.From("main"), fakeHost.LastOptions.OwnerAgentId);
        Assert.Equal("coordinator", fakeHost.LastOptions.Bot);
        fakeHost.CancelAll();
    }

    [Fact]
    public async Task BackendTool_InSubAgent_RecordsOwnerAgentIdAndBotType() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                FakeToolTaskHost.BlockingExecution(ct));

        using var scope = new SubAgentContext {
            AgentId = AgentId.From("subagent-7"),
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Code,
            Task = "修复代码"
        }.EnterScope();
        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost));
        var result = await RunSingleToolAsync(engine, "long_backend");

        Assert.Equal(ToolResultState.Pending, result.State);
        Assert.NotNull(fakeHost.LastOptions);
        Assert.Equal(AgentId.From("subagent-7"), fakeHost.LastOptions.OwnerAgentId);
        Assert.Equal("code", fakeHost.LastOptions.Bot);
        fakeHost.CancelAll();
    }

    [Fact]
    public async Task BackendTool_CompletesSynchronously_ReturnsRealResultNotPending() {
        // 模拟真实 ToolTaskHost 的同步完成路径：host.Start 返回前 lifecycle 已经 Completed。
        // 若 QueryEngine 仍无条件发 Pending，就会出现“task_id + Completed 状态”的自相矛盾。
        var host = new SynchronousToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult {
                Content = [new ToolContent { Type = ToolContentType.Text, Text = "already-done" }]
            });

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), host));
        var result = await RunSingleToolAsync(engine, "long_backend");

        Assert.Equal(ToolResultState.Completed, result.State);
        Assert.Equal("already-done", result.GetFirstText());
        Assert.Null(result.BackgroundTaskId);
    }

    [Fact]
    public async Task AllBackground_SlowToolReturnsPendingWithinBoundedEagerWindow() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                FakeToolTaskHost.BlockingExecution(ct));

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("slow_bounded")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost), allBackground: true);
        var result = await RunSingleToolAsync(engine, "slow_bounded");

        Assert.Equal(ToolResultState.Pending, result.State);
        Assert.NotNull(result.BackgroundTaskId);
        Assert.Equal(1, fakeHost.StartCount);
        fakeHost.CancelAll();
    }

    [Fact]
    public async Task AllBackground_PermissionDenied_ReturnsErrorWithoutStartingHost() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "should-not-run" }] });
        var permissions = new Mock<IToolPermissionManager>();
        permissions.Setup(p => p.CheckPermissionAsync(It.IsAny<PermissionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionResult.Denied("deny 模式"));

        await using var engine = CreateEngine(
            new ToolThenDoneQueryService(SingleToolCall("slow_bounded")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost), allBackground: true, permissionManager: permissions.Object);
        var result = await RunSingleToolAsync(engine, "slow_bounded");

        Assert.True(result.IsError);
        Assert.Contains("deny 模式", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Equal(0, fakeHost.StartCount);
    }

    [Fact]
    public async Task AllBackground_PermissionConfirmationRequired_RunsForeground() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "ask-ok" }] });
        var permissions = new Mock<IToolPermissionManager>();
        permissions.Setup(p => p.CheckPermissionAsync(It.IsAny<PermissionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionResult.PendingConfirmation("需要确认"));

        await using var engine = CreateEngine(
            new ToolThenDoneQueryService(SingleToolCall("slow_bounded")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost), allBackground: true, permissionManager: permissions.Object);
        var result = await RunSingleToolAsync(engine, "slow_bounded");

        Assert.Equal(ToolResultState.Completed, result.State);
        Assert.Equal("ask-ok", result.GetFirstText());
        Assert.Equal(0, fakeHost.StartCount);
    }

    [Fact]
    public async Task AllBackground_PermissionGranted_StillBackgrounds() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                FakeToolTaskHost.BlockingExecution(ct));
        var permissions = new Mock<IToolPermissionManager>();
        permissions.Setup(p => p.CheckPermissionAsync(It.IsAny<PermissionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionResult.Granted());

        await using var engine = CreateEngine(
            new ToolThenDoneQueryService(SingleToolCall("slow_bounded")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost), allBackground: true, permissionManager: permissions.Object);
        var result = await RunSingleToolAsync(engine, "slow_bounded");

        Assert.Equal(ToolResultState.Pending, result.State);
        Assert.Equal(1, fakeHost.StartCount);
        fakeHost.CancelAll();
    }

    [Fact]
    public async Task BoundedTool_ExceedingBudget_ReturnsPendingButKeepsRunning() {
        using var fakeHost = new FakeToolTaskHost();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns(async (ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) => {
                started.TrySetResult(true);
                await gate.Task.WaitAsync(ct);
                return new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "built" }] };
            });

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("slow_bounded")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost));
        var result = await RunSingleToolAsync(engine, "slow_bounded");

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ToolResultState.Pending, result.State);
        Assert.False(result.IsError);
        Assert.False(fakeHost.LastCancelled, "预算到期不是取消：执行体必须继续跑");

        // 到点之后任务还在托管中继续，最终能拿到结果 —— 这正是"编译 4 分钟不该被 3 分钟预算杀掉"。
        gate.SetResult(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "built" }] });
        var taskId = Assert.IsType<TaskId>(fakeHost.LastTaskId);
        var completion = fakeHost.TryGetCompletion(taskId);
        Assert.NotNull(completion);
        var final = await completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("built", final.GetFirstText());
    }

    /// <summary>
    /// 超预算率的分母只数 bounded 调用：backend 起即后台、sync 无预算 —— 把它们算进分母，
    /// 比率会被无关调用稀释成"预算很宽松"，调参就会改到反方向（比没有数据更糟）。
    /// </summary>
    [Fact]
    public async Task NonBoundedCalls_DoNotEnterGroupRate() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "ok" }] });

        var systemBefore = UsageOf("system");
        var ledgerBefore = UsageOf("ledger");

        await using (var backendEngine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
                         new PolicyProvider(CustomPolicy(), fakeHost))) {
            await RunSingleToolAsync(backendEngine, "long_backend");
        }

        await using (var syncEngine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("ledger_sync")), registry,
                         new PolicyProvider(CustomPolicy(), fakeHost))) {
            await RunSingleToolAsync(syncEngine, "ledger_sync");
        }

        UsageOf("system").Should().Be(systemBefore, "backend 不等预算，不该凭空造出一个组行");
        UsageOf("ledger").BudgetedCalls.Should().Be(ledgerBefore.BudgetedCalls, "sync 无预算，不该进分母");
        fakeHost.CancelAll();
    }

    /// <summary>bounded 超预算才是分母该配上的分子：一组 1 次预算内调用 1 次超预算，读作 <c>1/1</c></summary>
    /// <summary>
    /// 没有托管容器时 bounded 退回同步执行 —— 它一次预算等待都没经历，分母不能加。
    /// <para>加了就会让 avg 被零等待样本拉低：一个"每次都贴着预算线白等"的组会读成"预算很宽松"，
    /// 调参于是把预算往下改，越改越糟。</para>
    /// </summary>
    [Fact]
    public async Task BoundedWithoutHost_DoesNotEnterGroupDenominator() {
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult());
        var before = UsageOf("shell");

        await using (var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("slow_bounded")), registry,
                         new PolicyProvider(CustomPolicy(), host: null))) {
            await RunSingleToolAsync(engine, "slow_bounded");
        }

        UsageOf("shell").Should().Be(before, "没有托管容器就没有预算等待，这个样本不该进分母");
    }

    [Fact]
    public async Task BoundedTimeout_CountsAsOverBudgetUnderItsGroup() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                FakeToolTaskHost.BlockingExecution(ct));

        var before = UsageOf("shell");

        await using (var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("slow_bounded")), registry,
                         new PolicyProvider(CustomPolicy(), fakeHost))) {
            await RunSingleToolAsync(engine, "slow_bounded");
        }

        var after = UsageOf("shell");
        after.BudgetedCalls.Should().Be(before.BudgetedCalls + 1);
        after.OverBudget.Should().Be(before.OverBudget + 1);
        // 超预算那一次的前台等待就是满预算（1s）：平均值若不含它，会把"每次白等一分钟"读成"几乎没等"
        (after.WaitedMs - before.WaitedMs).Should().BeGreaterThanOrEqualTo(900);
        BackgroundEventMetrics.FormatGroupsLine().Should().Contain($"shell={after.OverBudget}/{after.BudgetedCalls}");
        fakeHost.CancelAll();
    }

    [Fact]
    public async Task SyncTool_ReturnsCompletedInForeground() {        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "read ok" }] });

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("quick_sync")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost));
        var result = await RunSingleToolAsync(engine, "quick_sync");

        Assert.Equal("read ok", result.GetFirstText());
        Assert.Equal(ToolResultState.Completed, result.State);
        Assert.Equal(0, fakeHost.StartCount);
    }

    /// <summary>全前台（ADR 0253）：backend 登记的工具也走前台同步等待 —— 不启动托管、不返回 task_id；且压过 AllBackground=true。</summary>
    [Fact]
    public async Task AllForeground_BackendTool_RunsForegroundWithoutHost() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "done inline" }] });

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost), allBackground: true, allForeground: true);
        var result = await RunSingleToolAsync(engine, "long_backend");

        Assert.Equal(ToolResultState.Completed, result.State);
        Assert.Equal("done inline", result.GetFirstText());
        Assert.Null(result.BackgroundTaskId);
        Assert.Equal(0, fakeHost.StartCount);
    }

    /// <summary>全前台子开关关闭（ADR 0253 消融臂）：总开关开着也回退 AllBackground 托管分流。</summary>
    [Fact]
    public async Task AllForeground_ToolsSwitchOff_KeepsBackgroundOffload() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                FakeToolTaskHost.BlockingExecution(ct));

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost), allBackground: true, allForeground: true, allForegroundTools: false);
        var result = await RunSingleToolAsync(engine, "long_backend");

        Assert.Equal(ToolResultState.Pending, result.State);
        Assert.NotNull(result.BackgroundTaskId);
        Assert.Equal(1, fakeHost.StartCount);
        fakeHost.CancelAll();
    }

    [Fact]
    public async Task BackendTool_WithoutHost_FallsBackToForegroundWait() {
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "legacy" }] });

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), host: null));
        var result = await RunSingleToolAsync(engine, "long_backend");

        // 没有托管容器时不能假装后台化：登记面存在但无人接管，前台等待是唯一可执行解释。
        Assert.Equal("legacy", result.GetFirstText());
        Assert.Equal(ToolResultState.Completed, result.State);
    }

    [Fact]
    public async Task BackendTool_WhenCompletionArrives_WakesSessionOnceWithFinalResult() {
        var waker = new RecordingWaker();
        using var fakeHost = new FakeToolTaskHost();
        var gate = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) => gate.Task.WaitAsync(ct));

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost, waker));
        var result = await RunSingleToolAsync(engine, "long_backend", new QueryOptions { SessionId = SessionId.From("session-b5") });
        var taskId = Assert.IsType<TaskId>(result.BackgroundTaskId);

        gate.SetResult(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "final answer" }] });
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (waker.Count == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);

        var call = Assert.Single(waker.Calls.ToArray());
        Assert.Equal(SessionId.From("session-b5"), call.SessionId);
        Assert.Equal(WakeReason.BackgroundTaskCompleted, call.Reason);
        Assert.Contains(taskId.Value, call.Text, StringComparison.Ordinal);
        Assert.Contains("不是新一次调用", call.Text, StringComparison.Ordinal);
        Assert.Contains("final answer", call.Text, StringComparison.Ordinal);

        // 一次 Pending 只回灌一次：重复叫醒会让主代理把同一结果当成两件事。
        await Task.Delay(150);
        Assert.Equal(1, waker.Count);
    }

    /// <summary>
    /// 会话有在途轮次时，完成结果必须入队而不是丢掉。
    /// <para>这是最常见的一条路径：bounded 到预算转托管时本回合还在继续，完成时 WakeAsync 返回
    /// <c>RunningNoop</c> 且文本不进任何通道 —— 模型手里只有那条 Pending，它不知道要主动来取，
    /// 结果就是"看起来回灌了，实际没人看到"，只能靠重发把同一件事跑第二遍。</para>
    /// </summary>
    [Fact]
    public async Task CompletionWhileTurnRunning_IsQueuedInsteadOfDropped() {
        var waker = new RecordingWaker(WakeOutcome.RunningNoop);
        var queue = new RecordingNotificationQueue();
        using var fakeHost = new FakeToolTaskHost();
        var gate = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) => gate.Task.WaitAsync(ct));

        var completedBefore = BackgroundEventMetrics.Snapshot().ToolTaskCompleted;

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost, waker, queue));
        var result = await RunSingleToolAsync(engine, "long_backend", new QueryOptions { SessionId = SessionId.From("session-busy") });
        var taskId = Assert.IsType<TaskId>(result.BackgroundTaskId);

        gate.SetResult(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "final answer" }] });
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (queue.Items.Count == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);

        var item = Assert.Single(queue.Items.ToArray());
        Assert.Null(item.AgentId);
        Assert.Contains(taskId.Value, item.Xml, StringComparison.Ordinal);
        Assert.Contains("final answer", item.Xml, StringComparison.Ordinal);
        // 送达的是"入队"这条通道，计数要承认它，否则工具面板显示完成 0 次而模型其实已经看到。
        BackgroundEventMetrics.Snapshot().ToolTaskCompleted.Should().Be(completedBefore + 1);
    }

    /// <summary>
    /// 子代理发起的托管任务：结果挂在子代理名下入队，且文本带 agent_id。
    /// <para>子代理回合结束后没有唤醒目标（宿主只为会话登记），只靠唤醒会掉进 NoTarget；
    /// 入队后主代理排空全桶即可看到 —— 但它必须能分辨"这是子代理那次调用"，否则这条结果对它就是天书。</para>
    /// </summary>
    [Fact]
    public async Task SubAgentCompletion_IsQueuedUnderInitiatorWithAgentId() {
        var waker = new RecordingWaker(WakeOutcome.NoTarget);
        var queue = new RecordingNotificationQueue();
        using var fakeHost = new FakeToolTaskHost();
        var gate = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) => gate.Task.WaitAsync(ct));

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("long_backend")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost, waker, queue));

        var subAgent = new SubAgentContext {
            AgentId = AgentId.From("sub-7"), Role = AgentRole.Executor, Task = "跑一个长任务", SessionId = SessionId.From("session-parent"),
        };
        ToolResult? pending = null;
        using (subAgent.EnterScope()) {
            pending = await RunSingleToolAsync(engine, "long_backend", new QueryOptions { SessionId = SessionId.From("session-parent") });
        }
        Assert.Equal(ToolResultState.Pending, pending.State);

        gate.SetResult(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "sub result" }] });
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (queue.Items.Count == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);

        var item = Assert.Single(queue.Items.ToArray());
        Assert.Equal(AgentId.From("sub-7"), item.AgentId);
        Assert.Contains("agent_id=\"sub-7\"", item.Xml, StringComparison.Ordinal);
        Assert.Contains("sub result", item.Xml, StringComparison.Ordinal);
    }

    /// <summary>
    /// backend 的托管只进全局计数、不进按组超预算率 —— 它起即后台，与预算无关。
    /// 若把 backend 算进按组分子，那组会以 <c>1/0</c> 出现（或 100% 被读成"预算偏紧"），
    /// 调参者就会去抬一个从不等预算的组的预算。
    /// </summary>
    [Fact]
    public async Task BackendOffload_CountsGloballyButNotPerGroup() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName name, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                name.Value == "ledger_backend"
                    ? FakeToolTaskHost.BlockingExecution(ct)
                    : Task.FromResult(new ToolResult { Content = [new ToolContent { Type = ToolContentType.Text, Text = "ok" }] }));

        var offloadedBefore = BackgroundEventMetrics.Snapshot().ToolTaskOffloaded;

        await using (var backendEngine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("ledger_backend")), registry,
                         new PolicyProvider(CustomPolicy(), fakeHost))) {
            await RunSingleToolAsync(backendEngine, "ledger_backend");
        }

        BackgroundEventMetrics.Snapshot().ToolTaskOffloaded.Should().Be(offloadedBefore + 1);
        BackgroundEventMetrics.GroupsSnapshot().Should().NotContain(g => g.GroupId == "ledger",
            "backend 不等预算，按组超预算率里不该有它");
        fakeHost.CancelAll();
    }

    [Fact]
    public async Task ControlTool_HardTimeout_CancelsUnderlyingInvocation() {
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) => {
                started.TrySetResult(true);
                return WaitForCancellationAsync(ct, cancelled);
            });

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCall("control_slow")), registry,
            new PolicyProvider(CustomPolicy(), null), config: new QueryEngineConfig { ControlToolBudgetMs = 100 });
        var result = await RunSingleToolAsync(engine, "control_slow");

        Assert.True(result.IsError);
        Assert.Contains("超过硬超时", result.GetFirstText(), StringComparison.Ordinal);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// 同 WaitKey 重复发起守门（DSG066 L6）—— 同一会话已有同目标的在跑任务时不重复启动，
    /// 直接返回带既有 task_id 的 Pending；否则模型在重试/等待期间每重发一次就多开一个后台任务、多一路唤醒。
    /// </summary>
    [Fact]
    public async Task DuplicateWaitKey_WhileSameTargetRunning_ReusesExistingTaskWithoutStartingAgain() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement>? args, CancellationToken ct, ToolProgressCallback? _) =>
                FakeToolTaskHost.BlockingExecution(ct));
        var options = new QueryOptions { SessionId = SessionId.From("session-dup") };
        var provider = new PolicyProvider(CustomPolicy(), fakeHost);

        ToolResult first;
        await using (var engine1 = CreateEngine(new ToolThenDoneQueryService(SingleToolCallWithArgs(
                         "long_backend", """{"description":"等 CI PR#42"}""")), registry, provider)) {
            first = await RunSingleToolAsync(engine1, "long_backend", options);
        }
        ToolResult second;
        await using (var engine2 = CreateEngine(new ToolThenDoneQueryService(SingleToolCallWithArgs(
                         "long_backend", """{"description":"等 CI PR#42"}""")), registry, provider)) {
            second = await RunSingleToolAsync(engine2, "long_backend", options);
        }

        Assert.Equal(ToolResultState.Pending, first.State);
        Assert.Equal(ToolResultState.Pending, second.State);
        Assert.Equal(1, fakeHost.StartCount);
        Assert.Equal(first.BackgroundTaskId, second.BackgroundTaskId);
        Assert.Contains("已在等同一目标", second.GetFirstText(), StringComparison.Ordinal);
        fakeHost.CancelAll();
    }

    /// <summary>
    /// DSG066 P6/P7 — 协议控制键在 QueryEngine 入口被剥离（工具参数里看不到 _retry_max_attempts），
    /// 覆盖值随 ToolTaskStartOptions.Retry 进入托管层；失败台账的历史建议附在 Pending 文本里。
    /// </summary>
    [Fact]
    public async Task ToolCallProtocol_StripsControlKeys_PassesRetryOverride_AndAttachesLedgerAdvice() {
        using var fakeHost = new FakeToolTaskHost();
        var ledger = new FakeRetryLedger();
        const string waitKey = "long_backend:等 CI PR#42";
        ledger.Seed(waitKey, new ToolRetryAdvice(
            2, 1, 3, "HTTP 502", "该目标此前已因瞬态失败耗尽重试 1 次；如需更稳可带 _retry_max_attempts=5 提高本次上限。"));
        Dictionary<string, JsonElement>? capturedArgs = null;
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.ExecuteToolAsync(
                It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .Returns((ToolName _, Dictionary<string, JsonElement> args, CancellationToken ct, ToolProgressCallback? _) => {
                capturedArgs = args;
                return FakeToolTaskHost.BlockingExecution(ct);
            });
        var provider = new PolicyProvider(CustomPolicy(), fakeHost, ledger: ledger);

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCallWithArgs(
            "long_backend", """{"description":"等 CI PR#42","_retry_max_attempts":5}""")), registry, provider);
        var result = await RunSingleToolAsync(engine, "long_backend", new QueryOptions { SessionId = SessionId.From("session-proto") });

        Assert.Equal(ToolResultState.Pending, result.State);
        Assert.Contains("历史失败建议：", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Contains("_retry_max_attempts=5", result.GetFirstText(), StringComparison.Ordinal);
        Assert.NotNull(fakeHost.LastOptions);
        Assert.Equal(waitKey, fakeHost.LastOptions.WaitKey);
        Assert.NotNull(fakeHost.LastOptions.Retry);
        Assert.Equal(5, fakeHost.LastOptions.Retry.MaxAttempts);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (capturedArgs is null && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.NotNull(capturedArgs);
        Assert.False(capturedArgs.ContainsKey("_retry_max_attempts"));
        Assert.True(capturedArgs.ContainsKey("description"));
        fakeHost.CancelAll();
    }

    /// <summary>DSG066 P6 — 未知控制键直接返回协议错误（SV003），不启动托管任务也不执行工具。</summary>
    [Fact]
    public async Task ToolCallProtocol_UnknownControlKey_ReturnsErrorWithoutStartingHostOrTool() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();

        await using var engine = CreateEngine(new ToolThenDoneQueryService(SingleToolCallWithArgs(
            "long_backend", """{"_foo":"bar"}""")), registry, new PolicyProvider(CustomPolicy(), fakeHost));
        var result = await RunSingleToolAsync(engine, "long_backend", new QueryOptions { SessionId = SessionId.From("session-proto") });

        Assert.True(result.IsError);
        Assert.Equal(ToolErrorCode.SchemaValidationUnknownField.ToValue(), result.ErrorCode);
        Assert.Contains("_retry", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Equal(0, fakeHost.StartCount);
        registry.Verify(r => r.ExecuteToolAsync(
            It.IsAny<ToolName>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Never);
    }

    /// <summary>未知工具是确定性校验失败 — 全后台模式下也不得进入托管任务，否则冷启动超过 50ms 捕获窗口会被误报为 Pending。</summary>
    [Fact]
    public async Task UnknownTool_AllBackground_FailsBeforeEnteringHostedTask() {
        using var fakeHost = new FakeToolTaskHost();
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.GetToolAsync(ToolName.Parse("missing_tool"), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IToolHandler?)null);
        var gateway = new Mock<IToolExecutionGateway>();
        gateway.Setup(g => g.ExecuteAsync(
                ToolName.Parse("missing_tool"), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult {
                IsError = true,
                Content = [new ToolContent { Type = ToolContentType.Text, Text = "Tool 'missing_tool' not found." }]
            });

        await using var engine = CreateEngine(
            new ToolThenDoneQueryService(SingleToolCall("missing_tool")), registry,
            new PolicyProvider(CustomPolicy(), fakeHost), allBackground: true, toolExecutionGateway: gateway.Object);
        var result = await RunSingleToolAsync(engine, "missing_tool");

        Assert.True(result.IsError);
        Assert.Equal(0, fakeHost.StartCount);
        gateway.Verify(g => g.ExecuteAsync(
            ToolName.Parse("missing_tool"), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Once);
    }

    private static StreamEvent SingleToolCallWithArgs(string name, string argumentsJson) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteString("Id", "call-1");
            writer.WriteString("Name", name);
            writer.WriteString("Arguments", argumentsJson);
            writer.WriteEndObject();
            writer.WriteEndArray();
        }

        using var document = JsonDocument.Parse(stream.ToArray());
        return new StreamEvent {
            Content = "执行工具",
            Metadata = new Dictionary<string, JsonElement> { ["AllToolCalls"] = document.RootElement.Clone() }
        };
    }

    private static async Task<ToolResult> WaitForCancellationAsync(
        CancellationToken cancellationToken, TaskCompletionSource<bool> cancelled) {
        try {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new ToolResult();
        } catch (OperationCanceledException) {
            cancelled.TrySetResult(true);
            throw;
        }
    }

    /// <summary>同步完成宿主 — 复现真实 ToolTaskHost 在 Start 返回前完成 lifecycle 的路径。</summary>
    private sealed class SynchronousToolTaskHost : IToolTaskHost {
        private Task<ToolResult> _completion = Task.FromResult(new ToolResult());

        public ToolTaskHandle Start(ToolTaskStartOptions options, Func<CancellationToken, Task<ToolResult>> execute) {
            var result = execute(CancellationToken.None).GetAwaiter().GetResult();
            if (options.Lifecycle is not null)
                options.Lifecycle.TryComplete(result, DateTimeOffset.UtcNow);
            _completion = Task.FromResult(result);
            return new ToolTaskHandle(TaskId.From("tooltask-sync"), _completion);
        }

        public ToolTaskSnapshot? TryGet(TaskId taskId) => null;

        public Task<ToolResult>? TryGetCompletion(TaskId taskId) => _completion;

        public IReadOnlyList<ToolTaskSnapshot> List(SessionId? sessionId = null, AgentId? agentId = null) => [];

        public bool TryFindRunningByWaitKey(SessionId? sessionId, string matchKey, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ToolTaskSnapshot? task) {
            task = null;
            return false;
        }

        public bool TryCancel(TaskId taskId) => false;

        public ToolTaskHandle? TryRestart(TaskId taskId) => null;

        public int CancelSession(SessionId sessionId) => 0;

        public int CancelByAgent(AgentId agentId) => 0;
    }

    /// <summary>最小失败台账替身 — 只需按 WaitKey 给出预置建议，覆盖 QueryEngine 的 Pending 建议接线。</summary>
    private sealed class FakeRetryLedger : IToolRetryLedger {
        private readonly Dictionary<string, ToolRetryAdvice> _advice = new(StringComparer.Ordinal);

        public void Seed(string waitKey, ToolRetryAdvice advice) => _advice[waitKey] = advice;

        public void RecordTransientFailure(string? waitKey, string toolName, string errorCode) { }

        public void RecordRetryExhausted(string? waitKey, string toolName, int attempts, string lastError) { }

        public void RecordSuccess(string? waitKey, string toolName) { }

        public bool TryGetAdvice(
            string? waitKey, string toolName, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ToolRetryAdvice? advice) {
            if (_advice.TryGetValue(waitKey ?? "tool:" + toolName, out var found)) {
                advice = found;
                return true;
            }
            advice = null;
            return false;
        }
    }

    /// <summary>最小托管容器 — 只为分流语义提供句柄与完成信号，真宿主行为由 ToolTaskHostTests 覆盖。</summary>
    private sealed class FakeToolTaskHost : IToolTaskHost, IDisposable {
        private readonly Dictionary<string, TaskCompletionSource<ToolResult>> _completions = new(StringComparer.Ordinal);
        private readonly HashSet<string> _cancelled = new(StringComparer.Ordinal);
        private readonly List<ToolTaskSnapshot> _snapshots = [];
        private readonly List<CancellationTokenSource> _tokens = [];
        private bool _disposed;
        private int _seq;

        public int StartCount { get; private set; }
        public ToolTaskStartOptions? LastOptions { get; private set; }
        public TaskId? LastTaskId { get; private set; }
        public bool LastCancelled => LastTaskId is { IsEmpty: false } && _cancelled.Contains(LastTaskId.Value.Value);

        public static Task<ToolResult> BlockingExecution(CancellationToken cancellationToken) =>
            Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(
                _ => new ToolResult(), TaskContinuationOptions.OnlyOnRanToCompletion);

        public ToolTaskHandle Start(ToolTaskStartOptions options, Func<CancellationToken, Task<ToolResult>> execute) {
            StartCount++;
            LastOptions = options;
            var taskId = $"tooltask-fake{++_seq}";
            LastTaskId = TaskId.From(taskId);
            var completion = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _completions[taskId] = completion;
            _snapshots.Add(new ToolTaskSnapshot(
                TaskId.From(taskId), options.ToolName, options.GroupId, options.SessionId,
                DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.Zero, null, null) { WaitKey = options.WaitKey });
            var cts = new CancellationTokenSource();
            _tokens.Add(cts);
            _ = RunAsync(execute, cts.Token, TaskId.From(taskId), completion);
            return new ToolTaskHandle(TaskId.From(taskId), completion.Task);
        }

        private async Task RunAsync(
            Func<CancellationToken, Task<ToolResult>> execute, CancellationToken token, TaskId taskId, TaskCompletionSource<ToolResult> completion) {
            try {
                completion.TrySetResult(await execute(token));
            } catch (OperationCanceledException) {
                _cancelled.Add(taskId.Value);
                completion.TrySetResult(new ToolResult { IsError = true });
            } catch (Exception ex) {
                completion.TrySetException(ex);
            }
        }

        public ToolTaskSnapshot? TryGet(TaskId taskId) => null;

        public Task<ToolResult>? TryGetCompletion(TaskId taskId) => _completions.TryGetValue(taskId.Value, out var t) ? t.Task : null;

        public IReadOnlyList<ToolTaskSnapshot> List(SessionId? sessionId = null, AgentId? agentId = null) =>
            _snapshots.Where(snapshot => sessionId is null || snapshot.SessionId == sessionId)
                .Where(snapshot => agentId is null || snapshot.OwnerAgentId == agentId).ToArray();

        public bool TryFindRunningByWaitKey(SessionId? sessionId, string matchKey, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ToolTaskSnapshot? task) {
            task = _snapshots.FirstOrDefault(snapshot => snapshot.Status == ToolTaskStatus.Running
                && string.Equals(snapshot.WaitKey, matchKey, StringComparison.Ordinal)
                && (sessionId is null || snapshot.SessionId == sessionId));
            return task is not null;
        }

        public bool TryCancel(TaskId taskId) {
            _cancelled.Add(taskId.Value);
            return true;
        }

        public ToolTaskHandle? TryRestart(TaskId taskId) => null;

        public int CancelSession(SessionId sessionId) => 0;

        public int CancelByAgent(AgentId agentId) => 0;

        public void CancelAll() {
            foreach (var id in _completions.Keys) _cancelled.Add(id);
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            foreach (var cts in _tokens) cts.Dispose();
        }
    }
}


