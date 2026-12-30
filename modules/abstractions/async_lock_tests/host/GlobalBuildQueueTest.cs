namespace Core.Utils;

/// <summary>
/// GlobalBuildQueue 单元测试 — 验证串行执行、背压、取消、队列状态。
/// </summary>
public class GlobalBuildQueueTest {
    [Fact]
    public async Task EnqueueAsync_SingleRequest_ExecutedSuccessfully() {
        await using var queue = new GlobalBuildQueue(static (req, ct) =>
            ValueTask.FromResult(new GlobalBuildResult {
                RequestId = req.RequestId,
                Success = true,
                Output = "build ok",
                Duration = TimeSpan.FromMilliseconds(10)
            }));

        var request = CreateRequest(RequestId.From("build-1"));
        var result = await queue.EnqueueAsync(request, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.RequestId.Should().Be(RequestId.From("build-1"));
    }

    [Fact]
    public async Task EnqueueAsync_MultipleRequests_ExecutedSerially() {
        var executionOrder = new ConcurrentQueue<RequestId>();

        await using var queue = new GlobalBuildQueue((req, ct) => {
            executionOrder.Enqueue(req.RequestId);
            return ValueTask.FromResult(new GlobalBuildResult {
                RequestId = req.RequestId,
                Success = true,
                Output = "",
                Duration = TimeSpan.FromMilliseconds(50)
            });
        });

        var requests = Enumerable.Range(0, 5)
            .Select(i => CreateRequest(RequestId.From($"build-{i}")))
            .ToArray();

        var tasks = requests.Select(r => queue.EnqueueAsync(r, CancellationToken.None)).ToArray();
        var results = await Task.WhenAll(tasks);

        results.Should().HaveCount(5);
        results.Should().AllSatisfy(r => r.Success.Should().BeTrue());
        executionOrder.Should().HaveCount(5);
        executionOrder.Should().BeEquivalentTo(new[] { RequestId.From("build-0"), RequestId.From("build-1"), RequestId.From("build-2"), RequestId.From("build-3"), RequestId.From("build-4") });
    }

    [Fact]
    public async Task EnqueueAsync_ExecutorThrows_ReturnsFailedResult() {
        await using var queue = new GlobalBuildQueue((req, ct) =>
            throw new InvalidOperationException("build failed"));

        var request = CreateRequest(RequestId.From("build-fail"));
        var result = await queue.EnqueueAsync(request, CancellationToken.None);

        result.Success.Should().BeFalse();
        result.Output.Should().Contain("build failed");
    }

    [Fact]
    public async Task CurrentBuild_SetDuringExecution_NullAfterCompletion() {
        var tcs = new TaskCompletionSource();
        await using var queue = new GlobalBuildQueue(async (req, ct) => {
            await tcs.Task;
            return new GlobalBuildResult {
                RequestId = req.RequestId,
                Success = true,
                Output = "",
                Duration = TimeSpan.Zero
            };
        });

        var request = CreateRequest(RequestId.From("long-build"));
        var buildTask = queue.EnqueueAsync(request, CancellationToken.None);

        await TestWaitHelper.WaitUntilAsync(() => queue.CurrentBuild is not null, TimeSpan.FromMilliseconds(500));
        queue.CurrentBuild!.RequestId.Should().Be(RequestId.From("long-build"));

        tcs.SetResult();
        await buildTask;

        await TestWaitHelper.WaitUntilAsync(() => queue.CurrentBuild is null, TimeSpan.FromMilliseconds(500));
        queue.CurrentBuild.Should().BeNull();
    }

    [Fact]
    public async Task GetQueueState_ReturnsCurrentState() {
        await using var queue = new GlobalBuildQueue(static (req, ct) =>
            ValueTask.FromResult(new GlobalBuildResult {
                RequestId = req.RequestId,
                Success = true,
                Output = "",
                Duration = TimeSpan.Zero
            }));

        var state = queue.GetQueueState();
        state.PendingCount.Should().Be(0);
        state.RunningCount.Should().Be(0);

        var request = CreateRequest(RequestId.From("build-1"));
        await queue.EnqueueAsync(request);

        var stateAfter = queue.GetQueueState();
        stateAfter.RunningCount.Should().Be(0, "编译完成后应为 0");
    }

    [Fact]
    public async Task OutputAsync_ProducesBuildEvents() {
        await using var queue = new GlobalBuildQueue(static (req, ct) =>
            ValueTask.FromResult(new GlobalBuildResult {
                RequestId = req.RequestId,
                Success = true,
                Output = "ok",
                Duration = TimeSpan.FromMilliseconds(10)
            }));

        var events = new List<GlobalBuildEvent>();
        using var cts = new CancellationTokenSource();
        var consumeTask = Task.Run(async () => {
            await foreach (var evt in queue.OutputAsync(cts.Token))
                events.Add(evt);
        }, cts.Token);

        // 确定性驱动 Handle: 本用例只验证 OutputAsync 的事件流, 不依赖 Consumer 线程调度。
        // EnqueueAsync 的 Ask 等待由同文件其他用例覆盖; 此处走 Ask 会在 CI 并发高压下撞 10s 超时。
        queue.ProcessSingleCommand(new EnqueueGlobalBuildCmd(CreateRequest(RequestId.From("build-1"))), CancellationToken.None)
            .Should().BeTrue();

        await TestWaitHelper.WaitUntilAsync(() => events.Count >= 2, TimeSpan.FromMilliseconds(500));

        cts.Cancel();
        await Task.WhenAny(consumeTask, Task.Delay(1000));

        events.Should().HaveCountGreaterThanOrEqualTo(2);
        events[0].Should().BeOfType<GlobalBuildStartedEvt>();
        events.Should().Contain(e => e is GlobalBuildCompletedEvt);
    }

    private static GlobalBuildRequest CreateRequest(RequestId id) => new() {
        RequestId = id,
        ProjectPath = "test.csproj",
        Arguments = Array.Empty<string>(),
        RequestingProcessId = ProcessId.From(Environment.ProcessId.ToString())
    };
}