// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Hands.Tests.Build;

/// <summary>
/// BuildQueueRouter 单元测试 — 验证多 Worker 并行编译、提交/等待/取消/查询。
/// </summary>
public class BuildQueueRouterTests {
    [Fact]
    public async Task SubmitAsync_ReturnsBuildId() {
        await using var sut = await CreateSut();
        var request = CreateRequest();

        var buildId = await sut.SubmitAsync(request, CancellationToken.None).ConfigureAwait(true);

        buildId.Should().NotBeNullOrEmpty();
        buildId.Should().StartWith("b-");
    }

    [Fact]
    public async Task WaitAsync_ReturnsResult_WhenBuildCompletes() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("Build succeeded.", ""));

        await using var sut = await CreateSut(actuator: shellMock.Object);
        var request = CreateRequest();

        var buildId = await sut.SubmitAsync(request, CancellationToken.None).ConfigureAwait(true);
        var result = await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        result.Should().NotBeNull();
        result.BuildId.Should().Be(buildId);
        result.ExitCode.Should().Be(0);
        result.Output.Should().Be("Build succeeded.");
    }

    [Fact]
    public async Task WaitAsync_ReturnsFailedResult_WhenBuildFails() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.FailureResult("Build failed.", "error output", "stderr"));

        await using var sut = await CreateSut(actuator: shellMock.Object);
        var request = CreateRequest();

        var buildId = await sut.SubmitAsync(request, CancellationToken.None).ConfigureAwait(true);
        var result = await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        result.ExitCode.Should().Be(-1);
        result.ErrorOutput.Should().Contain("stderr");
    }

    [Fact]
    public async Task MultipleBuilds_ParallelExecution_WithMultipleWorkers() {
        var buildDelay = TimeSpan.FromMilliseconds(500);
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, int? _, string? _, bool _, CancellationToken ct) => {
                await Task.Delay(buildDelay, ct).ConfigureAwait(true);
                return SystemActuatorExecutionResult.SuccessResult("ok", "");
            });

        await using var sut = await CreateSut(actuator: shellMock.Object, workerCount: 3);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var buildIds = new List<string>();
        for (var i = 0; i < 3; i++) {
            var id = await sut.SubmitAsync(CreateRequest($"build {i}"), CancellationToken.None).ConfigureAwait(true);
            buildIds.Add(id);
        }

        foreach (var id in buildIds) {
            var result = await sut.WaitAsync(id, CancellationToken.None).ConfigureAwait(true);
            result.ExitCode.Should().Be(0);
        }
        sw.Stop();

        sw.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(1200),
            "3 个 Worker 并行执行 3 个 500ms 编译,总时间应远小于串行 1500ms");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task CancelAsync_BuildingBuild_ReturnsTrue() {
        var buildTcs = new TaskCompletionSource<SystemActuatorExecutionResult>();
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async () => await buildTcs.Task.ConfigureAwait(true));

        await using var sut = await CreateSut(actuator: shellMock.Object);
        try
        {
            var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);

            await Task.Delay(100).ConfigureAwait(true);

            var cancelled = await sut.CancelAsync(buildId, CancellationToken.None).ConfigureAwait(true);
            cancelled.Should().BeTrue();

            buildTcs.SetCanceled();

            var entry = sut.GetBuild(buildId);
            entry.Should().NotBeNull();
            entry!.Status.Should().BeOneOf(BuildQueueEntryStatus.Cancelling, BuildQueueEntryStatus.Cancelled);
        }
        finally
        {
            buildTcs.TrySetCanceled();
        }
    }

    [Fact]
    public async Task CancelAsync_NonExistentBuild_ReturnsFalse() {
        await using var sut = await CreateSut();

        var cancelled = await sut.CancelAsync("nonexistent", CancellationToken.None).ConfigureAwait(true);

        cancelled.Should().BeFalse();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task GetBuild_ReturnsEntry() {
        await using var sut = await CreateSut();
        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);

        var entry = sut.GetBuild(buildId);

        entry.Should().NotBeNull();
        entry!.BuildId.Should().Be(buildId);
    }

    [Fact]
    public async Task GetStatus_ReturnsCorrectStatus() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("ok", ""));

        await using var sut = await CreateSut(actuator: shellMock.Object);
        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        var status = sut.GetStatus();

        status.Should().NotBeNull();
        status.PendingCount.Should().Be(0);
        status.IsBuilding.Should().BeFalse();
        status.RecentBuilds.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetOutputRange_ReturnsSpecifiedLines() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("line1\nline2\nline3", ""));

        await using var sut = await CreateSut(actuator: shellMock.Object);
        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        var range = sut.GetOutputRange(buildId, 2, 0);

        range.Should().Be("line2\nline3");
    }

    [Fact]
    public async Task DisposeAsync_DisposesResources() {
        var sut = await CreateSut();
        await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);

        await sut.DisposeAsync().ConfigureAwait(true);

        var act = async () => await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    private static async Task<BuildQueueRouter> CreateSut(
        ISystemActuator? actuator = null,
        int workerCount = 2,
        IPreventSleepService? preventSleepService = null,
        ILogger<BuildQueueRouter>? logger = null) {
        var actuatorMock = actuator ?? Mock.Of<ISystemActuator>();
        var registryMock = new Mock<ISystemActuatorRegistry>();
        registryMock.Setup(r => r.Get(It.IsAny<SystemActuatorKind>())).Returns(actuatorMock);
        return await BuildQueueRouter.CreateAsync(
            actuatorRegistry: registryMock.Object,
            fs: CreateLockFreeFileSystem(),
            workerCount: workerCount,
            preventSleepService: preventSleepService ?? Mock.Of<IPreventSleepService>(),
            logger: logger).ConfigureAwait(true);
    }

    /// <summary>
    /// 每次 CreateStream 都给新的内存流 —— 单测验证的是 Worker 调度并行，不是跨进程锁语义；
    /// 让锁永远"拿到"才能断言 3 个 Worker 并行（同仓库串行由真机与锁测试覆盖）。
    /// </summary>
    private static IFileSystem CreateLockFreeFileSystem() {
        var fs = new Mock<IFileSystem>();
        fs.Setup(f => f.GetCurrentDirectory()).Returns(Path.GetTempPath());
        fs.Setup(f => f.CombinePath(It.IsAny<string[]>()))
            .Returns((string[] paths) => string.Join(Path.DirectorySeparatorChar, paths.Where(p => !string.IsNullOrEmpty(p))));
        fs.Setup(f => f.GetParentPath(It.IsAny<string>())).Returns((string?)null);
        fs.Setup(f => f.CreateStream(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(() => new MemoryStream());
        return fs.Object;
    }

    [Fact]
    public async Task CreateAsync_WithZeroWorkerCount_StillWorks() {
        await using var sut = await CreateSut(workerCount: 0);
        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        buildId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task CreateAsync_WithNegativeWorkerCount_StillWorks() {
        await using var sut = await CreateSut(workerCount: -5);
        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        buildId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task SubmitAsync_ConcurrentSubmits_AllGetUniqueBuildIds() {
        await using var sut = await CreateSut(workerCount: 4);
        const int count = 20;
        var tasks = Enumerable.Range(0, count)
            .Select(_ => sut.SubmitAsync(CreateRequest(), CancellationToken.None))
            .ToArray();
        var buildIds = await Task.WhenAll(tasks).ConfigureAwait(true);
        buildIds.Should().HaveCount(count);
        buildIds.Distinct().Should().HaveCount(count, "所有并发提交应获得唯一 buildId");
    }

    [Fact]
    public async Task WaitAsync_NonExistentBuild_ThrowsInvalidOperationException() {
        await using var sut = await CreateSut();
        var act = async () => await sut.WaitAsync("nonexistent-id", CancellationToken.None).ConfigureAwait(true);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*nonexistent-id*");
    }

    [Fact]
    public async Task GetBuild_NonExistent_ReturnsNull() {
        await using var sut = await CreateSut();
        sut.GetBuild("nonexistent-id").Should().BeNull();
    }

    [Fact]
    public async Task GetOutputRange_NonExistentBuild_ReturnsNotFoundMessage() {
        await using var sut = await CreateSut();
        var result = sut.GetOutputRange("nonexistent-id", 0, 0);
        result.Should().Contain("nonexistent-id");
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_DoesNotThrow() {
        var sut = await CreateSut();
        await sut.DisposeAsync().ConfigureAwait(true);
        var act = async () => await sut.DisposeAsync().ConfigureAwait(true);
        await act.Should().NotThrowAsync();
    }

    private static BuildRequest CreateRequest(string? command = null, string? agentId = null) {
        return new BuildRequest {
            Command = command ?? "dotnet build JoinCode.slnx -c Release",
            AgentId = agentId ?? "test-agent",
        };
    }
}