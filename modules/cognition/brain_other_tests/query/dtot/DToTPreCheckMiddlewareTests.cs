namespace Core.Tests.Query.DToT;

/// <summary>
/// D-ToT 中间件契约 — 开关关闭放行、短路不调用 next、异常 fail-open（DSG055 §8.4）。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTPreCheckMiddlewareTests {
    private sealed class FixedProbes : IDToTProbeExecutor {
        public int Hits { get; init; }
        public bool Throw { get; init; }
        public int DelayMs { get; init; }
        public string? LastTask { get; private set; }

        public async Task<DToTHistoryProbeResult> SearchHistoryAsync(string taskDescription, CancellationToken ct) {
            LastTask = taskDescription;
            if (Throw) {
                throw new InvalidOperationException("probe boom");
            }

            if (DelayMs > 0)
                await Task.Delay(DelayMs, ct).ConfigureAwait(true);

            return Hits == 0
                ? new DToTHistoryProbeResult([])
                : new DToTHistoryProbeResult([new DToTProbeHit("docs", "q", Hits, ["docs/a.md:1"])]);
        }

        public Task<DToTCompletionProbeResult> VerifyCompletionAsync(string taskDescription, CancellationToken ct) {
            LastTask = taskDescription;
            if (Throw) {
                throw new InvalidOperationException("probe boom");
            }

            return Task.FromResult(new DToTCompletionProbeResult(CompletionVerdict.Fully, "fully", ["modules/x.cs:1"]));
        }

        public Task<DToTCodeProbeResult> SearchCodeAsync(string description, CancellationToken ct) {
            LastTask = description;
            if (Throw) {
                throw new InvalidOperationException("probe boom");
            }

            return Task.FromResult(new DToTCodeProbeResult(1, "相关代码文件 1 个", ["modules/x.cs"]));
        }
    }

    private static QueryMiddlewareContext CreateContext(string input, bool skipDToT = false) => new() {
        UserInput = input,
        ChatHistory = new MessageList(),
        Options = new QueryOptions { SessionId = SessionId.From("dtot-mw-session"), SkipDToTPreCheck = skipDToT },
        Config = new QueryEngineConfig(),
        Kernel = new Mock<IChatClient>().Object,
        ToolRegistry = new Mock<IToolRegistry>().Object,
    };

    private static DToTPreCheckMiddleware CreateMiddleware(IOFileSystem fileSystem, IDToTProbeExecutor probes, DToTStateStore store, int? budgetMs = null) {
        var catalog = DToTGraphLoader.LoadConfigured(fileSystem);
        if (budgetMs is { } ms) {
            catalog = catalog with { Graph = catalog.Graph with { Budget = catalog.Graph.Budget with { TotalMs = ms } } };
        }

        return new(fileSystem) {
            CatalogOverride = catalog,
            ProbeExecutorOverride = probes,
            StateStoreOverride = store,
        };
    }

    private static DToTStateStore NewStore(IOFileSystem fileSystem) =>
        new(fileSystem, Path.Combine(Path.GetTempPath(), "dtot-mw", Guid.NewGuid().ToString("N")));

    [Fact]
    public async Task InjectedSystemReminder_IsStrippedFromTaskDescription() {
        await using var fileSystem = new IOFileSystem();
        var probes = new FixedProbes { Hits = 2 };
        await using var middleware = CreateMiddleware(fileSystem, probes, NewStore(fileSystem));
        var context = CreateContext("实现增量编译优化\n\n<system-reminder>洞悉用户诉求</system-reminder>");

        await middleware.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None).ConfigureAwait(true);

        probes.LastTask.Should().Be("实现增量编译优化", "注入的 system-reminder 不得成为检索关键词");
    }

    [Fact]
    public async Task BudgetExhausted_PassesThroughInsteadOfReturningEmpty() {
        await using var fileSystem = new IOFileSystem();
        var envName = JccEnvVar.DToTEnabled.ToValue();
        var previous = Environment.GetEnvironmentVariable(envName);
        var calls = 0;
        try {
            Environment.SetEnvironmentVariable(envName, "1");
            await using var middleware = CreateMiddleware(
                fileSystem, new FixedProbes { Hits = 2, DelayMs = 500 }, NewStore(fileSystem), budgetMs: 100);
            var context = CreateContext("实现增量编译优化");

            await middleware.InvokeAsync(context, (_, _) => {
                calls++;
                return Task.CompletedTask;
            }, CancellationToken.None).ConfigureAwait(true);
        } finally {
            Environment.SetEnvironmentVariable(envName, previous);
        }

        calls.Should().Be(1, "预算耗尽必须放行旧链路，不能零产出导致空回合");
    }

    [Fact]
    public async Task SwitchOff_CallsNext() {
        await using var fileSystem = new IOFileSystem();
        var envName = JccEnvVar.DToTEnabled.ToValue();
        var previous = Environment.GetEnvironmentVariable(envName);
        var calls = 0;
        try {
            Environment.SetEnvironmentVariable(envName, "0");
            await using var middleware = CreateMiddleware(fileSystem, new FixedProbes { Hits = 2 }, NewStore(fileSystem));
            var context = CreateContext("实现增量编译优化");

            await middleware.InvokeAsync(context, (_, _) => {
                calls++;
                return Task.CompletedTask;
            }, CancellationToken.None).ConfigureAwait(true);
        } finally {
            Environment.SetEnvironmentVariable(envName, previous);
        }

        calls.Should().Be(1, "开关关闭时必须放行旧链路");
    }

    [Fact]
    public async Task SkipOption_InternalCommandPrompt_CallsNextWithoutSavingState() {
        await using var fileSystem = new IOFileSystem();
        var envName = JccEnvVar.DToTEnabled.ToValue();
        var previous = Environment.GetEnvironmentVariable(envName);
        var store = NewStore(fileSystem);
        var calls = 0;
        try {
            Environment.SetEnvironmentVariable(envName, "1");
            await using var middleware = CreateMiddleware(fileSystem, new FixedProbes { Hits = 2 }, store);
            var context = CreateContext("Performance implications", skipDToT: true);

            await middleware.InvokeAsync(context, (_, _) => {
                calls++;
                return Task.CompletedTask;
            }, CancellationToken.None).ConfigureAwait(true);
        } finally {
            Environment.SetEnvironmentVariable(envName, previous);
        }

        calls.Should().Be(1, "斜杠命令的一次性内部提示词必须放行模型链路");
        store.TryLoad(SessionId.From("dtot-mw-session")).Should().BeNull("跳过检查不得把内部提示词写进会话 D-ToT 快照");
    }

    [Fact]
    public async Task ExistingTaskPurpose_ShortCircuitsWithoutCallingNext() {
        await using var fileSystem = new IOFileSystem();
        var probes = new FixedProbes { Hits = 2 };
        var store = NewStore(fileSystem);
        var calls = 0;

        await using var first = CreateMiddleware(fileSystem, probes, store);
        var context = CreateContext("实现增量编译优化");
        await first.InvokeAsync(context, (_, _) => {
            calls++;
            return Task.CompletedTask;
        }, CancellationToken.None).ConfigureAwait(true);
        // 第一轮：S3 追问，本轮结束
        calls.Should().Be(0, "S3 追问需要用户回答，本轮不进入模型");
        context.OutputReader.TryRead(out var clarifyChunk).Should().BeTrue();
        clarifyChunk.Should().NotBeNull();
        (clarifyChunk?.Content ?? string.Empty).Should().Contain("purpose");

        await using var second = CreateMiddleware(fileSystem, probes, store);
        var resumeContext = CreateContext("1");
        await second.InvokeAsync(resumeContext, (_, _) => {
            calls++;
            return Task.CompletedTask;
        }, CancellationToken.None).ConfigureAwait(true);

        calls.Should().Be(0, "purpose 分支真短路，不调用 next");
        resumeContext.OutputReader.TryRead(out var echoChunk).Should().BeTrue();
        echoChunk.Should().NotBeNull();
        (echoChunk?.Content ?? string.Empty).Should().Contain("[D-ToT 前置检查]");
    }

    [Fact]
    public async Task DefectResume_PublishesChecklistToUserAndPassesThrough() {
        await using var fileSystem = new IOFileSystem();
        var probes = new FixedProbes { Hits = 2 };
        var store = NewStore(fileSystem);

        await using var first = CreateMiddleware(fileSystem, probes, store);
        await first.InvokeAsync(CreateContext("实现增量编译优化"), (_, _) => Task.CompletedTask, CancellationToken.None).ConfigureAwait(true);

        await using var second = CreateMiddleware(fileSystem, probes, store);
        var context = CreateContext("2 现有实现有缺陷");
        var calls = 0;
        await second.InvokeAsync(context, (_, _) => {
            calls++;
            return Task.CompletedTask;
        }, CancellationToken.None).ConfigureAwait(true);

        calls.Should().Be(1, "defect 分支放行主模型");
        context.OutputReader.TryRead(out var checklistChunk).Should().BeTrue("PASS 分支必须把逐条清单暴露给用户");
        (checklistChunk?.Content ?? string.Empty).Should().Contain("[D-ToT 前置检查] 逐条核对");
    }

    [Fact]
    public async Task ProbeFailure_FailsOpenAndCallsNext() {
        await using var fileSystem = new IOFileSystem();
        await using var middleware = CreateMiddleware(fileSystem, new FixedProbes { Throw = true }, NewStore(fileSystem));
        var context = CreateContext("实现增量编译优化");
        var calls = 0;

        await middleware.InvokeAsync(context, (_, _) => {
            calls++;
            return Task.CompletedTask;
        }, CancellationToken.None).ConfigureAwait(true);

        calls.Should().Be(1, "探针异常必须 fail-open");
    }

    [Fact]
    public async Task DownstreamException_PropagatesWithoutReplayingNext() {
        await using var fileSystem = new IOFileSystem();
        await using var middleware = CreateMiddleware(fileSystem, new FixedProbes { Hits = 0 }, NewStore(fileSystem));
        var context = CreateContext("实现全新特性Xyz");
        var calls = 0;

        Func<Task> act = () => middleware.InvokeAsync(context, (_, _) => {
            calls++;
            throw new InvalidOperationException("downstream boom");
        }, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("downstream boom");
        calls.Should().Be(1, "下游异常必须原样抛出，不得被 D-ToT 吞掉并重放 next");
    }
}
