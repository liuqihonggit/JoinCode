namespace Core.Tests.DependencyInjection;

/// <summary>
/// 工具子进程收尾（ADR 0172）— 应用退出时不能把仍在跑的 `dotnet build` 留在系统里
/// </summary>
public sealed class SessionToolMapMonitoringHostedServiceTests {
    [Fact]
    public async Task StopAsync_Should_Terminate_Remaining_Tool_Processes() {
        var map = new SessionToolMap();
        map.Register(new ToolLifecycleInfo(
            ToolName.Parse("bash:dotnet_build"),
            ProcessId: 999_999,
            StartTime: DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            SessionId = SessionId.From("s-42"),
        });
        using var service = new SessionToolMapMonitoringHostedService(map);

        await service.StopAsync(CancellationToken.None);

        // 进程已不存在时也要把条目清掉，否则下次 tick 会反复处理幽灵条目
        map.GetAll().Should().BeEmpty("退出时必须收尾，不能把长任务留在没人看得见的系统里");
    }

    /// <summary>GUI 关会话走容器释放而不是 StopAsync：Dispose 也必须收尾，且不能重复收尾</summary>
    [Fact]
    public void Dispose_Should_Also_Reap_And_Be_Idempotent() {
        var map = new SessionToolMap();
        map.Register(new ToolLifecycleInfo(
            ToolName.Parse("bash:dotnet_build"),
            ProcessId: 999_998,
            StartTime: DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            SessionId = SessionId.From("s-42"),
        });
        using var service = new SessionToolMapMonitoringHostedService(map);

        service.Dispose();
        service.Dispose(); // CLI 先 StopAsync 再由容器释放 → 第二次必须是无操作

        map.GetAll().Should().BeEmpty();
    }
}
