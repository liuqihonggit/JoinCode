namespace Core.Tests.DependencyInjection;

/// <summary>
/// 工具子进程收尾（ADR 0172）— 应用退出时不能把仍在跑的 `dotnet build` 留在系统里
/// </summary>
public sealed class SessionToolMapMonitoringHostedServiceTests {
    [Fact]
    public async Task StopAsync_Should_Terminate_Remaining_Tool_Processes() {
        var map = new SessionToolMap();
        map.Register(new ToolLifecycleInfo(
            "bash:dotnet build",
            ProcessId: 999_999,
            StartTime: DateTime.UtcNow,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            SessionId = "s-42",
        });
        var service = new SessionToolMapMonitoringHostedService(map);

        await service.StopAsync(CancellationToken.None);

        // 进程已不存在时也要把条目清掉，否则下次 tick 会反复处理幽灵条目
        map.GetAll().Should().BeEmpty("退出时必须收尾，不能把长任务留在没人看得见的系统里");
    }
}
