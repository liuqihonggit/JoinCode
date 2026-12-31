namespace Hands.Shell.Tests.Core;

/// <summary>
/// list 视图合并（ADR 0172）：registry 只看"已转后台"的任务，进程面还要能看到仍在跑的命令
/// </summary>
public sealed class ShellToolHandlersRunningProcessTests {
    [Fact]
    public void FormatRunningProcessesSection_EmptyMap_ReturnsEmpty() {
        ShellToolHandlers.FormatRunningProcessesSection(new SessionToolMap(), DateTime.UtcNow)
            .Should().BeEmpty();
    }

    [Fact]
    public void FormatRunningProcessesSection_ListsProcessAndHandle() {
        var map = new SessionToolMap();
        var started = DateTime.UtcNow.AddSeconds(-95);
        map.Register(new ToolLifecycleInfo(
            ToolName.Parse("bash:dotnet_build"),
            ProcessId: 4321,
            StartTime: started,
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            BackgroundTaskId = TaskId.From("local_bash_1"),
        });

        var text = ShellToolHandlers.FormatRunningProcessesSection(map, DateTime.UtcNow);

        // 不给 PID 和句柄，主代理只能看到"有东西在跑"，却停不掉也查不到
        text.Should().Contain("Running tool processes (1)");
        text.Should().Contain("PID=4321");
        text.Should().Contain("dotnet_build");
        text.Should().Contain("task_id=local_bash_1");
    }

    [Fact]
    public void FormatRunningProcessesSection_NoMap_SkipsSection() {
        ShellToolHandlers.FormatRunningProcessesSection(null, DateTime.UtcNow).Should().BeEmpty();
    }
}
