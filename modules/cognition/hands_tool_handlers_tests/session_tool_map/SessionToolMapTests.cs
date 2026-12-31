namespace Hands.ToolHandlers.Tests;


/// <summary>
/// SessionToolMap 单元测试 — 验证 session 级别工具生命周期管理（ADR 0152）
/// </summary>
public sealed class SessionToolMapTests {
    private static ToolLifecycleInfo CreateInfo(string name, int pid, TimeSpan? warning = null, TimeSpan? kill = null, AgentId? agentId = null) =>
        new(ToolName.Parse(name), ProcessId: pid, StartTime: DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: warning ?? TimeSpan.FromSeconds(30),
            KillThreshold: kill ?? TimeSpan.FromMinutes(5),
            AgentId: agentId);

    /// <summary>构造带假活跃时钟的 map — 阈值判定只看显式推进的活跃时长（ADR 0177）</summary>
    private static SessionToolMap CreateMap(out ManualActiveRuntimeClock clock) {
        clock = new ManualActiveRuntimeClock();
        return new SessionToolMap(null, clock);
    }

    [Fact]
    public void Register_And_Get_Should_Work() {
        var map = new SessionToolMap();
        var info = CreateInfo("bash:ls", 12345, agentId: AgentId.From("agent-1"));

        map.Register(info);

        var retrieved = map.Get("bash:ls");
        retrieved.Should().NotBeNull();
        retrieved!.ToolName.Value.Should().Be("bash:ls");
        retrieved.ProcessId.Should().Be(12345);
        retrieved.AgentId.Should().Be(AgentId.From("agent-1"));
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
        map.Register(CreateInfo("bash:ls", 1, agentId: AgentId.From("agent-1")));
        map.Register(CreateInfo("bash:pwd", 2, agentId: AgentId.From("agent-1")));
        map.Register(CreateInfo("bash:cat", 3, agentId: AgentId.From("agent-2")));

        var agent1Tools = map.GetByAgent(AgentId.From("agent-1"));
        agent1Tools.Should().HaveCount(2);
        agent1Tools.Select(t => t.ToolName.Value).Should().Contain(["bash:ls", "bash:pwd"]);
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
        var map = CreateMap(out var clock);
        var info = new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));
        map.Register(info);

        clock.AdvanceBy(TimeSpan.FromSeconds(5));
        var (toWarn, toKill) = map.CheckTimeouts();

        toWarn.Should().BeEmpty();
        toKill.Should().BeEmpty();
    }

    [Fact]
    public void CheckTimeouts_Should_Return_Warn_When_Past_WarningThreshold() {
        var map = CreateMap(out var clock);
        var info = new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));
        map.Register(info);

        clock.AdvanceBy(TimeSpan.FromSeconds(40));
        var (toWarn, toKill) = map.CheckTimeouts();

        toWarn.Should().ContainSingle();
        toKill.Should().BeEmpty();
    }

    [Fact]
    public void CheckTimeouts_Should_Return_Kill_When_Past_KillThreshold() {
        var map = CreateMap(out var clock);
        var info = new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));
        map.Register(info);

        clock.AdvanceBy(TimeSpan.FromMinutes(6));
        var (toWarn, toKill) = map.CheckTimeouts();

        toKill.Should().ContainSingle();
        toWarn.Should().BeEmpty();
    }

    [Fact]
    public void Wall_Clock_Jump_Of_Three_Hours_Does_Not_Produce_Expiry() {
        // 用户合盖睡 3h 后唤醒：墙钟过了 3h，但活跃时钟没有推进（ADR 0177 的核心场景）
        var map = CreateMap(out var clock);
        var info = new ToolLifecycleInfo(ToolName.Parse("bash:dotnet_build"), 0, DateTime.UtcNow.AddHours(-3),
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));
        map.Register(info);

        clock.SimulateSuspend(TimeSpan.FromHours(3));

        map.CheckTimeouts().ToKill.Should().BeEmpty("睡眠不消费运行预算");
        map.CheckHardLimits().ToKill.Should().BeEmpty();
        map.CheckHardLimits().ToWarn.Should().BeEmpty();

        // 唤醒后真正又跑了 6 分钟，才允许出现一次到期待决
        clock.AdvanceBy(TimeSpan.FromMinutes(6));
        map.CheckTimeouts().ToKill.Should().ContainSingle("活跃时长越过阈值才提示");
    }

    [Fact]
    public void ToolLifecycleInfo_ShouldWarn_Should_Be_True_After_WarningThreshold() {
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));

        info.ShouldWarn(TimeSpan.FromSeconds(29)).Should().BeFalse();
        info.ShouldWarn(TimeSpan.FromSeconds(30)).Should().BeTrue();
        info.ShouldWarn(TimeSpan.FromSeconds(31)).Should().BeTrue();
    }

    [Fact]
    public void ToolLifecycleInfo_ShouldKill_Should_Be_True_After_KillThreshold() {
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));

        info.ShouldKill(TimeSpan.FromMinutes(4)).Should().BeFalse();
        info.ShouldKill(TimeSpan.FromMinutes(5)).Should().BeTrue();
    }

    [Fact]
    public void ToolLifecycleInfo_IsTimedOut_Should_Be_True_After_TimeoutDuration() {
        var startTime = DateTime.UtcNow;
        var info = new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, startTime,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5));

        info.IsTimedOut(TimeSpan.FromMinutes(9)).Should().BeFalse();
        info.IsTimedOut(TimeSpan.FromMinutes(10)).Should().BeTrue();
    }

    [Fact]
    public void KillByAgent_Should_Remove_Agent_Tools_From_Map() {
        var map = new SessionToolMap();
        map.Register(CreateInfo("bash:ls", 99999, agentId: AgentId.From("agent-1")));
        map.Register(CreateInfo("bash:pwd", 99998, agentId: AgentId.From("agent-1")));
        map.Register(CreateInfo("bash:cat", 99997, agentId: AgentId.From("agent-2")));

        map.KillByAgent(AgentId.From("agent-1"));

        map.GetByAgent(AgentId.From("agent-1")).Should().BeEmpty();
        map.GetByAgent(AgentId.From("agent-2")).Should().HaveCount(1);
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
        SessionToolMap.BuildToolName(CommandLine.From("ls")).Value.Should().Be("bash:ls");
        SessionToolMap.BuildToolName(CommandLine.From("dotnet build")).Value.Should().Be("bash:dotnet_build");

        var longCmd = CommandLine.From(new string('a', 60));
        var name = SessionToolMap.BuildToolName(longCmd);
        name.Value.Should().Be($"bash:{new string('a', 50)}");
        name.Value.Length.Should().Be(55);
    }

    [Fact]
    public void BuildToolName_Replaces_Invalid_Chars_With_Underscore_And_Truncates_50() {
        // 空格、引号、中文、路径分隔符（/ \）都不在 ToolName 字符集内，逐字符替换为 _；合法字符原样保留
        SessionToolMap.BuildToolName(CommandLine.From("a b")).Value.Should().Be("bash:a_b");
        SessionToolMap.BuildToolName(CommandLine.From("a\"b")).Value.Should().Be("bash:a_b");
        SessionToolMap.BuildToolName(CommandLine.From("a/b")).Value.Should().Be("bash:a_b");
        SessionToolMap.BuildToolName(CommandLine.From("a\\b")).Value.Should().Be("bash:a_b");
        SessionToolMap.BuildToolName(CommandLine.From("a中b")).Value.Should().Be("bash:a_b");

        // 长命令仍按前 50 字符截断，非法字符替换后长度不随原命令增长
        var longText = string.Join(' ', Enumerable.Range(0, 20).Select(i => $"cmd{i}"));
        var longName = SessionToolMap.BuildToolName(CommandLine.From(longText));
        longName.Value.Should().HaveLength(55);
        longName.Value.Should().StartWith("bash:");
        longName.Value.Should().NotContain(" ");
        ToolName.TryParse(longName.Value, out _).Should().BeTrue();
    }

    [Fact]
    public void KillByCommand_Should_Return_Zero_When_Not_Registered() {
        var map = new SessionToolMap();
        map.KillByCommand(CommandLine.From("nonexistent-command")).Should().Be(0);
    }

    [Fact]
    public void KillByCommand_Should_Return_Zero_When_Process_Already_Exited() {
        var map = new SessionToolMap();
        map.Register(CreateInfo(SessionToolMap.BuildToolName(CommandLine.From("test-cmd")).Value, 999999));

        map.KillByCommand(CommandLine.From("test-cmd")).Should().Be(0);
        map.Get(SessionToolMap.BuildToolName(CommandLine.From("test-cmd")).Value).Should().BeNull();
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
        var first = CreateInfo("bash:npm_test", 1001) with { InstanceId = "bash:npm_test#1001", SessionId = SessionId.From("s-1") };
        var second = CreateInfo("bash:npm_test", 1002) with { InstanceId = "bash:npm_test#1002", SessionId = SessionId.From("s-1") };

        map.Register(first);
        map.Register(second);

        map.GetAll().Should().HaveCount(2, "同一命令的并发实例必须共存");
        map.Get("bash:npm_test#1001").Should().NotBeNull();
        map.Get("bash:npm_test#1002").Should().NotBeNull();
        map.Get("bash:npm_test")!.ProcessId.Should().Be(1001, "按名称查找退化到最早启动的实例");
        map.GetAll().Select(t => t.Value.SessionId).Should().OnlyContain(s => s == SessionId.From("s-1"));
    }

    [Fact]
    public void Unregister_By_InstanceId_Should_Keep_Sibling_Instance() {
        var map = new SessionToolMap();
        var first = CreateInfo("bash:npm_test", 2001) with { InstanceId = "bash:npm_test#2001" };
        var second = CreateInfo("bash:npm_test", 2002) with { InstanceId = "bash:npm_test#2002" };
        map.Register(first);
        map.Register(second);

        map.Unregister("bash:npm_test#2001").Should().BeTrue();

        map.Get("bash:npm_test#2001").Should().BeNull();
        map.Get("bash:npm_test#2002").Should().NotBeNull("注销实例键不得误删同命令的另一个实例");
        map.GetAll().Should().ContainSingle();
    }

    [Fact]
    public void CheckTimeouts_Should_Warn_Only_Once_After_WarningThreshold() {
        var map = CreateMap(out var clock);
        map.Register(new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            InstanceId = "bash:ls#0",
        });

        clock.AdvanceBy(TimeSpan.FromSeconds(40));
        var (firstWarn, _) = map.CheckTimeouts();
        firstWarn.Should().ContainSingle();

        clock.AdvanceBy(TimeSpan.FromSeconds(5));
        var (secondWarn, _) = map.CheckTimeouts();
        secondWarn.Should().BeEmpty("同一实例在越过阈值后只允许投递一次告警");

        map.Get("bash:ls#0")!.WarnedAt.Should().NotBeNull();
    }

    [Fact]
    public void KillByCommand_Should_Only_Kill_Entries_In_Requested_Session() {
        var map = new SessionToolMap();
        var mine = CreateInfo("bash:npm_test", 999997) with { InstanceId = "k-mine", SessionId = SessionId.From("s-1") };
        var other = CreateInfo("bash:npm_test", 999996) with { InstanceId = "k-other", SessionId = SessionId.From("s-2") };
        map.Register(mine);
        map.Register(other);

        map.KillByCommand(CommandLine.From("npm test"), sessionId: SessionId.From("s-1"));

        map.Get("k-mine").Should().BeNull("本次超时的那个实例必须被摘掉");
        map.Get("k-other").Should().NotBeNull("另一会话的同名命令不得被误杀");
    }

    [Fact]
    public void CheckTimeouts_Should_Still_Report_Kill_After_Warned() {
        var map = CreateMap(out var clock);
        map.Register(new ToolLifecycleInfo(ToolName.Parse("bash:ls"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            InstanceId = "bash:ls#kill",
        });

        clock.AdvanceBy(TimeSpan.FromSeconds(40));
        map.CheckTimeouts().ToWarn.Should().ContainSingle();

        clock.AdvanceBy(TimeSpan.FromMinutes(5).Add(TimeSpan.FromSeconds(20)));
        var (warn, kill) = map.CheckTimeouts();

        warn.Should().BeEmpty();
        kill.Should().ContainSingle("告警去重不得影响 KillThreshold 兜底");
    }

    [Fact]
    public void CheckTimeouts_Should_Report_Expiry_Only_Once() {
        var map = CreateMap(out var clock);
        map.Register(new ToolLifecycleInfo(ToolName.Parse("bash:dotnet"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(3)) {
            InstanceId = "bash:dotnet#expiry",
        });

        clock.AdvanceBy(TimeSpan.FromMinutes(4));
        map.CheckTimeouts().ToKill.Should().ContainSingle();

        // ADR 0172: 到期是"待决事件"而不是处决，同一个实例只提示一次，不再每 5s tick 重复推送
        clock.AdvanceBy(TimeSpan.FromSeconds(6));
        var (_, again) = map.CheckTimeouts();
        again.Should().BeEmpty("到期事件只投递一次");

        // 进程仍在 map 里（没被杀），主代理仍可凭 instance 键终止
        map.Get("bash:dotnet#expiry").Should().NotBeNull();
    }

    [Fact]
    public void TrySetBackgroundTaskId_Should_Travel_With_Expiry_Info() {
        var map = CreateMap(out var clock);
        map.Register(new ToolLifecycleInfo(ToolName.Parse("bash:dotnet"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(3)) {
            InstanceId = "bash:dotnet#handle",
        });

        map.TrySetBackgroundTaskId("bash:dotnet#handle", TaskId.From("local_bash_abc")).Should().BeTrue();

        clock.AdvanceBy(TimeSpan.FromMinutes(4));
        var info = map.CheckTimeouts().ToKill.Should().ContainSingle().Subject;
        info.BackgroundTaskId.Should().Be(TaskId.From("local_bash_abc"), "到期事件必须带上可直接兑换的终止句柄（ADR 0172）");
    }

    /// <summary>面板停止入口：未知句柄返回 false，不抛也不误删别人的条目</summary>
    [Fact]
    public void TryStop_Unknown_Handle_Returns_False() {
        var map = CreateMap(out _);
        map.Register(new ToolLifecycleInfo(ToolName.Parse("bash:dotnet"), 0, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(3)) {
            InstanceId = "bash:dotnet#keep",
        });

        map.TryStop("bash:missing#gone").Should().BeFalse();
        map.Get("bash:dotnet#keep").Should().NotBeNull("停不到的东西不能顺手把别的条目清掉");
    }

    /// <summary>进程已自行退出时 TryStop 返回 false 并摘除条目 —— 面板据此显示"已经结束了"</summary>
    [Fact]
    public void TryStop_Dead_Process_Reports_False_And_Removes_Entry() {
        var map = CreateMap(out _);
        map.Register(new ToolLifecycleInfo(ToolName.Parse("bash:dotnet"), ProcessId: int.MaxValue, DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(3)) {
            InstanceId = "bash:dotnet#dead",
        });

        map.TryStop("bash:dotnet#dead").Should().BeFalse("没杀掉就没有可报告的取消");
        map.Get("bash:dotnet#dead").Should().BeNull("已退出的进程不该继续挂在任务表里");
    }
}
