namespace Core.Tests.DependencyInjection;

/// <summary>
/// ToolTimeoutNotifier 唤醒寻址测试（ADR 0171）— 会话身份必须来自生命周期条目，而不是监控循环外的 AsyncLocal。
/// </summary>
public sealed class ToolTimeoutNotifierTests {
    [Fact]
    public async Task NotifyWarning_Should_Enqueue_To_SessionId_Carried_By_Info() {
        var mailbox = new SteerInputMailbox();
        var notifier = new ToolTimeoutNotifier(mailbox);
        var info = new ToolTimeoutInfo(
            "bash:dotnet build",
            4242,
            null,
            TimeSpan.FromSeconds(35),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(5)) {
            SessionId = "s-42",
            InstanceId = "bash:dotnet build#4242",
        };

        await notifier.NotifyWarningAsync(info);

        mailbox.HasPending("s-42").Should().BeTrue();
        var drained = mailbox.DrainAll("s-42");
        drained.Should().ContainSingle();
        drained[0].Should().Contain("bash:dotnet build").And.Contain("35");
    }

    [Fact]
    public async Task NotifyWarning_Should_Stay_Silent_When_No_Session_Attribution() {
        var mailbox = new SteerInputMailbox();
        var notifier = new ToolTimeoutNotifier(mailbox);
        var info = new ToolTimeoutInfo(
            "bash:ls",
            1,
            null,
            TimeSpan.FromSeconds(35),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(5));

        await notifier.NotifyWarningAsync(info);

        mailbox.HasPending("s-42").Should().BeFalse();
    }
}
