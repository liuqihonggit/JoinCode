namespace Hands.ToolHandlers.Tests;

// JCC11003 豁免: 测试代码中 null-forgiving 运算符常见（Should().NotBeNull() 后访问）
#pragma warning disable JCC11003

/// <summary>
/// SessionToolMap 单元测试 — 验证 session 级别工具生命周期管理（ADR 0152）
/// </summary>
public sealed class SessionToolMapTests {
    private static ToolLifecycleInfo CreateInfo(string name, int pid, TimeSpan? warning = null, TimeSpan? kill = null, string? agentId = null) =>
        new(name, ProcessId: pid, StartTime: DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: warning ?? TimeSpan.FromSeconds(30),
            KillThreshold: kill ?? TimeSpan.FromMinutes(5),
            AgentId: agentId);

    [Fact]
    public void Register_And_Get_Should_Work() {
        var map = new SessionToolMap();
        var info = CreateInfo("bash:ls", 12345, agentId: "agent-1");

        map.Register(info);

        var retrieved = map.Get("bash:ls");
        retrieved.Should().NotBeNull();
        retrieved!.ToolName.Should().Be("bash:ls");
        retrieved.ProcessId.Should().Be(12345);
        retrieved.AgentId.Should().Be("agent-1");
    }

    [Fact]
    public void Unregister_Should_Remove_Tool() {
        var map = new SessionToolMap();
        map.Register(CreateInfo("bash:ls", 12345));

        map.Unregister("bash:ls").Should().BeTrue();
        map.Get("bash:ls").Should().BeNull();
    }

    [Fact]
    public void GetByAgent_Should_Return_Only_Agent_Tools() {
        var map = new SessionToolMap();
        map.Register(CreateInfo("bash:ls", 1, agentId: "agent-1"));
        map.Register(CreateInfo("bash:pwd", 2, agentId: "agent-1"));
        map.Register(CreateInfo("bash:cat", 3, agentId: "agent-2"));

        var agent1Tools = map.GetByAgent("agent-1");
        agent1Tools.Should().HaveCount(2);
        agent1Tools.Select(t => t.ToolName).Should().Contain(["bash:ls", "bash:pwd"]);
    }

    [Fact]
    public void GetAll_Should_Return_All_Tools() {
        var map = new SessionToolMap();
        map.Register(CreateInfo("bash:ls", 1));
        map.Register(CreateInfo("bash:pwd", 2));

        map.GetAll().Should().HaveCount(2);
    }

    [Fact]
    public void CheckTimeouts_Should_Return_Empty_When_No_Timeout() {
        var map = new SessionToolMap();
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));
        map.Register(info);

        var (toWarn, toKill) = map.CheckTimeouts(startTime.AddSeconds(5));

        toWarn.Should().BeEmpty();
        toKill.Should().BeEmpty();
    }

    [Fact]
    public void CheckTimeouts_Should_Return_Warn_When_Past_WarningThreshold() {
        var map = new SessionToolMap();
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));
        map.Register(info);

        var (toWarn, toKill) = map.CheckTimeouts(startTime.AddSeconds(40));

        toWarn.Should().ContainSingle();
        toKill.Should().BeEmpty();
    }

    [Fact]
    public void CheckTimeouts_Should_Return_Kill_When_Past_KillThreshold() {
        var map = new SessionToolMap();
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));
        map.Register(info);

        var (toWarn, toKill) = map.CheckTimeouts(startTime.AddMinutes(6));

        toKill.Should().ContainSingle();
        toWarn.Should().BeEmpty();
    }

    [Fact]
    public void ToolLifecycleInfo_ShouldWarn_Should_Be_True_After_WarningThreshold() {
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));

        info.ShouldWarn(startTime.AddSeconds(29)).Should().BeFalse();
        info.ShouldWarn(startTime.AddSeconds(30)).Should().BeTrue();
        info.ShouldWarn(startTime.AddSeconds(31)).Should().BeTrue();
    }

    [Fact]
    public void ToolLifecycleInfo_ShouldKill_Should_Be_True_After_KillThreshold() {
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));

        info.ShouldKill(startTime.AddMinutes(4)).Should().BeFalse();
        info.ShouldKill(startTime.AddMinutes(5)).Should().BeTrue();
    }

    [Fact]
    public void ToolLifecycleInfo_IsTimedOut_Should_Be_True_After_TimeoutDuration() {
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));

        info.IsTimedOut(startTime.AddMinutes(9)).Should().BeFalse();
        info.IsTimedOut(startTime.AddMinutes(10)).Should().BeTrue();
    }

    [Fact]
    public void KillByAgent_Should_Remove_Agent_Tools_From_Map() {
        var map = new SessionToolMap();
        map.Register(CreateInfo("bash:ls", 99999, agentId: "agent-1"));
        map.Register(CreateInfo("bash:pwd", 99998, agentId: "agent-1"));
        map.Register(CreateInfo("bash:cat", 99997, agentId: "agent-2"));

        map.KillByAgent("agent-1");

        map.GetByAgent("agent-1").Should().BeEmpty();
        map.GetByAgent("agent-2").Should().HaveCount(1);
    }

    [Fact]
    public void KillAll_Should_Clear_Map() {
        var map = new SessionToolMap();
        map.Register(CreateInfo("bash:ls", 99999));
        map.Register(CreateInfo("bash:pwd", 99998));

        map.KillAll();

        map.GetAll().Should().BeEmpty();
    }

    [Fact]
    public void BuildToolName_Should_Prefix_With_Bash_And_Truncate_To_50() {
        SessionToolMap.BuildToolName("ls").Should().Be("bash:ls");
        SessionToolMap.BuildToolName("dotnet build").Should().Be("bash:dotnet build");

        var longCmd = new string('a', 60);
        var name = SessionToolMap.BuildToolName(longCmd);
        name.Should().Be($"bash:{new string('a', 50)}");
        name.Length.Should().Be(55);
    }

    [Fact]
    public void KillByCommand_Should_Return_Zero_When_Not_Registered() {
        var map = new SessionToolMap();
        map.KillByCommand("nonexistent-command").Should().Be(0);
    }

    [Fact]
    public void KillByCommand_Should_Return_Zero_When_Process_Already_Exited() {
        var map = new SessionToolMap();
        map.Register(CreateInfo(SessionToolMap.BuildToolName("test-cmd"), 999999));

        map.KillByCommand("test-cmd").Should().Be(0);
        map.Get(SessionToolMap.BuildToolName("test-cmd")).Should().BeNull();
    }

    [Fact]
    public void ToolLifecycleInfo_Key_Should_Prefer_InstanceId() {
        var withoutInstance = CreateInfo("bash:ls", 1);
        var withInstance = CreateInfo("bash:ls", 1) with { InstanceId = "bash:ls#1" };

        withoutInstance.Key.Should().Be("bash:ls");
        withInstance.Key.Should().Be("bash:ls#1");
    }

    [Fact]
    public void Register_Same_Command_Two_Instances_Should_Coexist() {
        var map = new SessionToolMap();
        var first = CreateInfo("bash:npm test", 1001) with { InstanceId = "bash:npm test#1001", SessionId = "s-1" };
        var second = CreateInfo("bash:npm test", 1002) with { InstanceId = "bash:npm test#1002", SessionId = "s-1" };

        map.Register(first);
        map.Register(second);

        map.GetAll().Should().HaveCount(2, "同一命令的并发实例必须共存");
        map.Get("bash:npm test#1001").Should().NotBeNull();
        map.Get("bash:npm test#1002").Should().NotBeNull();
        map.Get("bash:npm test")!.ProcessId.Should().Be(1001, "按名称查找退化到最早启动的实例");
        map.GetAll().Select(t => t.Value.SessionId).Should().OnlyContain(s => s == "s-1");
    }

    [Fact]
    public void Unregister_By_InstanceId_Should_Keep_Sibling_Instance() {
        var map = new SessionToolMap();
        var first = CreateInfo("bash:npm test", 2001) with { InstanceId = "bash:npm test#2001" };
        var second = CreateInfo("bash:npm test", 2002) with { InstanceId = "bash:npm test#2002" };
        map.Register(first);
        map.Register(second);

        map.Unregister("bash:npm test#2001").Should().BeTrue();

        map.Get("bash:npm test#2001").Should().BeNull();
        map.Get("bash:npm test#2002").Should().NotBeNull("注销实例键不得误删同命令的另一个实例");
        map.GetAll().Should().ContainSingle();
    }

    [Fact]
    public void CheckTimeouts_Should_Warn_Only_Once_After_WarningThreshold() {
        var map = new SessionToolMap();
        var startTime = DateTime.UtcNow;
        map.Register(new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            InstanceId = "bash:ls#0",
        });

        var (firstWarn, _) = map.CheckTimeouts(startTime.AddSeconds(40));
        firstWarn.Should().ContainSingle();

        var (secondWarn, _) = map.CheckTimeouts(startTime.AddSeconds(45));
        secondWarn.Should().BeEmpty("同一实例在越过阈值后只允许投递一次告警");

        map.Get("bash:ls#0")!.WarnedAt.Should().NotBeNull();
    }

    [Fact]
    public void KillByCommand_Should_Only_Kill_Entries_In_Requested_Session() {
        var map = new SessionToolMap();
        var mine = CreateInfo("bash:npm test", 999997) with { InstanceId = "k-mine", SessionId = "s-1" };
        var other = CreateInfo("bash:npm test", 999996) with { InstanceId = "k-other", SessionId = "s-2" };
        map.Register(mine);
        map.Register(other);

        map.KillByCommand("npm test", sessionId: "s-1");

        map.Get("k-mine").Should().BeNull("本次超时的那个实例必须被摘掉");
        map.Get("k-other").Should().NotBeNull("另一会话的同名命令不得被误杀");
    }

    [Fact]
    public void CheckTimeouts_Should_Still_Report_Kill_After_Warned() {
        var map = new SessionToolMap();
        var startTime = DateTime.UtcNow;
        map.Register(new ToolLifecycleInfo("bash:ls", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            InstanceId = "bash:ls#kill",
        });

        map.CheckTimeouts(startTime.AddSeconds(40)).ToWarn.Should().ContainSingle();
        var (warn, kill) = map.CheckTimeouts(startTime.AddMinutes(6));

        warn.Should().BeEmpty();
        kill.Should().ContainSingle("告警去重不得影响 KillThreshold 兜底");
    }

    [Fact]
    public void CheckTimeouts_Should_Report_Expiry_Only_Once() {
        var map = new SessionToolMap();
        var startTime = DateTime.UtcNow;
        map.Register(new ToolLifecycleInfo("bash:dotnet", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(3)) {
            InstanceId = "bash:dotnet#expiry",
        });

        map.CheckTimeouts(startTime.AddMinutes(4)).ToKill.Should().ContainSingle();

        // ADR 0172: 到期是"待决事件"而不是处决，同一个实例只提示一次，不再每 5s tick 重复推送
        var (_, again) = map.CheckTimeouts(startTime.AddMinutes(4.1));
        again.Should().BeEmpty("到期事件只投递一次");

        // 进程仍在 map 里（没被杀），主代理仍可凭 instance 键终止
        map.Get("bash:dotnet#expiry").Should().NotBeNull();
    }

    [Fact]
    public void TrySetBackgroundTaskId_Should_Travel_With_Expiry_Info() {
        var map = new SessionToolMap();
        var startTime = DateTime.UtcNow;
        map.Register(new ToolLifecycleInfo("bash:dotnet", 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(3)) {
            InstanceId = "bash:dotnet#handle",
        });

        map.TrySetBackgroundTaskId("bash:dotnet#handle", "local_bash_abc").Should().BeTrue();

        var info = map.CheckTimeouts(startTime.AddMinutes(4)).ToKill.Should().ContainSingle().Subject;
        info.BackgroundTaskId.Should().Be("local_bash_abc", "到期事件必须带上可直接兑换的终止句柄（ADR 0172）");
    }
}
