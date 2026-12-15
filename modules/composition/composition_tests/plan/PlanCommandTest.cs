namespace Composition.Tests.Commands;

/// <summary>
/// /plan 命令单元测试 — status/off/open 的多余参数不能被静默忽略。
/// </summary>
[Collection("command-output")]
public sealed class PlanCommandExtraArgsTest {
    [Fact]
    public async Task Execute_StatusWithExtraArguments_RejectsWithoutShowingStatus() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "status extra");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new PlanCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /plan");
        output.Should().NotContain("计划模式管理器不可用", "参数有误时不应进入状态查询分支");
    }

    [Fact]
    public async Task Execute_NoArguments_ShowsStatusInsteadOfChangingMode() {
        var manager = new Mock<IPlanModeManager>();
        manager.Setup(m => m.IsInPlanMode).Returns(false);
        manager.Setup(m => m.GetPlanStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((JoinCode.Abstractions.Models.Plan.PlanState?)null);
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(manager.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new PlanCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 计划模式状态 ===");
        output.Should().Contain("模式: 已关闭");
        output.Should().Contain("使用 /plan on [目标] 进入计划模式");
        manager.Verify(m => m.EnterPlanModeAsync(It.IsAny<string?>(), It.IsAny<List<JoinCode.Abstractions.Models.Plan.PlanStepInput>?>(), It.IsAny<CancellationToken>()), Times.Never,
            "无参数 /plan 只查看状态，不能静默进入计划模式");
    }

    [Fact]
    public async Task Execute_UnknownSubcommand_RejectsInsteadOfTreatingAsGoal() {
        var manager = new Mock<IPlanModeManager>();
        manager.Setup(m => m.IsInPlanMode).Returns(false);
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(manager.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new PlanCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知操作: bogus");
        output.Should().Contain("用法: /plan");
        output.Should().Contain("/plan on <目标描述>");
        manager.Verify(m => m.EnterPlanModeAsync(It.IsAny<string?>(), It.IsAny<List<JoinCode.Abstractions.Models.Plan.PlanStepInput>?>(), It.IsAny<CancellationToken>()), Times.Never,
            "拼错的子命令不能被当成计划目标");
    }
}
