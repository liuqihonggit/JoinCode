namespace JoinCode.Gui.Tests.Hosting;

/// <summary>
/// 会话关闭逐会话收尾（ADR 0172）— GUI 关窗口/切会话时，本会话仍在跑的工具子进程必须被终止，
/// 否则前台没了、进程还在系统里，既看不见也停不掉
/// </summary>
public sealed class JccChatSessionSessionCloseTests {
    /// <summary>DisposeAsync 必须清掉本会话的工具生命周期条目</summary>
    [Fact]
    public async Task DisposeAsync_Should_Reap_Session_Tool_Processes() {
        var map = new Services.SystemActuator.SessionToolMap();
        map.Register(new Services.SystemActuator.ToolLifecycleInfo(
            ToolName.Parse("bash:dotnet_build"),
            ProcessId: 999_997,
            StartTime: DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            SessionId = SessionId.From("s-42"),
        });
        var services = new ServiceCollection();
        services.AddSingleton(map);
        var sp = services.BuildServiceProvider();
        #nullable disable
        var session = new JccChatSession(sp, null, new WorkflowConfig {
        #nullable enable
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
        });

        await session.DisposeAsync();

        map.GetAll().Should().BeEmpty("会话关闭必须收尾本会话的工具子进程");
    }

    /// <summary>收尾入口幂等：重复调用不抛、不影响后续释放</summary>
    [Fact]
    public async Task StopSessionBackgroundWorkAsync_Should_Be_Idempotent() {
        var sp = new ServiceCollection().BuildServiceProvider();
        #nullable disable
        var session = new JccChatSession(sp, null, new WorkflowConfig {
        #nullable enable
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
        });

        await session.StopSessionBackgroundWorkAsync();
        await session.StopSessionBackgroundWorkAsync();
        await session.DisposeAsync();
    }

    /// <summary>没注册 SessionToolMap（占位/精简装配）时收尾不能炸</summary>
    [Fact]
    public async Task StopSessionBackgroundWorkAsync_Without_ToolMap_Should_Not_Throw() {
        var sp = new ServiceCollection().BuildServiceProvider();
        #nullable disable
        var session = new JccChatSession(sp, null, new WorkflowConfig {
        #nullable enable
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
        });

        await session.StopSessionBackgroundWorkAsync();
        await session.DisposeAsync();
    }
}
