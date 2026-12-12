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
}
