// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace AsyncFileLock;

/// <summary>
/// 紧凑 JSON 选项 — WriteIndented=false,用于 JSONL 单行序列化(TranscriptJsonContext 默认带缩进,多行)
/// </summary>
internal static class LinkVerificationJsonOptions
{
    public static readonly JsonSerializerOptions Compact = new JsonSerializerOptions(TranscriptJsonContext.Default.Options)
    {
        WriteIndented = false,
        TypeInfoResolver = TranscriptJsonContext.Default.Options.TypeInfoResolver
    };
}

/// <summary>
/// 多链路验证测试 — 每条链路验证一个关键的并发文件操作场景
/// 链路ID格式: LINK-{NNN}
///
/// LINK-001: 文件租约并发互斥 — 多任务并发写同一文件
/// LINK-002: HighWaterMarkManager 原子递增 — 多任务并发递增无跳号
/// LINK-003: 并发 JSONL 追加 — 多任务追加 JSONL 无损坏
/// LINK-004: MultiLease 多路径锁死锁预防 — 不同顺序请求同一组文件按序获取
/// LINK-005: FileShare.ReadWrite 并发读写 — 读取时不阻塞写入
/// LINK-006: 文件租约超时 — 另一个 async 流持锁时请求应超时
/// LINK-007: HighWaterMarkManager 读-改-写原子性 — Update 不丢失
/// LINK-008: 同链重入同一把租约 — 立即失败，绝不等待
/// LINK-009: async 链只保留活动节点 — 长循环取放租约不把链拉长
/// LINK-010: 租约路径比较器跟随平台大小写敏感性 — Linux 不得折叠 /A 与 /a
/// LINK-011: 租约获取共享超时预算 — 进程内 + 跨进程两阶段合计不超过配置上限
/// LINK-012: 继承活动链的 Task.Run 后继 — 保守判为同链重入，立即失败
/// </summary>
[CollectionDefinition(nameof(LinkVerificationCollection), DisableParallelization = true)]
public sealed class LinkVerificationCollection;

[Collection(nameof(LinkVerificationCollection))]
public sealed class LinkVerificationTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly IFileSystem _fs;
    private readonly string _testRoot;

    public LinkVerificationTests(ITestOutputHelper output)
    {
        _output = output;
        _fs = new PhysicalFileSystem();
        _testRoot = Path.Combine(Path.GetTempPath(), $"JoinCode_LinkTest_{Guid.NewGuid():N}");
        _fs.CreateDirectory(_testRoot);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try
        {
            if (_fs.DirectoryExists(_testRoot))
                _fs.DeleteDirectory(_testRoot, recursive: true);
        }
        catch (IOException ex)
        {
            _output.WriteLine($"Cleanup skipped: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-001: FileLockService 并发互斥
    // 场景: 多个任务并发写同一文件，验证锁互斥保护数据完整性
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_001_FileLockService_ConcurrentWrite_ShouldSerializeAccess()
    {
        const string linkId = "LINK-001";
        var filePath = Path.Combine(_testRoot, "concurrent-write.txt");
        const int taskCount = 2;
        const int writesPerTask = 3;

        _output.WriteLine($"[{linkId}] Starting: {taskCount} tasks x {writesPerTask} writes each");

        var tasks = Enumerable.Range(0, taskCount).Select(taskId =>
            WriteWithLockAsync(filePath, taskId, writesPerTask));

        await Task.WhenAll(tasks).ConfigureAwait(true);

        var lines = await _fs.ReadAllLinesAsync(filePath).ConfigureAwait(true);
        _output.WriteLine($"[{linkId}] Total lines written: {lines.Length}");

        lines.Length.Should().Be(taskCount * writesPerTask,
            $"each of {taskCount} tasks should write {writesPerTask} lines");

        foreach (var line in lines)
        {
            line.Should().MatchRegex(@"^task-\d+-write-\d+$",
                "every line should be a complete write entry, no partial or mixed lines");
        }

        _output.WriteLine($"[{linkId}] PASSED: All {lines.Length} lines are complete and properly formatted");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    private async Task WriteWithLockAsync(string filePath, int taskId, int writeCount)
    {
        for (var i = 0; i < writeCount; i++)
        {
            await using var lease = await NamedMutexMailboxLock
                .AcquireAsync(filePath, TimeSpan.FromSeconds(30))
                .ConfigureAwait(true);

            var existing = _fs.FileExists(filePath)
                ? await _fs.ReadAllTextAsync(filePath).ConfigureAwait(true)
                : string.Empty;

            var newLine = $"task-{taskId}-write-{i}";
            var content = string.IsNullOrEmpty(existing)
                ? newLine + "\n"
                : existing + newLine + "\n";

            await _fs.WriteAllTextAsync(filePath, content).ConfigureAwait(true);
        }
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-002: HighWaterMarkManager 原子递增
    // 场景: 多个任务并发调用 IncrementAndGetAsync，验证值单调递增无跳号
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_002_HighWaterMarkManager_ConcurrentIncrement_ShouldBeMonotonic()
    {
        const string linkId = "LINK-002";
        var taskDir = Path.Combine(_testRoot, "hwm");
        _fs.CreateDirectory(taskDir);

        var options = TaskDirectoryOptionsBuilder.Create()
            .WithTaskDirectoryPath(taskDir)
            .Build();

        var factory = new InMemoryKvStoreLeaseFactory();
        using var manager = new HighWaterMarkManager(factory, options.GetHighWaterMarkKey());
        const int incrementCount = 20;
        const int taskCount = 5;

        _output.WriteLine($"[{linkId}] Starting: {taskCount} tasks x {incrementCount} increments each");

        var results = new ConcurrentBag<int>();

        var tasks = Enumerable.Range(0, taskCount).Select(_ =>
            IncrementMultipleAsync(manager, incrementCount, results));

        await Task.WhenAll(tasks).ConfigureAwait(true);

        var resultList = results.ToList();

        resultList.Count.Should().Be(taskCount * incrementCount,
            $"should have {taskCount * incrementCount} unique increment results");

        resultList.Distinct().Count().Should().Be(resultList.Count,
            "all increment results should be unique, no duplicates");

        var sorted = resultList.OrderBy(v => v).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            sorted[i].Should().Be(i + 1,
                $"value at position {i} should be {i + 1}, no gaps or duplicates");
        }

        _output.WriteLine($"[{linkId}] PASSED: All {resultList.Count} values are unique and monotonically increasing from 1 to {resultList.Count}");
    }

    private static async Task IncrementMultipleAsync(
        HighWaterMarkManager manager, int count, ConcurrentBag<int> results)
    {
        for (var i = 0; i < count; i++)
        {
            var value = await manager.IncrementAndGetAsync().ConfigureAwait(true);
            results.Add(value);
        }
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-003: 并发 JSONL 追加
    // 场景: 多个任务使用 FileLockService 并发追加 JSONL 行，验证无行损坏
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_003_ConcurrentJsonlAppend_ShouldNotCorruptLines()
    {
        const string linkId = "LINK-003";
        var filePath = Path.Combine(_testRoot, "concurrent.json");

        await _fs.WriteAllTextAsync(filePath, string.Empty).ConfigureAwait(true);

        const int taskCount = 3;
        const int entriesPerTask = 10;

        _output.WriteLine($"[{linkId}] Starting: {taskCount} tasks x {entriesPerTask} entries each");

        var tasks = Enumerable.Range(0, taskCount).Select(taskId =>
            AppendJsonlWithLockAsync(filePath, taskId, entriesPerTask));

        await Task.WhenAll(tasks).ConfigureAwait(true);

        var lines = await _fs.ReadAllLinesAsync(filePath).ConfigureAwait(true);
        var nonEmptyLines = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();

        _output.WriteLine($"[{linkId}] Total non-empty lines: {nonEmptyLines.Count}");

        nonEmptyLines.Count.Should().Be(taskCount * entriesPerTask,
            $"should have {taskCount * entriesPerTask} non-empty lines");

        var validCount = 0;
        foreach (var line in nonEmptyLines)
        {
            var entry = JsonSerializer.Deserialize(line, TranscriptJsonContext.Default.TranscriptEntry);
            entry.Should().NotBeNull("every line should be a valid TranscriptEntry JSON");
            validCount++;
        }

        validCount.Should().Be(nonEmptyLines.Count,
            "all lines should be valid JSON");

        _output.WriteLine($"[{linkId}] PASSED: All {validCount} lines are valid TranscriptEntry JSON");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    private async Task AppendJsonlWithLockAsync(string filePath, int taskId, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await using var lease = await NamedMutexMailboxLock
                .AcquireAsync(filePath, TimeSpan.FromSeconds(30))
                .ConfigureAwait(true);

            var entry = new TranscriptEntry
            {
                Role = "user",
                Content = $"task-{taskId}-entry-{i}",
                Timestamp = DateTime.UtcNow
            };
            var line = JsonSerializer.Serialize(entry, LinkVerificationJsonOptions.Compact);
            await _fs.AppendAllTextAsync(filePath, line + "\n").ConfigureAwait(true);
        }
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-004: MultiLease 多路径锁死锁预防
    // 场景: 两个任务以不同顺序请求相同文件锁，验证不死锁
    // ─────────────────────────────────────────────────────────────

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task LINK_004_MultiLease_DifferentOrder_ShouldNotDeadlock()
    {
        const string linkId = "LINK-004";
        var fileA = Path.Combine(_testRoot, "file-a.txt");
        var fileB = Path.Combine(_testRoot, "file-b.txt");

        await _fs.WriteAllTextAsync(fileA, "A").ConfigureAwait(true);
        await _fs.WriteAllTextAsync(fileB, "B").ConfigureAwait(true);

        _output.WriteLine($"[{linkId}] Starting: 2 tasks acquiring locks in opposite order");

        var task1 = Task.Run(async () =>
        {
            await using var leases = await MultiLease.AcquireAsync(
                [fileA, fileB], TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            await _fs.WriteAllTextAsync(fileA, "task1-A").ConfigureAwait(true);
            await _fs.WriteAllTextAsync(fileB, "task1-B").ConfigureAwait(true);
            await Task.Delay(100).ConfigureAwait(true);
            return "task1-done";
        });

        var task2 = Task.Run(async () =>
        {
            await using var leases = await MultiLease.AcquireAsync(
                [fileB, fileA], TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            await _fs.WriteAllTextAsync(fileA, "task2-A").ConfigureAwait(true);
            await _fs.WriteAllTextAsync(fileB, "task2-B").ConfigureAwait(true);
            return "task2-done";
        });

        var timeout = TimeSpan.FromSeconds(15);
        var allResults = await Task.WhenAll(task1, task2).WaitAsync(timeout).ConfigureAwait(true);

        allResults.Should().Contain("task1-done");
        allResults.Should().Contain("task2-done");

        var contentA = await _fs.ReadAllTextAsync(fileA).ConfigureAwait(true);
        var contentB = await _fs.ReadAllTextAsync(fileB).ConfigureAwait(true);

        var isTask1Final = contentA == "task1-A" && contentB == "task1-B";
        var isTask2Final = contentA == "task2-A" && contentB == "task2-B";

        (isTask1Final || isTask2Final).Should().BeTrue(
            "files should be in a consistent state written by one task");

        _output.WriteLine($"[{linkId}] PASSED: No deadlock, final state: A={contentA}, B={contentB}");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-005: FileShare.ReadWrite 并发读写
    // 场景: 一个任务写入文件，另一个任务同时读取，验证读取不被阻塞
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_005_FileShare_ReadWrite_ConcurrentAccess_ShouldNotBlock()
    {
        const string linkId = "LINK-005";
        var filePath = Path.Combine(_testRoot, "readwrite-test.txt");

        await _fs.WriteAllTextAsync(filePath, "initial\n").ConfigureAwait(true);

        _output.WriteLine($"[{linkId}] Starting: concurrent read/write with FileShare.ReadWrite");

        var writeCompleted = new TaskCompletionSource<string>();
        var readCompleted = new TaskCompletionSource<string>();
        var readStarted = new TaskCompletionSource<bool>();

        // 写入任务
        var writeTask = Task.Run(async () =>
        {
            await using var stream = _fs.CreateStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            await using var writer = new StreamWriter(stream) { AutoFlush = true };

            for (var i = 0; i < 10; i++)
            {
                await writer.WriteLineAsync($"write-line-{i}").ConfigureAwait(true);
                if (i == 2)
                    readStarted.SetResult(true);
                await Task.Delay(50).ConfigureAwait(true);
            }

            writeCompleted.SetResult("write-done");
        });

        // 读取任务
        var readTask = Task.Run(async () =>
        {
            await readStarted.Task.ConfigureAwait(true);
            await Task.Delay(100).ConfigureAwait(true);

            await using var stream = _fs.CreateStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var content = await reader.ReadToEndAsync().ConfigureAwait(true);

            readCompleted.SetResult(content);
        });

        var timeout = TimeSpan.FromSeconds(10);
        var writeResult = await writeCompleted.Task.WaitAsync(timeout).ConfigureAwait(true);
        var readResult = await readCompleted.Task.WaitAsync(timeout).ConfigureAwait(true);
        await Task.WhenAll(writeTask, readTask).ConfigureAwait(true);

        writeResult.Should().Be("write-done");
        readResult.Should().Contain("initial", "should see initial content");

        _output.WriteLine($"[{linkId}] PASSED: Concurrent read/write completed without blocking");
        _output.WriteLine($"[{linkId}] Read content length: {readResult.Length} chars");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-006: 文件租约超时
    // 场景: 一个 async 流持有锁，另一个 async 流请求锁应超时
    // ─────────────────────────────────────────────────────────────

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task LINK_006_FileLease_LockTimeout_ShouldFail()
    {
        const string linkId = "LINK-006";
        var filePath = Path.Combine(_testRoot, "lock-timeout.txt");

        _output.WriteLine($"[{linkId}] Starting: lock timeout test");

        var lease1 = await NamedMutexMailboxLock
            .AcquireAsync(filePath, TimeSpan.FromSeconds(5))
            .ConfigureAwait(true);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 必须是「另一个 async 流」的争用：同流再拿同一把锁会被重入守卫立即拒绝（见 LINK-008），
        // 那种自锁没有等待价值，等满超时只会把死锁伪装成慢调用。SuppressFlow 让子任务不带入当前租约链。
        // AsyncFlowControl 必须在创建它的线程上 Undo —— 只在同步块里创建任务，await 放到块外。
        Task<Exception?> contenderTask;
        using (var flow = System.Threading.ExecutionContext.SuppressFlow()) {
            contenderTask = Task.Run(async () => {
                try {
                    await using var other = await NamedMutexMailboxLock
                        .AcquireAsync(filePath, TimeSpan.FromSeconds(2))
                        .ConfigureAwait(true);
                    return (Exception?)null;
                } catch (Exception ex) {
                    return ex;
                }
            });
        }
        var failure = await contenderTask.ConfigureAwait(true);
        sw.Stop();

        failure.Should().BeOfType<TimeoutException>("another async flow must wait and then time out");
        sw.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1),
            "genuine cross-flow contention should wait close to the timeout duration");

        lease1.Release();

        await using var lease3 = await NamedMutexMailboxLock
            .AcquireAsync(filePath, TimeSpan.FromSeconds(5))
            .ConfigureAwait(true);

        _output.WriteLine($"[{linkId}] PASSED: Lock timeout works correctly, waited {sw.ElapsedMilliseconds}ms");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-008: 同一 async 流重入同一把文件租约 → 立即失败，绝不等待
    // 场景: 外层持锁后调用会再次加锁的文件服务（TASK159 Save / TASK160 Delete 的真实形态）。
    // 这里直接打 NamedMutexMailboxLock（不经文件服务），等价于 Agent 发现 / 邮箱 Actor / KV 租约
    // 那些直连调用方 —— 重入守卫必须在租约类型内部，而不是靠某个包装层替它们兜住。
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_008_FileLease_SameFlowReentrancy_FailsFast()
    {
        const string linkId = "LINK-008";
        var filePath = Path.Combine(_testRoot, "same-flow-reentrancy.txt");

        var outer = await NamedMutexMailboxLock
            .AcquireAsync(filePath, TimeSpan.FromSeconds(5))
            .ConfigureAwait(true);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var act = async () => {
            await using var inner = await NamedMutexMailboxLock
                .AcquireAsync(filePath, TimeSpan.FromSeconds(10))
                .ConfigureAwait(true);
        };
        var ex = await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(true);
        sw.Stop();

        ex.Which.Message.Should().Contain("重入", "失败原因必须可归因，不能只报 timeout");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1),
            "self-deadlock must be rejected immediately, not after the 10s timeout");

        outer.Release();

        await using var afterRelease = await NamedMutexMailboxLock
            .AcquireAsync(filePath, TimeSpan.FromSeconds(5))
            .ConfigureAwait(true);

        _output.WriteLine($"[{linkId}] PASSED: same-flow reentrancy rejected in {sw.ElapsedMilliseconds}ms");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-009: async 链只保留活动节点
    // 场景: 一次任务里顺序取放上千次租约（写日志、批量改文件）——链长必须等于嵌套层数，
    // 不能等于「本流累计取过多少次租约」，否则每次获取都要遍历整条链，退化成 O(n²)。
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void LINK_009_LeaseFlowChain_DoesNotGrowWithSequentialAcquisitions()
    {
        const string linkId = "LINK-009";
        const int rounds = 20000;

        var outer = LeaseFlowContext.Enter();
        var sw = System.Diagnostics.Stopwatch.StartNew();

        for (var i = 0; i < rounds; i++) {
            var inner = LeaseFlowContext.Enter();
            inner.ActiveIds().Count.Should().Be(2, "占位记录只需要包含真实嵌套的活动节点");
            inner.Deactivate();
        }

        sw.Stop();
        outer.Deactivate();

        // 未剪枝时链长随 rounds 线性增长，每次 ActiveIds 都要走完整条链 → 4 亿次节点遍历。
        // 实测未剪枝 20000 轮 ≈ 1.5s，剪枝后 ≈ 5ms；取 400ms 作为上限（两端各留数十倍余量）。
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(400),
            $"链必须只保留活动节点，否则 {rounds} 次取放会退化成 O(n²)");

        _output.WriteLine($"[{linkId}] PASSED: {rounds} rounds in {sw.ElapsedMilliseconds}ms");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-010: 租约路径比较器跟随平台
    // 场景: Windows 路径大小写不敏感可以去重；Linux 上 /A 与 /a 是不同文件，
    // 若固定用 OrdinalIgnoreCase 去重，copy/move 会漏锁其中一边。
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public void LINK_010_LeasePathComparer_FollowsPlatformCaseSensitivity() {
        const string linkId = "LINK-010";
        var expected = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        MultiLease.PathComparer.Should().BeSameAs(expected,
            "租约路径去重/排序必须使用与底层文件系统一致的大小写规则");

        _output.WriteLine($"[{linkId}] PASSED: comparer={MultiLease.PathComparer.GetType().Name}");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-011: 租约获取共享超时预算
    // 场景: 进程内占位先等一段时间，跨进程租约仍被外部持有。旧实现把完整 timeout
    // 再传给第二阶段，总耗时约 2×timeout；修复后两阶段合计不超过配置上限。
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_011_LeaseAcquire_SharesTimeoutBudgetAcrossStages() {
        const string linkId = "LINK-011";
        const int holdMs = 600;
        const int timeoutMs = 1500;
        var filePath = Path.Combine(_testRoot, "timeout-budget.txt");
        var fullPath = Path.GetFullPath(filePath);
        var lockKey = OperatingSystem.IsWindows() ? fullPath.ToLowerInvariant() : fullPath;

        // 外部进程视角：只持有跨进程租约，不占进程内占位。
        using var externalLease = await CrossProcessLock
            .AcquireAsync(lockKey, TimeSpan.Zero, CancellationToken.None)
            .ConfigureAwait(true);

        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = Task.Run(async () => {
            await InProcessLeaseRegistry
                .ClaimAsync(lockKey, Timeout.InfiniteTimeSpan, CancellationToken.None)
                .ConfigureAwait(true);
            claimed.SetResult();
            await Task.Delay(holdMs).ConfigureAwait(true);
            InProcessLeaseRegistry.Release(lockKey);
        });
        await claimed.Task.ConfigureAwait(true);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Func<Task> act = async () => {
            await using var lease = await NamedMutexMailboxLock
                .AcquireAsync(filePath, TimeSpan.FromMilliseconds(timeoutMs))
                .ConfigureAwait(true);
        };
        await act.Should().ThrowAsync<TimeoutException>().ConfigureAwait(true);
        sw.Stop();
        await holder.ConfigureAwait(true);

        sw.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(timeoutMs - 300),
            "两阶段都要真实等待，不能靠提前失败蒙混过关");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(timeoutMs + 400),
            "进程内等待已经消耗的时间必须从跨进程阶段的预算里扣掉");

        _output.WriteLine($"[{linkId}] PASSED: {sw.ElapsedMilliseconds}ms <= {timeoutMs}ms budget");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-012: 继承活动链的后继任务按同链处理
    // 场景: 外层持锁时 Task.Run 派生的子任务继承活动节点。若父任务等待子任务，
    // 子任务再等锁就会形成环；因此保守地立即判重入，而不是等满超时。
    // LINK-006 用 SuppressFlow 构造的才是「另一个 async 流」的正常争用。
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_012_InheritedFlowChild_RejectedAsSameChain() {
        const string linkId = "LINK-012";
        var filePath = Path.Combine(_testRoot, "inherited-flow.txt");

        var outer = await NamedMutexMailboxLock
            .AcquireAsync(filePath, TimeSpan.FromSeconds(5))
            .ConfigureAwait(true);

        var failure = await Task.Run(async () => {
            try {
                await using var inner = await NamedMutexMailboxLock
                    .AcquireAsync(filePath, TimeSpan.FromSeconds(10))
                    .ConfigureAwait(true);
                return (Exception?)null;
            } catch (Exception ex) {
                return ex;
            }
        }).ConfigureAwait(true);

        failure.Should().BeOfType<InvalidOperationException>(
            "继承活动链的后继任务必须快速失败，不能把潜在环等待成 10s 超时");
        if (failure is null) throw new InvalidOperationException("测试前置失败：未捕获任何异常");
        failure.Message.Should().Contain("重入");
        outer.Release();

        _output.WriteLine($"[{linkId}] PASSED: inherited child rejected as same flow");
    }

    // ─────────────────────────────────────────────────────────────
    // LINK-007: HighWaterMarkManager 读-改-写原子性
    // 场景: 并发 Read + Update 操作，验证 Update 不丢失
    // ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task LINK_007_HighWaterMarkManager_ReadUpdateAtomicity_ShouldNotLoseUpdates()
    {
        const string linkId = "LINK-007";
        var taskDir = Path.Combine(_testRoot, "hwm-atomic");
        _fs.CreateDirectory(taskDir);

        var options = TaskDirectoryOptionsBuilder.Create()
            .WithTaskDirectoryPath(taskDir)
            .Build();

        var factory = new InMemoryKvStoreLeaseFactory();
        using var manager = new HighWaterMarkManager(factory, options.GetHighWaterMarkKey());

        await manager.UpdateAsync(0).ConfigureAwait(true);

        const int updateCount = 10;
        var updateTasks = Enumerable.Range(1, updateCount).Select(i =>
            manager.UpdateAsync(i));

        await Task.WhenAll(updateTasks).ConfigureAwait(true);

        var finalValue = await manager.ReadAsync().ConfigureAwait(true);
        finalValue.Should().BeOneOf(Enumerable.Range(1, updateCount).ToArray(),
            "final value should be one of the update values, not lost");

        _output.WriteLine($"[{linkId}] Final value: {finalValue}");
        _output.WriteLine($"[{linkId}] PASSED: Read-Update atomicity verified");
    }
}
