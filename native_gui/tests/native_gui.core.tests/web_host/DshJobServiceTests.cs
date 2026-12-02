namespace JoinCode.Gui.Tests.WebHost;

/// <summary>
/// 后台任务投影（TASK066 C2）：DSH JobView 映射、输出字节游标与 kill 受理语义。
/// </summary>
public sealed class DshJobServiceTests {
    /// <summary>运行中/完成/失败/停止 → DSH 状态词表与合成输出</summary>
    [Fact]
    public async Task ListAsync_MapsStatusesAndComposesOutput() {
        var agents = new[] {
            Agent("subagent-1", AgentStatus.Running, activities: ["读取文件", "运行测试"]),
            Agent("subagent-2", AgentStatus.Completed, success: true, final: "done"),
            Agent("subagent-3", AgentStatus.Completed, success: false),
            Agent("subagent-4", AgentStatus.Stopped),
        };
        var service = Fake(agents);

        var jobs = await service.ListAsync("session-1", CancellationToken.None);

        jobs.Select(job => job.Status).Should().Equal("running", "completed", "failed", "killed");
        jobs.Should().OnlyContain(job => job.Owner == "session-1");
        jobs.Should().OnlyContain(job => job.Kind == "subagent");
        var runningTotal = Encoding.UTF8.GetByteCount("· 读取文件\n· 运行测试\n");
        jobs[0].Output.Total.Should().Be(runningTotal);
        jobs[0].FinishedAt.Should().BeNull();
        jobs[1].FinishedAt.Should().NotBeNull();
    }

    /// <summary>输出总字节数与 UTF-8 编码一致（含中文，游标按字节不按字符）</summary>
    [Fact]
    public async Task SnapshotAsync_TotalMatchesUtf8Bytes() {
        var service = Fake([Agent("subagent-1", AgentStatus.Running, activities: ["中文活动"])]);

        var snapshot = (await service.SnapshotAsync("session-1", "subagent-1", CancellationToken.None))
            .Should().BeOfType<DshJobSnapshot>().Subject;

        snapshot.OutputText.Should().Be("· 中文活动\n");
        snapshot.View.Output.Total.Should().Be(Encoding.UTF8.GetByteCount(snapshot.OutputText));
        snapshot.Terminal.Should().BeFalse();
    }

    /// <summary>已结束任务再 kill：返回 already-finished 且不调用引擎停止</summary>
    [Fact]
    public async Task KillAsync_TerminalJob_DoesNotCallEngine() {
        var stopped = 0;
        var service = Fake([Agent("subagent-1", AgentStatus.Completed, success: true)], _ => {
            stopped++;
            return Task.FromResult(true);
        });

        var (outcome, error) = await service.KillAsync("session-1", "subagent-1", CancellationToken.None);

        outcome.Should().Be("already-finished");
        error.Should().BeNull();
        stopped.Should().Be(0);
    }

    /// <summary>运行中任务 kill：受理、委托引擎停止，并回灌主代理"用户已关闭"（ADR 0172 §2）</summary>
    [Fact]
    public async Task KillAsync_RunningJob_RequestsStop() {
        string? stoppedId = null;
        string? notifiedTask = null;
        var service = Fake([Agent("subagent-1", AgentStatus.Running)], id => {
            stoppedId = id;
            return Task.FromResult(true);
        }, notifyCancelled: (sessionId, taskId, _) => {
            sessionId.Should().Be("session-1");
            notifiedTask = taskId;
            return Task.CompletedTask;
        });

        var (outcome, error) = await service.KillAsync("session-1", "subagent-1", CancellationToken.None);

        outcome.Should().Be("requested");
        error.Should().BeNull();
        stoppedId.Should().Be("subagent-1");
        notifiedTask.Should().Be("subagent-1", "用户关掉任务后主代理必须收到取消事件，否则会继续等一个不存在的任务");
    }

    /// <summary>引擎拒绝停止 → 不发取消事件（任务仍在跑，说"已关闭"就是骗主代理）</summary>
    [Fact]
    public async Task KillAsync_RejectedStop_DoesNotNotify() {
        var notified = 0;
        var service = Fake([Agent("subagent-1", AgentStatus.Running)], _ => Task.FromResult(false),
            notifyCancelled: (_, _, _) => { notified++; return Task.CompletedTask; });

        var (outcome, error) = await service.KillAsync("session-1", "subagent-1", CancellationToken.None);

        outcome.Should().BeNull();
        error.Should().NotBeNull();
        notified.Should().Be(0);
    }

    /// <summary>不存在的任务：返回 job/not-found 引导</summary>
    [Fact]
    public async Task KillAsync_UnknownJob_ReturnsNotFound() {
        var service = Fake([Agent("subagent-1", AgentStatus.Running)]);

        var (outcome, error) = await service.KillAsync("session-1", "missing", CancellationToken.None);

        outcome.Should().BeNull();
        var failure = error.Should().BeOfType<DshRpcError>().Subject;
        failure.Code.Should().Be("job/not-found");
        failure.Message.Should().Contain("missing");
    }

    /// <summary>后台工具任务与子代理同列：Kind=tool、运行中状态映射、无输出流</summary>
    [Fact]
    public async Task ListAsync_IncludesRunningToolTask() {
        var service = Fake([], toolTasks: [ToolTask("tooltask-abc", ToolTaskStatus.Running)]);

        var jobs = await service.ListAsync("session-1", CancellationToken.None);

        var job = jobs.Should().ContainSingle().Subject;
        job.Id.Should().Be("tooltask-abc");
        job.Kind.Should().Be("tool");
        job.Status.Should().Be("running");
        job.Label.Should().Contain("code_build");
        job.FinishedAt.Should().BeNull();
    }

    /// <summary>面板停止后台工具任务：受理并委托宿主取消，不发子代理式回灌（工具回灌由引擎完成）</summary>
    [Fact]
    public async Task KillAsync_RunningToolTask_RequestsStop() {
        string? stoppedId = null;
        var service = Fake([], toolTasks: [ToolTask("tooltask-abc", ToolTaskStatus.Running)],
            stopToolTask: id => {
                stoppedId = id;
                return Task.FromResult(true);
            });

        var (outcome, error) = await service.KillAsync("session-1", "tooltask-abc", CancellationToken.None);

        outcome.Should().Be("requested");
        error.Should().BeNull();
        stoppedId.Should().Be("tooltask-abc");
    }

    /// <summary>已结束的工具任务再 kill：already-finished，不再调宿主</summary>
    [Fact]
    public async Task KillAsync_CompletedToolTask_DoesNotCallHost() {
        var stopped = 0;
        var service = Fake([], toolTasks: [ToolTask("tooltask-abc", ToolTaskStatus.Completed)],
            stopToolTask: _ => {
                stopped++;
                return Task.FromResult(true);
            });

        var (outcome, _) = await service.KillAsync("session-1", "tooltask-abc", CancellationToken.None);

        outcome.Should().Be("already-finished");
        stopped.Should().Be(0);
    }

    /// <summary>构造只读假数据源（停止委托可缺省）</summary>
    /// <summary>
    /// shell 后台进程要出现在同一张任务表里（ADR 0177 需求⑥）—— 面板原先只看得到代理与托管任务，
    /// "模型跑出去的命令还在机器上"这一类恰恰最占资源，却看不见也停不了。
    /// </summary>
    [Fact]
    public async Task ListAsync_IncludesShellProcessesWithSleepBreakdown() {
        var service = Fake([], shellTasks: [
            Shell("bash:dotnet run", active: TimeSpan.FromMinutes(10), suspended: TimeSpan.FromHours(3)),
        ]);

        var jobs = await service.ListAsync("session-1", CancellationToken.None);

        var job = jobs.Should().ContainSingle().Subject;
        job.Kind.Should().Be("bash", "前端已知取值；自造 kind 会被前端过滤，等于面板又看不见了");
        job.Status.Should().Be("running");
        job.Detail.Should().Contain("已运行 10m0s").And.Contain("睡眠/挂起 3h0m 未计入",
            "用户看到\"跑了 3 小时\"会以为要超时，必须说清哪段时间没算进预算");
        job.FinishedAt.Should().BeNull();
    }

    /// <summary>停止 shell 任务：受理、掐死进程、并回灌主代理"用户已关闭"（kind=shell）</summary>
    [Fact]
    public async Task KillAsync_ShellTask_StopsAndNotifiesMainAgent() {
        var stopped = new List<string>();
        var notified = new List<(string Session, string Kind, string Id)>();
        var service = Fake([], notifyCancelled: (session, id, _) => {
            notified.Add((session, "shell", id));
            return Task.CompletedTask;
        }, shellTasks: [Shell("bash:dotnet run")], stopShellTask: id => {
            stopped.Add(id);
            return Task.FromResult(true);
        });

        var (outcome, error) = await service.KillAsync("session-1", "bash:dotnet run", CancellationToken.None);

        outcome.Should().Be("requested");
        error.Should().BeNull();
        stopped.Should().ContainSingle().Which.Should().Be("bash:dotnet run");
        notified.Should().ContainSingle("主代理必须知道这个任务不会再出结果");
    }

    /// <summary>进程刚自行退出时停止失败：不能谎报 requested，要让用户刷新后看到真相</summary>
    [Fact]
    public async Task KillAsync_ShellTask_StopFails_ReturnsRejected() {
        var service = Fake([], shellTasks: [Shell("bash:dotnet run")], stopShellTask: _ => Task.FromResult(false));

        var (outcome, error) = await service.KillAsync("session-1", "bash:dotnet run", CancellationToken.None);

        outcome.Should().BeNull();
        error.Should().BeOfType<DshRpcError>().Which.Code.Should().Be("job/rejected");
    }

    /// <summary>构造 shell 后台进程快照</summary>
    private static BackgroundShellTaskInfo Shell(
        string id, TimeSpan? active = null, TimeSpan? suspended = null) =>
        new(id, id, ProcessId: 4321, State: "running", DateTime.UtcNow.AddMinutes(-10),
            active ?? TimeSpan.FromMinutes(10), suspended ?? TimeSpan.Zero);

    private static DshJobService Fake(
        IReadOnlyList<BackgroundAgentInfo> agents,
        Func<string, Task<bool>>? stop = null,
        Func<string, string, CancellationToken, Task>? notifyCancelled = null,
        IReadOnlyList<BackgroundToolTaskInfo>? toolTasks = null,
        Func<string, Task<bool>>? stopToolTask = null,
        IReadOnlyList<BackgroundShellTaskInfo>? shellTasks = null,
        Func<string, Task<bool>>? stopShellTask = null) =>
        new(_ => Task.FromResult(agents), (id, _) => stop?.Invoke(id) ?? Task.FromResult(false), notifyCancelled,
            _ => Task.FromResult<IReadOnlyList<BackgroundToolTaskInfo>>(toolTasks ?? []),
            async (id, _) => stopToolTask is { } stopTask && await stopTask(id),
            _ => Task.FromResult<IReadOnlyList<BackgroundShellTaskInfo>>(shellTasks ?? []),
            async (id, _) => stopShellTask is { } stopTask && await stopTask(id));

    /// <summary>构造后台工具任务快照</summary>
    private static BackgroundToolTaskInfo ToolTask(string id, ToolTaskStatus state) =>
        new(id, "code_build", "code", state, DateTime.UtcNow.AddMinutes(-2), TimeSpan.FromSeconds(30), null);

    /// <summary>构造后台代理快照</summary>
    private static BackgroundAgentInfo Agent(
        string id,
        AgentStatus state,
        bool? success = null,
        string? final = null,
        params string[] activities) =>
        new(id, id, $"任务 {id}", state, DateTime.UtcNow.AddMinutes(-1), 2, 128,
            activities.Select((text, index) => new AgentActivityEntry {
                Timestamp = DateTime.UtcNow.AddSeconds(index),
                Type = AgentActivityType.Content,
                Text = text,
            }).ToArray(),
            activities.LastOrDefault(), final, success, 1_500, "worker");
}
