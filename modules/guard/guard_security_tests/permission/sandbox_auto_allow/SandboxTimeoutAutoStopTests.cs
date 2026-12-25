namespace Guard.Tests.Security.Sandbox;

/// <summary>
/// TASK366：沙箱超时兜底 — 超时后宽限期到期无人决策自动终止；AI 决策（wait/stop）令定时器作废；总开关关闭回退旧语义。
/// </summary>
[Collection("sandbox-timeout-guard")]
public sealed class SandboxTimeoutAutoStopTests : IDisposable {
    private const string GraceEnv = "JCC_PARAM_SANDBOX_TIMEOUT_GUARD_AUTO_STOP_GRACE_MS";
    private const string MasterEnv = "JCC_SANDBOX_TIMEOUT_GUARD";
    private const string AutoStopEnv = "JCC_SANDBOX_TIMEOUT_AUTO_STOP";

    private readonly string? _oldGrace = Environment.GetEnvironmentVariable(GraceEnv);
    private readonly string? _oldMaster = Environment.GetEnvironmentVariable(MasterEnv);
    private readonly string? _oldAutoStop = Environment.GetEnvironmentVariable(AutoStopEnv);
    private int _disposed;

    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        Restore(GraceEnv, _oldGrace);
        Restore(MasterEnv, _oldMaster);
        Restore(AutoStopEnv, _oldAutoStop);
    }

    private static void Restore(string name, string? value) =>
        Environment.SetEnvironmentVariable(name, value);

    private static SandboxManager CreateManager() {
        var fs = new Mock<IFileSystem>();
        fs.Setup(f => f.GetCurrentDirectory()).Returns(Path.GetTempPath());
        return new SandboxManager([], fs.Object);
    }

    private static SandboxExecutionOptions Options(int timeoutSeconds) => new() {
        TimeoutPreset = SandboxExecutionTimeout.Custom,
        CustomTimeoutSeconds = timeoutSeconds,
    };

    private static string SleepCommand(int seconds) => OperatingSystem.IsWindows()
        ? $"ping -n {seconds + 1} 127.0.0.1 > nul"
        : $"sleep {seconds}";

    [Fact]
    public async Task TimedOut_NoDecisionWithinGrace_AutoStopsExecution() {
        Environment.SetEnvironmentVariable(GraceEnv, "300");
        Environment.SetEnvironmentVariable(MasterEnv, "1");
        Environment.SetEnvironmentVariable(AutoStopEnv, "1");
        await using var manager = CreateManager();

        var result = await manager.ExecuteInSandboxAsync(SleepCommand(30), Options(1));

        result.State.Should().Be(SandboxExecutionState.TimedOut);
        result.NeedsLlmDecision.Should().BeTrue();

        await Task.Delay(1200);

        var after = await manager.ContinueExecutionAsync(result.ExecutionId, "stop");
        after.State.Should().Be(SandboxExecutionState.Failed, "宽限期到期后执行已被兜底强停，不再可继续操作");
        after.ErrorMessage.Should().Contain("不存在或已完成");
    }

    [Fact]
    public async Task TimedOut_GraceParamChangedAfterTypeInit_TakesEffectOnNextArm() {
        Environment.SetEnvironmentVariable(GraceEnv, "60000");
        Environment.SetEnvironmentVariable(MasterEnv, "1");
        Environment.SetEnvironmentVariable(AutoStopEnv, "1");
        await using (var warmup = CreateManager()) { }

        Environment.SetEnvironmentVariable(GraceEnv, "300");
        await using var manager = CreateManager();

        var result = await manager.ExecuteInSandboxAsync(SleepCommand(30), Options(1));

        result.State.Should().Be(SandboxExecutionState.TimedOut);
        await Task.Delay(1200);

        var after = await manager.ContinueExecutionAsync(result.ExecutionId, "stop");
        after.State.Should().Be(SandboxExecutionState.Failed, "宽限期参数须在每次起算时读取，不得被类型初始化时的旧值冻结");
        after.ErrorMessage.Should().Contain("不存在或已完成");
    }

    [Fact]
    public async Task TimedOut_DecisionMadeInGrace_SurvivesAndCompletes() {
        Environment.SetEnvironmentVariable(GraceEnv, "500");
        Environment.SetEnvironmentVariable(MasterEnv, "1");
        Environment.SetEnvironmentVariable(AutoStopEnv, "1");
        await using var manager = CreateManager();

        var result = await manager.ExecuteInSandboxAsync(SleepCommand(3), Options(2));

        result.State.Should().Be(SandboxExecutionState.TimedOut);

        // AI 在宽限期内选 wait：旧兜底定时器必须按决策代次作废，命令应在第二个窗口内正常完成
        var waitResult = await manager.ContinueExecutionAsync(result.ExecutionId, "wait");

        waitResult.State.Should().Be(SandboxExecutionState.Completed, "AI 已决策等待，超时兜底不得误杀仍在正常结束的命令");
    }

    [Fact]
    public async Task TimedOut_GuardOff_KeepsOldBehaviorWithoutAutoStop() {
        Environment.SetEnvironmentVariable(GraceEnv, "200");
        Environment.SetEnvironmentVariable(MasterEnv, "0");
        Environment.SetEnvironmentVariable(AutoStopEnv, "1");
        await using var manager = CreateManager();

        var timedOut = await manager.ExecuteInSandboxAsync(SleepCommand(30), Options(1));

        timedOut.State.Should().Be(SandboxExecutionState.TimedOut);
        await Task.Delay(800);

        var stop = await manager.ContinueExecutionAsync(timedOut.ExecutionId, "stop");
        stop.State.Should().Be(SandboxExecutionState.ForceStopped, "总开关关闭时回退旧语义：执行仍可被 AI stop");
    }
}