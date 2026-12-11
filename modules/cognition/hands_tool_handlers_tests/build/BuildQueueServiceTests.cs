// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Hands.Tests.Build;

/// <summary>
/// BuildQueueService 单元测试
/// </summary>
public class BuildQueueServiceTests {
    [Fact]
    public async Task SubmitAsync_ReturnsBuildId() {
        await using var sut = CreateSut();
        var request = CreateRequest();

        var buildId = await sut.SubmitAsync(request, CancellationToken.None).ConfigureAwait(true);

        buildId.Should().NotBeNullOrEmpty();
        buildId.Should().StartWith("b-");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task SubmitAsync_EntryExists() {
        await using var sut = CreateSut();
        var request = CreateRequest();

        var buildId = await sut.SubmitAsync(request, CancellationToken.None).ConfigureAwait(true);

        var entry = sut.GetBuild(buildId);
        entry.Should().NotBeNull();
        entry!.BuildId.Should().Be(buildId);
    }

    [Fact]
    public async Task WaitAsync_ReturnsResult_WhenBuildCompletes() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("Build succeeded.", ""));

        await using var sut = CreateSut(actuator: shellMock.Object);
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

        await using var sut = CreateSut(actuator: shellMock.Object);
        var request = CreateRequest();

        var buildId = await sut.SubmitAsync(request, CancellationToken.None).ConfigureAwait(true);
        var result = await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        result.ExitCode.Should().Be(-1);
        result.ErrorOutput.Should().Contain("stderr");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task CancelAsync_BuildingBuild_ReturnsTrue() {
        var buildTcs = new TaskCompletionSource<SystemActuatorExecutionResult>();
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async () => await buildTcs.Task.ConfigureAwait(true));

        await using var sut = CreateSut(actuator: shellMock.Object);
        var request = CreateRequest();

        try
        {
            var buildId = await sut.SubmitAsync(request, CancellationToken.None).ConfigureAwait(true);

            await Task.Delay(200).ConfigureAwait(true);

            var cancelled = await sut.CancelAsync(buildId, CancellationToken.None).ConfigureAwait(true);

            cancelled.Should().BeTrue();

            buildTcs.SetCanceled();
            await Task.Delay(100).ConfigureAwait(true);

            var entry = sut.GetBuild(buildId);
            entry!.Status.Should().BeOneOf(BuildQueueEntryStatus.Cancelled, BuildQueueEntryStatus.Cancelling);
        }
        finally
        {
            buildTcs.TrySetCanceled();
        }
    }

    [Fact]
    public async Task CancelAsync_NonExistentBuild_ReturnsFalse() {
        await using var sut = CreateSut();

        var cancelled = await sut.CancelAsync("b-9999", CancellationToken.None).ConfigureAwait(true);

        cancelled.Should().BeFalse();
    }

    [Fact]
    public async Task GetStatus_ReflectsCompletedBuilds() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("ok", ""));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        var status = sut.GetStatus();
        status.RecentBuilds.Should().ContainSingle(e => e.BuildId == buildId);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task SubmitAsync_BufferHit_ReturnsCompletedResult() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("Build OK", ""));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var id1 = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(id1, CancellationToken.None).ConfigureAwait(true);

        var id2 = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        var entry = sut.GetBuild(id2);
        entry!.Status.Should().Be(BuildQueueEntryStatus.Completed);
        entry.Result!.Output.Should().Be("Build OK");
    }

    [Fact]
    public async Task BuildsAreSerialized_OneAtATime() {
        var buildOrder = new List<string>();
        var tcs1 = new TaskCompletionSource<SystemActuatorExecutionResult>();
        var tcs2 = new TaskCompletionSource<SystemActuatorExecutionResult>();

        var callCount = 0;
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async () => {
                callCount++;
                if (callCount == 1) {
                    buildOrder.Add("start1");
                    var result = await tcs1.Task.ConfigureAwait(true);
                    buildOrder.Add("end1");
                    return result;
                } else {
                    buildOrder.Add("start2");
                    var result = await tcs2.Task.ConfigureAwait(true);
                    buildOrder.Add("end2");
                    return result;
                }
            });

        await using var sut = CreateSut(actuator: shellMock.Object);

        try
        {
            var id1 = await sut.SubmitAsync(CreateRequest(command: "dotnet build ProjA.slnx"), CancellationToken.None).ConfigureAwait(true);
            var id2 = await sut.SubmitAsync(CreateRequest(command: "dotnet build ProjB.slnx"), CancellationToken.None).ConfigureAwait(true);

            await Task.Delay(200).ConfigureAwait(true);

            tcs1.SetResult(SystemActuatorExecutionResult.SuccessResult("ok1", ""));
            tcs2.SetResult(SystemActuatorExecutionResult.SuccessResult("ok2", ""));

            await sut.WaitAsync(id1, CancellationToken.None).ConfigureAwait(true);
            await sut.WaitAsync(id2, CancellationToken.None).ConfigureAwait(true);

            buildOrder.Should().ContainInOrder("start1", "end1", "start2", "end2");
        }
        finally
        {
            tcs1.TrySetCanceled();
            tcs2.TrySetCanceled();
        }
    }

    /// <summary>
    /// 验证队列 checkpoint 推进 — 多个 build 全部完成后，队列应无 pending 项
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Checkpoint_AllBuildsComplete_QueueShouldBeEmpty() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("ok", ""));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var id1 = await sut.SubmitAsync(CreateRequest(command: "cmd-a"), CancellationToken.None).ConfigureAwait(true);
        var id2 = await sut.SubmitAsync(CreateRequest(command: "cmd-b"), CancellationToken.None).ConfigureAwait(true);

        await sut.WaitAsync(id1, CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(id2, CancellationToken.None).ConfigureAwait(true);

        var status = sut.GetStatus();
        status.PendingCount.Should().Be(0, "所有 build 完成后队列应无 pending");
        status.IsBuilding.Should().BeFalse();
        sut.GetBuild(id1)!.Status.Should().Be(BuildQueueEntryStatus.Completed);
        sut.GetBuild(id2)!.Status.Should().Be(BuildQueueEntryStatus.Completed);
    }

    /// <summary>
    /// 跨进程构建锁集成测试 — 验证当锁文件被其他进程持有时，构建会等待锁释放后才执行
    /// 使用 PhysicalFileSystem + 真实文件 I/O 验证 FileShare.None 跨进程互斥语义
    /// </summary>
    [Fact]
    [Trait("Category", "Integration")]
    public async Task CrossProcessLock_BuildWaits_WhenLockHeldByOtherProcess() {
        // 使用唯一的锁文件路径，避免与其他测试冲突
        var lockPath = Path.Combine(Path.GetTempPath(), $"JoinCode.Build.CrossProc.{Guid.NewGuid():N}.lock");
        await using var fs = new PhysicalFileSystem();

        // 模拟另一个进程持有锁文件 — 通过 IFileSystem 以独占方式打开
        var holdingStream = fs.CreateStream(
            lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        try {
            var shellMock = new Mock<ISystemActuator>();
            var buildStarted = new TaskCompletionSource<bool>();
            shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                    It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(async () => {
                    buildStarted.TrySetResult(true);
                    return SystemActuatorExecutionResult.SuccessResult("Build ok", "");
                });

            var registryMock = new Mock<ISystemActuatorRegistry>();
            registryMock.Setup(r => r.Get(It.IsAny<SystemActuatorKind>())).Returns(shellMock.Object);

            await using var sut = new BuildQueueService(
                actuatorRegistry: registryMock.Object,
                fs: fs,
                crossProcessLockPath: lockPath);

            var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);

            // 等待 500ms — 构建应该因为锁被持有而无法启动
            await Task.Delay(500).ConfigureAwait(true);
            buildStarted.Task.IsCompleted.Should().BeFalse("build should be blocked waiting for cross-process lock");

            // 释放锁文件 — 模拟其他进程完成构建
            await holdingStream.DisposeAsync().ConfigureAwait(true);

            // 等待构建完成 — 锁释放后构建应立即启动并完成
            var result = await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);
            result.ExitCode.Should().Be(0);
            result.Output.Should().Be("Build ok");
        } finally {
            // 清理锁文件（如果还存在）
            try {
                if (fs.FileExists(lockPath)) fs.DeleteFile(lockPath);
            } catch (IOException ex) {
                // 清理失败不影响测试结果
                System.Diagnostics.Debug.WriteLine($"Failed to clean up lock file {lockPath}: {ex.Message}");
            }
        }
    }

    [Fact]
    public void BuildBufferKey_IncludesWorkingDirectory() {
        var key1 = BuildResultBuffer.BuildBufferKey("dotnet build", Path.GetTempPath());
        var key2 = BuildResultBuffer.BuildBufferKey("dotnet build", Path.GetFullPath(Path.Combine(Path.GetTempPath(), "..")));
        key1.Should().NotBe(key2);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task ClearCacheAsync_ClearsResultBuffer() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("ok", ""));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var id1 = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(id1, CancellationToken.None).ConfigureAwait(true);

        await sut.ClearCacheAsync(CancellationToken.None).ConfigureAwait(true);

        var id2 = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        var entry = sut.GetBuild(id2);
        entry!.Status.Should().BeOneOf(BuildQueueEntryStatus.Queued, BuildQueueEntryStatus.Building, BuildQueueEntryStatus.Completed);
    }

    [Fact]
    public async Task GetOutputRange_ReturnsSpecifiedLines() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("line1\nline2\nline3\nline4\nline5", ""));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        var range = sut.GetOutputRange(buildId, 2, 4);
        range.Should().Be("line2\nline3\nline4");
    }

    [Fact]
    public async Task GetOutputRange_EndLineZero_ReturnsToEnd() {
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SystemActuatorExecutionResult.SuccessResult("line1\nline2\nline3", ""));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var buildId = await sut.SubmitAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(true);
        await sut.WaitAsync(buildId, CancellationToken.None).ConfigureAwait(true);

        var range = sut.GetOutputRange(buildId, 2, 0);
        range.Should().Be("line2\nline3");
    }

    [Fact]
    public void TruncateOutput_Under15Lines_ReturnsFullOutput() {
        var output = string.Join("\n", Enumerable.Range(1, 10).Select(i => $"line{i}"));
        var result = ShellBuildInterceptMiddleware.TruncateOutput(output, "b-0001");
        result.Should().Be(output);
    }

    [Fact]
    public void TruncateOutput_Over15Lines_ReturnsTailWithHint() {
        var output = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"line{i}"));
        var result = ShellBuildInterceptMiddleware.TruncateOutput(output, "b-0001");
        result.Should().Contain("truncated");
        result.Should().Contain("build_output");
        result.Should().Contain("line30");
        result.Should().NotContain("\nline1\n");
    }

    [Fact]
    public async Task SubmitAsync_SameCommandWhileRunning_ReusesSameBuildId() {
        var gate = new TaskCompletionSource<SystemActuatorExecutionResult>();
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async () => await gate.Task.ConfigureAwait(true));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var id1 = await sut.SubmitAsync(
            CreateRequest(command: "dotnet build Same.csproj"), CancellationToken.None).ConfigureAwait(true);
        var id2 = await sut.SubmitAsync(
            CreateRequest(command: "dotnet build Same.csproj"), CancellationToken.None).ConfigureAwait(true);

        id2.Should().Be(id1,
            "同一目标在跑/在排队时重复提交必须复用同一 buildId —— 真机上它会在前一个完成后把同一项目再全量编一遍");

        gate.SetResult(SystemActuatorExecutionResult.SuccessResult("ok", ""));
        (await sut.WaitAsync(id1, CancellationToken.None).ConfigureAwait(true)).ExitCode.Should().Be(0);
    }

    [Fact]
    public async Task SubmitAsync_DifferentCommands_KeepSeparateBuildIds() {
        var gate = new TaskCompletionSource<SystemActuatorExecutionResult>();
        var shellMock = new Mock<ISystemActuator>();
        shellMock.Setup(x => x.ExecuteAsync(It.IsAny<string>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async () => await gate.Task.ConfigureAwait(true));

        await using var sut = CreateSut(actuator: shellMock.Object);

        var id1 = await sut.SubmitAsync(
            CreateRequest(command: "dotnet build modules/mcp/mcp/mcp.csproj"), CancellationToken.None).ConfigureAwait(true);
        var id2 = await sut.SubmitAsync(
            CreateRequest(command: "dotnet build modules/composition/composition/composition.csproj"), CancellationToken.None).ConfigureAwait(true);

        id2.Should().NotBe(id1, "目标不同就是两个编译请求，合并会把其中一个项目的结果悄悄换成另一个的");

        gate.SetResult(SystemActuatorExecutionResult.SuccessResult("ok", ""));
    }

    private static BuildQueueService CreateSut(
        ISystemActuator? actuator = null,
        IPreventSleepService? preventSleepService = null,
        ILogger<BuildQueueService>? logger = null) {
        // 每个测试实例使用唯一的锁文件路径，避免并行测试互相阻塞
        var uniqueLockPath = Path.Combine(Path.GetTempPath(), $"JoinCode.Build.{Guid.NewGuid():N}.lock");
        var actuatorMock = actuator ?? Mock.Of<ISystemActuator>();
        var registryMock = new Mock<ISystemActuatorRegistry>();
        registryMock.Setup(r => r.Get(It.IsAny<SystemActuatorKind>())).Returns(actuatorMock);
        return new BuildQueueService(
            actuatorRegistry: registryMock.Object,
            fs: new Testing.Common.Services.InMemoryFileSystem(),
            preventSleepService: preventSleepService ?? Mock.Of<IPreventSleepService>(),
            logger: logger,
            crossProcessLockPath: uniqueLockPath);
    }

    private static BuildRequest CreateRequest(string? command = null, string? agentId = null) {
        return new BuildRequest {
            Command = command ?? "dotnet build JoinCode.slnx -c Release",
            AgentId = agentId ?? "test-agent",
        };
    }
}