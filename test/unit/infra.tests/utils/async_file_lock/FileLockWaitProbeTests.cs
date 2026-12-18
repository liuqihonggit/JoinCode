namespace AsyncFileLock;

/// <summary>
/// 锁等待探针 — 验证真实租约争用会被统计为等待/超时证据（看门狗 L3 证据，ADR 0225）。
/// </summary>
public sealed class FileLockWaitProbeTests : IAsyncLifetime {
    private readonly ITestOutputHelper _output;
    private readonly PhysicalFileSystem _fs = new();
    private readonly string _testRoot;

    public FileLockWaitProbeTests(ITestOutputHelper output) {
        _output = output;
        _testRoot = Path.Combine(Path.GetTempPath(), $"JoinCode_LockProbe_{Guid.NewGuid():N}");
        _fs.CreateDirectory(_testRoot);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() {
        try {
            if (_fs.DirectoryExists(_testRoot))
                _fs.DeleteDirectory(_testRoot, recursive: true);
        } catch (IOException ex) {
            _output.WriteLine($"Cleanup skipped: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ContendedLeaseTimeout_IncrementsWaitAndTimeoutEvidence() {
        var probe = new FileLockWaitProbe();
        var before = probe.TryGetSnapshot();
        Assert.NotNull(before);
        var filePath = Path.Combine(_testRoot, "lock-probe.txt");

        var holder = await NamedMutexMailboxLock.AcquireAsync(filePath, TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        // SuppressFlow 构造「另一个 async 流」的正常争用（同链重入会被立即拒绝，不会进入等待计数）。
        Task<Exception?> contenderTask;
        using (ExecutionContext.SuppressFlow()) {
            contenderTask = Task.Run(async () => {
                try {
                    await using var contender = await NamedMutexMailboxLock
                        .AcquireAsync(filePath, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);
                    return (Exception?)null;
                } catch (Exception ex) {
                    return ex;
                }
            });
        }
        var failure = await contenderTask.ConfigureAwait(true);
        holder.Release();

        failure.Should().BeOfType<TimeoutException>();
        var after = probe.TryGetSnapshot();
        Assert.NotNull(after);
        after.TotalWaits.Should().BeGreaterThan(before.TotalWaits, "超时争用必须记一次真实等待");
        after.TimeoutCount.Should().BeGreaterThan(before.TimeoutCount, "超时争用必须记一次等待超时");
        after.MaxWait.Should().BeGreaterThan(TimeSpan.Zero);
        after.LastWaitAt.Should().NotBeNull();
    }
}